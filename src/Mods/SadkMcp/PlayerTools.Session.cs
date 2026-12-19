using System.Diagnostics;
using System.Text.Json.Nodes;
using Core.Game;
using Core.Game.Rendering.FreeGame;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace SadkMcp;

// the session: what is on the screen, the free-game panel, leaving, the speed button and the clock
public sealed partial class PlayerTools
{
    IEnumerable<McpTool> SessionTools()
    {
        yield return Tool("get_status",
            "What is on the screen (main menu, free-game panel, a match loading or running) and, in a match: the map, the tick and game " +
            "time, the speed, whether the match holds for you, your slot and tribe, the players the game lists (name, team, tribe, " +
            "friend or enemy) and the end-of-game dialog when it shows.",
            Schema.Object(), _ => Status());

        yield return Tool("list_maps",
            "The maps of the free-game panel's map chooser: path, title, players (start positions) and size.",
            Schema.Object(), _ => ListMaps());

        yield return Tool("start_free_game",
            "Starts a free game from the main menu through the free-game panel, as a player sets it up: the map, your tribe (row 0) and " +
            "your opponents (rows 1.., computer players), the start resources and the win condition. Waits until the match runs " +
            "(its first tick); with the agent clock the match then holds until you wait.",
            Schema.Object(
                ("map", Schema.String("a map's path or name from list_maps"), true),
                ("tribe", Schema.String("your tribe", FreeGameSetup.TribeNames.ToArray()), false),
                ("opponents", Schema.Array(Schema.Object(
                    ("tribe", Schema.String("the computer player's tribe", FreeGameSetup.TribeNames.ToArray()), false),
                    ("level", Schema.Int("difficulty: 0 easy, 1 medium, 2 hard", 0, 2), false)),
                    "the computer players, one per start position after yours; positions left over are closed"), false),
                ("start_resources", Schema.Int("the panel's start resources entry (0..3; the map's default when absent)", 0, 3), false),
                ("win_condition", Schema.Int("the panel's win condition entry (0..3; the default when absent)", 0, 3), false)),
            StartFreeGame);

        yield return Tool("leave_match",
            "Leaves the match for the main menu, as the game menu's main menu entry does. The match is lost for good.",
            Schema.Object(("confirm", Schema.Bool("must be true"), true)), LeaveMatch);

        yield return Tool("set_speed",
            "Presses the speed button until the game speed is the one asked for (1, 2 or 3); the button cycles 1 → 2 → 3 → 1.",
            Schema.Object(("speed", Schema.Int("the game speed", 1, 3), true)), SetSpeed);

        yield return Tool("wait",
            "Lets game time pass: with the agent clock the match runs exactly so many ticks (10 ticks = 1 s of game time) and holds " +
            "again; with the real clock this waits as long. Returns the ticks that ran, the messages that came meanwhile and the end " +
            "of the game if it came. One call waits at most the mod's maximum real time; call again to go on.",
            Schema.Object(
                ("ticks", Schema.Int("ticks to run (10 per second of game time)", 1, 36000), false),
                ("seconds", Schema.Number("game seconds to run, instead of ticks", 0.1, 3600), false)),
            Wait);
    }

    JsonObject Status()
    {
        var o = new JsonObject
        {
            ["clock"] = clock.AgentMode ? McpSettings.AgentClock : McpSettings.RealClock,
        };
        if (!screen.InMatch)
        {
            o["screen"] = screen.Match is not null ? "match_loading" : screen.FreeGame is not null ? "free_game_panel" : "menu";
            if (screen.FreeGame is { } panel) o["free_game"] = FreeGameState(panel);
            return o;
        }
        var c = Context();
        var host = screen.Host!;
        int local = screen.Local;
        var me = Me();
        var map = Map();
        o["screen"] = "match";
        o["map"] = ModelJson.Text(c.MapInfo.Name);
        o["map_size"] = new JsonArray(map.Width, map.Height);
        o["tick"] = host.Clock.Tick;
        o["game_time"] = GameTime(host.Clock.Tick, host.Clock.TickInterval);
        o["speed"] = host.Clock.TimeScale;
        o["holding"] = clock.Holding;
        o["paused_by_player"] = ((SceneTree)Godot.Engine.GetMainLoop()).Paused;
        o["you"] = new JsonObject { ["slot"] = local, ["tribe"] = me.Tribe?.Key, ["team"] = me.Team };
        o["players"] = Players(c, local);
        if (screen.GameEnd is { Visible: true } end) o["game_end"] = new JsonObject { ["won"] = end.Won };
        return o;
    }

