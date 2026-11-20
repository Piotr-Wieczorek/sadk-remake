using System.Text.Json.Nodes;
using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SadkMcp;

/// <summary>
/// The agent's tools: what a human player sees on the game screen and what they can do there, nothing more.
/// <list type="bullet">
/// <item><description>Seeing goes through the models the game screen draws from: the info box's content
/// (<c>InfoBoxes.Read</c>), the action panel (<c>MenuSelection</c>), the build menu (<c>BuildMenuModel</c>), the goods bar and the
/// statistics (<c>IPlayerStockView</c>, <c>StatisticsRules</c>, with the players the panel lists), the message list, the quest log,
/// the settings panel; the map only where the local player has explored it, with the build icons of the info map for the local
/// player.</description></item>
/// <item><description>Acting goes through the game screen's controls: a click on a cell (<c>BuildController.Click</c>), an action
/// button (<c>MenuSelection.Press</c>, its confirmation), the build menu's button (<c>core.game.build</c>, only for an enabled entry
/// of the menu the cell opens), the settings panel's confirm and sliders, the speed button, the free-game panel's controls. So
/// the screen's own rules decide what is possible, and every command is the one the screen sends.</description></item>
/// </list>
/// Each tool runs on the main thread between two frames.
/// </summary>
public sealed partial class PlayerTools
{
    readonly ModContext ctx;
    readonly GameScreen screen;
    readonly AgentClock clock;
    readonly Func<Task> nextFrame;
    readonly Func<int> maxWait;
    // the newest message id the agent has been shown (get_messages, wait)
    long seenMessage = -1;
    // the driver's advance count when the agent last sent a command (AgentClock.Advances)
    long actedAt = -1;

    /// <summary>
    /// The agent sent a command: until the driver advances again its effects are not on the game screen.
    /// </summary>
    void Acted() => actedAt = clock.Advances;

    /// <summary>
    /// What the agent's commands changed since the last advance is not drawn yet (the match holds).
    /// </summary>
    bool Undrawn => actedAt == clock.Advances && clock.Holding;

    const string UndrawnNote = "the match holds: what your commands changed since your last wait (new sites, flags, streets) is in the " +
                               "game but not yet drawn on the screen, so a click does not find it yet; wait (1 tick is enough) to see it";

    public PlayerTools(ModContext ctx, GameScreen screen, AgentClock clock, Func<Task> nextFrame, Func<int> maxWait)
    {
        this.ctx = ctx;
        this.screen = screen;
        this.clock = clock;
        this.nextFrame = nextFrame;
        this.maxWait = maxWait;
        All = SessionTools().Concat(MapTools()).Concat(SelectionTools()).Concat(EconomyTools()).Concat(SettingsTools()).ToList();
    }

    public IReadOnlyList<McpTool> All { get; }

    /// <summary>
    /// What the client hands its agent about the server.
    /// </summary>
    public const string Instructions = """
        You play "The Settlers: Rise of Cultures" (Die Siedler: Aufbruch der Kulturen, the open remake) as the local player, against
        computer players. You see what a human player sees on the game screen and act through the game screen's controls; the game's
        own rules decide what is possible.

        Map: cells (x, y), x grows to the east, y to the south. Odd rows sit half a cell further east, so the six neighbours of (x, y)
        are (x-1, y), (x+1, y) and, on an even row, (x-1, y-1), (x, y-1), (x-1, y+1), (x, y+1); on an odd row (x, y-1), (x+1, y-1),
        (x, y+1), (x+1, y+1). You see only the cells you have explored.

        Time: the game runs in ticks of 0.1 s of game time. With the agent clock (the default) the match holds while you think and
        runs only during `wait`; with the real clock it runs on regardless. The speed button (`set_speed`) changes how fast time
        passes while it runs.

        How the economy works: every building is placed on a cell whose build icon fits its size (view_map shows the icons of your
        territory), gets a flag at its entrance, and is built and supplied only once that flag is connected by streets to the
        flag of a storage building (your castle at first). Carriers move goods from flag to flag along streets; builders come from
        the storage. A production building needs its worker and its input goods. Soldiers in military buildings widen your
        territory; attacking an enemy military building takes soldiers from your military buildings near it.

        A good loop: get_status; view_map around your castle; place buildings with `build`; connect their flags with
        `build_street`; `wait`; read the new messages (they come with every wait), `get_stock` and `get_statistics`; inspect a
        building with `click_cell` to see its info box and its action buttons, and press one with `press_action`.
        """;

    /// <summary>
    /// The match's world, or a refusal the agent reads when no match runs.
    /// </summary>
    IWorldView Match()
    {
        if (!screen.InMatch || screen.World is not { } world) throw new ToolException("no match is running: start one with start_free_game (from the main menu)");
        return world;
    }

    IMapView Map() => Match().Map ?? throw new ToolException("the match has no map");

    IPlayerView Me()
    {
        var w = Match();
        return w.View<IPlayersView>()?.PlayerOf(screen.Local) ?? throw new ToolException("the match has no player table");
    }

    TribeDef MyTribe() => Me().Tribe?.Definition as TribeDef ?? throw new ToolException("the local player has no tribe");

    bool Explored(MapPos c) => screen.World?.Map is { } m && m.InMap(c) && m.IsExplored(c, screen.Local);

    MapPos Cell(JsonObject a, string x = "x", string y = "y")
    {
        var c = new MapPos(a.Int(x), a.Int(y));
        var m = Map();
        if (!m.InMap(c)) throw new ToolException($"({c.X}, {c.Y}) lies outside the map ({m.Width} × {m.Height})");
        return c;
    }

    /// <summary>
    /// A type of the local tribe's build menu by key, data name or name in the game's language (no case).
    /// </summary>
    RegistryEntry BuildingType(string name)
    {
        foreach (var r in MyTribe().Buildings)
        {
            if (r.Entry is not { Definition: BuildingDef b } e) continue;
            if (string.Equals(e.Key, name, StringComparison.OrdinalIgnoreCase) || string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(DisplayName(b.Name), name, StringComparison.OrdinalIgnoreCase))
                return e;
        }
        throw new ToolException($"your tribe has no building {name}; get_building_types lists them");
    }

    /// <summary>
    /// A data name's text in the game's language (<c>!NAME</c> of the text tables), the name itself when there is none.
    /// </summary>
    static string DisplayName(string name)
    {
        var text = Sadk.Engine.Text.Locale.Fetch("!" + name);
        return text.StartsWith('!') ? name : text;
    }

    static JsonArray Amounts(GoodAmountList list) =>
        new(list.Where(a => a.Good?.Entry is not null).Select(a => (JsonNode?)new JsonObject { ["good"] = a.Good!.Entry!.Key, ["amount"] = a.Amount }).ToArray());

    static JsonArray Xy(MapPos p) => new(p.X, p.Y);

    /// <summary>
    /// The game time of a tick as the HUD's clock reads, h:mm:ss.
    /// </summary>
    static string GameTime(int tick, double interval)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, tick) * interval);
        return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
    }

    static McpTool Tool(string name, string description, JsonObject schema, Func<JsonObject, Task<ToolResult>> run) => new(name, description, schema, run);

    static McpTool Tool(string name, string description, JsonObject schema, Func<JsonObject, JsonNode?> run) =>
        new(name, description, schema, a => Task.FromResult(ToolResult.Json(run(a))));
}
