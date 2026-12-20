using Core.Game.Rendering;
using Core.Game.Rendering.Hud;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace HudMod;

/// <summary>
/// A client mod with a HUD button of its own: its patch adds <c>hudmod.btHello</c> to <c>menuingame.xml</c>, its widget puts
/// the button on the minimap's border and makes its click emit <see cref="HelloIntent"/>, which its handler counts. The widget
/// is registered by its attribute (<see cref="HudWidgetAttribute"/>). A match part of its own goes between two of the base
/// game's (<see cref="TallyPart"/>, right after the build mode), and its record consumer between two of theirs (right after the
/// messages); an entry of the in-game menu between <c>!Options</c> and <c>!Main Menu</c> (<see cref="MenuEntry"/>, emitting
/// <see cref="HelloIntent"/>) and a typed command (<see cref="HelloLine"/>). The mod keeps no handle: its registrations go with
/// it.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    /// <summary>
    /// The button's layout element.
    /// </summary>
    public const string ButtonName = "hudmod.btHello";

    /// <summary>
    /// The intent the button emits.
    /// </summary>
    public const string HelloIntent = "hudmod.hello";

    /// <summary>
    /// How often the intent came.
    /// </summary>
    public static int Hellos { get; private set; }

    /// <summary>
    /// The match part's name.
    /// </summary>
    public const string TallyPart = "hudmod.tally";

    /// <summary>
    /// The in-game menu entry's name.
    /// </summary>
    public const string MenuEntry = "hudmod.hello";

    /// <summary>
    /// The typed command's line.
    /// </summary>
    public const string HelloLine = "HelloHud";

    public void OnLoad(ModContext ctx)
    {
        // between the base game's build mode and its settings panel; the part's record consumer right after the messages
        ctx.Register(MatchParts.Registry, TallyPart, c =>
        {
            int records = 0;
            return c.Events.OnRecord(TallyPart, _ => records++, ctx.Id, after: BaseRecordConsumers.Messages);
        }, after: BaseMatchParts.Build);
        ctx.Register(GameMenu.Registry, MenuEntry, new GameMenuEntry(HelloIntent) { Text = "Hello" }, GameMenu.Order.Options + 50);
        ctx.Register(TypedCommands.Registry, HelloLine, _ => Hello());
    }

    [Handler(HelloIntent)]
    void Hello()
    {
        Hellos++;
        Console.WriteLine($"hudmod.hello: {Hellos}");
    }
}

/// <summary>
/// The button's widget: built under the minimap's border, its click emits the mod's intent.
/// </summary>
[HudWidget(ClientEntry.ButtonName, Order = 1000)]
public sealed class HelloButton : IHudWidget
{
    public void Build(HudWidgetContext hud)
    {
        var button = hud.Under("miniMapBorder", "roundingamebutton");
        hud.Press(() => hud.Intents.Emit(ClientEntry.HelloIntent));
        button.Ready += () => Console.WriteLine($"hudmod.btHello: built, {button.GetGlobalRect()}");
    }
}