    /// <summary>
    /// The players the settings panel's diplomacy rows list (<see cref="DiplomacyRules.Shows(IPlayerView, IPlayerView, int)"/>), with the name and relation they
    /// show; the local player first.
    /// </summary>
    // the players the game lists, from the match's roster (the rows the diplomacy page shows)
    static JsonArray Players(Core.Game.Rendering.MatchContext c, int local)
    {
        var a = new JsonArray();
        var me = c.Players.Of(local);
        int mapType = c.MapInfo.MapType;
        bool network = c.World.Setup.Network;
        for (int i = 0; i < c.Players.Slots; i++)
        {
            var p = c.Players.Of(i);
            if (!p.Active) continue;
            if (i != local && !DiplomacyRules.Shows(p, me, mapType)) continue;
            var (name, isKey) = DiplomacyRules.DisplayName(p, local, mapType, network);
            a.Add(new JsonObject
            {
                ["slot"] = i,
                ["name"] = isKey ? ModelJson.Text(name) : name,
                ["you"] = i == local,
                ["tribe"] = p.Tribe?.Key,
                ["team"] = p.Team,
                ["relation"] = i == local ? "self" : DiplomacyRules.IsEnemy(p, me) ? "enemy" : "friend",
            });
        }
        return a;
    }

    JsonArray ListMaps()
    {
        var maps = FreeGameMaps.List(ctx.Vfs, Sadk.Engine.Text.Locale.Language, Sadk.Engine.Text.Locale.Current?.BaseLanguage ?? "",
            Sadk.Engine.Text.Locale.Fetch);
        return new JsonArray(maps.Select(m => (JsonNode?)new JsonObject
        {
            ["path"] = m.Path,
            ["name"] = m.Name,
            ["title"] = m.Title,
            ["players"] = m.Players,
            ["size"] = new JsonArray(m.Width, m.Height),
        }).ToArray());
    }

    static JsonObject FreeGameState(FreeGamePanel panel)
    {
        var s = panel.Setup;
        var rows = new JsonArray();
        for (int r = 0; r < FreeGameSetup.Rows; r++)
        {
            if (!s.InRange(r)) continue;
            var slot = s.Slot(r);
            rows.Add(new JsonObject
            {
                ["row"] = r,
                ["kind"] = slot.Kind.ToString(),
                ["tribe"] = s.TribeEntry(r) < FreeGameSetup.TribeNames.Count ? FreeGameSetup.TribeNames[s.TribeEntry(r)] : null,
                ["level"] = slot.Kind == SlotKind.Computer ? slot.AiLevel : null,
                ["team"] = slot.Team,
                ["start"] = s.StartOf(r),
            });
        }
        return new JsonObject
        {
            ["map"] = s.Map,
            ["start_positions"] = s.StartPositions.Count,
            ["start_resources"] = s.StartResources,
            ["win_condition"] = s.WinCondition,
            ["rows"] = rows,
            ["can_start"] = s.CanStart,
        };
    }

