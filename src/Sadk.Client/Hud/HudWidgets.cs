using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// A widget of the game screen's frame (<see cref="HudFrame"/>, <c>menuingame.xml</c>): the code behind one layout element
/// of the HUD, registered by the element's name (<see cref="HudWidgets"/>). It builds and wires its element: where the element
/// goes (under the HUD root or under an element built before it), the intent its click emits, its hotkey, its refresh per
/// frame and what it takes from the match's records. The frame makes one widget of each registered name per match, in the
/// registrations' order, for the elements its layout has.
/// <code><![CDATA[
/// sealed class HelloButton : IHudWidget
/// {
///     public void Build(HudWidgetContext hud)
///     {
///         hud.Under("miniMapBorder", "roundingamebutton");
///         hud.Press(() => hud.Intents.Emit("mymod.hello"));
///     }
/// }
/// // OnLoad, for the element the mod's patch of menuingame.xml adds:
/// ctx.Own(HudWidgets.Register("mymod.btHello", 1000, () => new HelloButton()));
/// ]]></code>
/// </summary>
[ModApi]
public interface IHudWidget
{
    /// <summary>
    /// Builds the element and wires it (once, when the match's HUD is built).
    /// </summary>
    void Build(HudWidgetContext hud);

    /// <summary>
    /// A key the screen did not take: true when the widget took it (its hotkey); the frame asks its widgets in order.
    /// </summary>
    bool Key(InputEvent e) => false;

    /// <summary>
    /// Once per drawn frame.
    /// </summary>
    void Process(double delta) { }

    /// <summary>
    /// An event of a record the match applies, with the record's tick (negative for the build's record).
    /// </summary>
    void Note(SimEvent e, int tick) { }

    /// <summary>
    /// After a drawn frame's ticks, once their records are noted.
    /// </summary>
    void Flush() { }
}

/// <summary>
/// What a HUD widget builds with: its element of the layout, the frame and its helpers for that element, the match.
/// </summary>
public sealed class HudWidgetContext
{
    internal HudWidgetContext(HudFrame frame, string name, MatchContext match, BuildMode.BuildController build, QuestBook quests)
    {
        Frame = frame;
        Name = name;
        Match = match;
        Build = build;
        Quests = quests;
    }

    /// <summary>
    /// The game screen's frame.
    /// </summary>
    [ModApi]
    public HudFrame Frame { get; }

    /// <summary>
    /// The element's name (the widget's registration).
    /// </summary>
    [ModApi]
    public string Name { get; }

    /// <summary>
    /// The element as the layout's root holds it (not <see cref="UiElement.Exists"/> for an element under another one, which
    /// that one's widget built: <see cref="Built"/>).
    /// </summary>
    [ModApi]
    public UiElement Element => Frame.Root!.Child(Name);

    /// <summary>
    /// Builds the layout's widgets.
    /// </summary>
    [ModApi]
    public UiBuilder Ui => Frame.Ui;

    /// <summary>
    /// Where the widget's clicks go.
    /// </summary>
    [ModApi]
    public IntentEmitter Intents => Match.Intents;

    /// <summary>
    /// The match (the base game's widgets read its parts; the marked ones, <see cref="MatchContext.World"/>,
    /// <see cref="MatchContext.Renderer"/>, <see cref="MatchContext.Geometry"/>, <see cref="MatchContext.View"/>, are a mod's).
    /// </summary>
    [ModApi]
    public MatchContext Match { get; }

    /// <summary>
    /// The match's build mode and its selection.
    /// </summary>
    public BuildMode.BuildController Build { get; }

    /// <summary>
    /// The quest slots the quest log lists.
    /// </summary>
    public QuestBook Quests { get; }

    /// <summary>
    /// The element built and anchored under the HUD root (<see cref="HudFrame.Top"/>).
    /// </summary>
    [ModApi]
    public Control Top(string kind) => Frame.Top(Element, kind);

    /// <summary>
    /// The element built under the element <paramref name="parent"/> built before it (<see cref="HudFrame.Under(UiElement, string, string)"/>).
    /// </summary>
    [ModApi]
    public Control Under(string parent, string kind) => Frame.Under(Element, parent, kind);

    /// <summary>
    /// The element's node once built (by this widget, or with the element it lies under).
    /// </summary>
    [ModApi]
    public Control? Built => Frame.Built<Control>(Name);

    /// <summary>
    /// The element's button runs <paramref name="pressed"/> on a click.
    /// </summary>
    [ModApi]
    public void Press(Action pressed) => Frame.Press(Name, pressed);

    /// <summary>
    /// The element's hotkey is the input action <paramref name="action"/>: the trailing key hint of its tooltip (the original's
    /// <c>(S)</c>) names the keys bound to it now. An element of the layout with a <c>hotkey</c> and no action here shows no
    /// hint.
    /// </summary>
    [ModApi]
    public void KeyAction(string action)
    {
        if (Built is { } c) UiBuilder.SetKeyAction(c, action);
    }

    /// <summary>
    /// The element's button drawn disabled.
    /// </summary>
    [ModApi]
    public void Disable() => Frame.Disable(Name);
}

/// <summary>
/// The HUD widgets by their layout element's name (mods.md §14.3): a lower <c>order</c> is built first (drawn below the
/// later ones; the base game's follow the order in which <c>Game::SetupHud</c> S 005ed700 attaches its widgets). A
/// registration of a name already registered replaces that widget until it is disposed; then the one it replaced is back.
/// core.game registers the base widgets (<see cref="BaseHudWidgets"/>); a mod registers its own when it loads and hands the
/// registration to its context:
/// <code><![CDATA[
/// ctx.Own(HudWidgets.Register("mymod.btHello", 1000, () => new HelloButton()));
/// ctx.Own(HudWidgets.Register("btSpeed", 250, () => new MySpeedButton()));   // replaces the base game's
/// ]]></code>
/// A HUD built before a registration does not get the widget.
/// </summary>
public static class HudWidgets
{
    sealed record Entry(string Name, int Order, Func<IHudWidget> Create);

    static readonly NamedRegistry<Entry> widgets = new();

    /// <summary>
    /// Registers a widget factory for the layout element <paramref name="element"/>; dispose the result to take it away.
    /// </summary>
    [ModApi]
    public static IDisposable Register(string element, int order, Func<IHudWidget> create) =>
        widgets.Register(element, new Entry(element, order, create));

    /// <summary>
    /// What is registered: element name and order (each name's widget in effect), in build order.
    /// </summary>
    public static IReadOnlyList<(string Element, int Order)> Registered =>
        Ordered().Select(e => (e.Name, e.Order)).ToList();

    /// <summary>
    /// A new widget of every element registered, in build order.
    /// </summary>
    public static IReadOnlyList<(string Element, IHudWidget Widget)> CreateAll() =>
        Ordered().Select(e => (e.Name, e.Create())).ToList();

    static IEnumerable<Entry> Ordered() =>
        widgets.Entries.Select(e => e.Value).OrderBy(e => e.Order).ThenBy(e => e.Name, StringComparer.Ordinal);
}