    async Task<ToolResult> StartFreeGame(JsonObject a)
    {
        if (screen.InMatch || screen.Match is not null) throw new ToolException("a match is running; leave it first (leave_match)");
        var map = a.String("map");
        int tribe = TribeEntry(a.OptString("tribe") ?? FreeGameSetup.TribeNames[0]);
        var opponents = (a["opponents"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(o => (Tribe: TribeEntry(o.OptString("tribe") ?? FreeGameSetup.TribeNames[0]), Level: Math.Clamp(o.OptInt("level") ?? 1, 0, 2))).ToList();
        // the main menu's "Free game" entry opens the panel over the main menu
        if (screen.FreeGame is null) ctx.Intents.Emit("core.game.freegame", ("map", map));
        else ctx.Intents.Emit("core.game.freegame.map", ("map", map));
        if (await Until(() => screen.FreeGame is { } p && p.Setup.Map is not null, 10) is false)
            throw new ToolException("the free-game panel did not open (is the main menu on the screen?)");
        var panel = screen.FreeGame!;
        var setup = panel.Setup;
        if (opponents.Count > setup.StartPositions.Count - 1)
            throw new ToolException($"the map has {setup.StartPositions.Count} start positions: at most {setup.StartPositions.Count - 1} opponents");
        if (opponents.Count == 0) throw new ToolException("a free game needs at least one opponent");
        // the rows' combo boxes as the player sets them: row 0 is the player's own, rows 1.. computers or closed
        ctx.Intents.Emit("core.game.freegame.row", ("row", 0), ("tribe", tribe));
        for (int r = 1; r < FreeGameSetup.Rows && setup.InRange(r); r++)
        {
            if (r <= opponents.Count)
                ctx.Intents.Emit("core.game.freegame.row", ("row", r), ("type", opponents[r - 1].Level + 1), ("tribe", opponents[r - 1].Tribe));
            else ctx.Intents.Emit("core.game.freegame.row", ("row", r), ("type", 0));
        }
        int resources = a.OptInt("start_resources") ?? -1, win = a.OptInt("win_condition") ?? -1;
        if (resources >= 0 || win >= 0) ctx.Intents.Emit("core.game.freegame.options", ("resources", resources), ("win", win));
        await nextFrame();
        if (!setup.CanStart) return ToolResult.Error($"the panel's start rule does not hold: {FreeGameState(panel).ToJsonString()}");
        ctx.Intents.Emit("core.game.freegame.start");
        // the match loads (a frame at a time under the loading panel) and runs its first tick
        if (await Until(() => screen.InMatch && screen.Host!.Clock.Tick >= 0, 180) is false)
            return ToolResult.Error("the match did not start within the time; get_status tells where it stands");
        // the first tick has run; with the agent clock the match holds from the next frame
        await nextFrame();
        return ToolResult.Json(Status());
    }

    static int TribeEntry(string name)
    {
        for (int i = 0; i < FreeGameSetup.TribeNames.Count; i++)
            if (string.Equals(FreeGameSetup.TribeNames[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        throw new ToolException($"no tribe {name}: one of {string.Join(", ", FreeGameSetup.TribeNames)}");
    }

    async Task<ToolResult> LeaveMatch(JsonObject a)
    {
        if (!a.OptBool("confirm")) throw new ToolException("leaving loses the match: call again with confirm=true");
        if (screen.Match is null) throw new ToolException("no match is running");
        ctx.Intents.Emit("core.mainmenu.main");
        await Until(() => screen.Match is null, 30);
        return ToolResult.Json(Status());
    }

    async Task<ToolResult> SetSpeed(JsonObject a)
    {
        Match();
        int speed = a.Int("speed");
        if (speed is < 1 or > 3) throw new ToolException("the speed is 1, 2 or 3");
        var host = screen.Host!;
        for (int i = 0; i < 3 && (int)MathF.Floor(host.Clock.TimeScale) != speed; i++)
        {
            // the speed button (btSpeed): core.game's handler sends the next speed of the cycle
            ctx.Intents.Emit("core.game.cyclespeed");
            await nextFrame();
        }
        int now = (int)MathF.Floor(host.Clock.TimeScale);
        return now == speed ? ToolResult.Json(new JsonObject { ["speed"] = now })
            : ToolResult.Error($"the speed button did not reach {speed} (now {now}); the speed button does not work while the game is paused");
    }

    async Task<ToolResult> Wait(JsonObject a)
    {
        Match();
        var host = screen.Host!;
        int ticks = a.OptInt("ticks") ?? (a.OptNumber("seconds") is { } s ? (int)Math.Ceiling(s / host.Clock.TickInterval) : 100);
        ticks = Math.Clamp(ticks, 1, 36000);
        int from = host.Clock.Tick;
        var limit = Stopwatch.StartNew();
        bool timedOut = false;
        if (clock.AgentMode)
        {
            var reached = clock.RunTicks(ticks);
            while (!reached.IsCompleted)
            {
                if (limit.Elapsed.TotalSeconds > maxWait() || !screen.InMatch)
                {
                    timedOut = screen.InMatch;
                    clock.Finish();
                    break;
                }
                await nextFrame();
            }
        }
        else
        {
            while (screen.InMatch && host.Clock.Tick < from + ticks)
            {
                if (limit.Elapsed.TotalSeconds > maxWait())
                {
                    timedOut = true;
                    break;
                }
                await nextFrame();
            }
        }
        if (!screen.InMatch) return ToolResult.Json(new JsonObject { ["match_ended"] = true, ["status"] = Status() });
        var o = new JsonObject
        {
            ["from_tick"] = from,
            ["tick"] = host.Clock.Tick,
            ["ticks_run"] = host.Clock.Tick - from,
            ["game_time"] = GameTime(host.Clock.Tick, host.Clock.TickInterval),
        };
        if (timedOut)
            o["note"] = ((SceneTree)Godot.Engine.GetMainLoop()).Paused
                ? "the game is paused by the player; no time passes"
                : $"the call's real-time limit ({maxWait()} s) ran out first; wait again to go on (a higher speed runs more ticks per second)";
        o["new_messages"] = NewMessages();
        if (screen.GameEnd is { Visible: true } end) o["game_end"] = new JsonObject { ["won"] = end.Won };
        return ToolResult.Json(o);
    }

    /// <summary>
    /// Waits frame by frame until the condition holds or <paramref name="seconds"/> of real time are over.
    /// </summary>
    async Task<bool> Until(Func<bool> condition, double seconds)
    {
        var time = Stopwatch.StartNew();
        while (time.Elapsed.TotalSeconds < seconds)
        {
            if (condition()) return true;
            await nextFrame();
        }
        return condition();
    }
}
