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

    /// <summary>
    /// Offers <paramref name="service"/> to the frame's other parts as its <typeparamref name="T"/> (<see cref="HudFrame.Services"/>),
    /// for the frame's life: what a widget that others depend on does in its <c>Build</c>, so a replacement of it by name can
    /// offer the same.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Offer<T>(T service) where T : class => Frame.Services.Provide(service);
}

/// <summary>
/// The HUD widgets by their layout element's name (mods.md §14.3, §14.5): a registry whose entries make a widget; a lower
/// <c>order</c> is built first (drawn below the later ones; the base game's follow the order in which <c>Game::SetupHud</c>
/// S 005ed700 attaches its widgets). An entry under a name already registered replaces that widget while it stands; when the
/// mod goes, the one it replaced is back. core.game registers the base widgets (<see cref="BaseHudWidgets"/>); a mod
/// registers its own in its <c>OnLoad</c>, or marks the widget's class (<see cref="HudWidgetAttribute"/>):
/// <code><![CDATA[
/// ctx.Register(HudWidgets.Registry, "mymod.btHello", () => new HelloButton(), order: 1000);
/// ctx.Register(HudWidgets.Registry, "btSpeed", () => new MySpeedButton(), order: 250);   // replaces the base game's
/// ctx.Wrap(HudWidgets.Registry, "btOptions", below => () => new Framed(below()));        // wraps the base game's
/// ]]></code>
/// A HUD built before a registration does not get the widget.
/// </summary>
[ModApi(Since = "0.4")]
public static class HudWidgets
{
    /// <summary>
    /// The widget factories by layout element.
    /// </summary>
    public static readonly RegistryKey<Func<IHudWidget>> Registry = new("core.game.hudWidgets");

    /// <summary>
    /// What is registered: element name and order (each name's widget in effect), in build order.
    /// </summary>
    public static IReadOnlyList<(string Element, int Order)> Registered =>
        RegistrySet.Current.Get(Registry).Entries.Select(e => (e.Name, e.Order)).ToList();

    /// <summary>
    /// A new widget of every element registered, in build order.
    /// </summary>
    public static IReadOnlyList<(string Element, IHudWidget Widget)> CreateAll() =>
        RegistrySet.Current.Get(Registry).Entries.Select(e => (e.Name, e.Value())).ToList();
}

/// <summary>
/// Registers the class as the HUD widget of a layout element (<see cref="HudWidgets"/>) for the mod it belongs to, when the
/// mod set is loaded: the class implements <see cref="IHudWidget"/> and has a constructor the mod's objects can fill.
/// <code><![CDATA[
/// [HudWidget("mymod.btHello", Order = 1000)]
/// public sealed class HelloButton : IHudWidget { … }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class HudWidgetAttribute(string element) : RegistryEntryAttribute
{
    /// <summary>
    /// The layout element's name.
    /// </summary>
    public string Element { get; } = element;

    public override void Register(RegistrySet scope, Type type, string owner, Func<object> create)
    {
        if (!typeof(IHudWidget).IsAssignableFrom(type)) throw new InvalidOperationException("the class is not an IHudWidget");
        scope.Register(HudWidgets.Registry, Element, () => (IHudWidget)create(), owner, Order);
    }
}

/// <summary>
/// The services a mod puts over a HUD frame's own (<see cref="HudFrame.Services"/>, mods.md §14.5): each entry is asked once
/// per frame, after its widgets are built, for its service and handed the one in place to wrap or replace. Entries are asked
/// in the order registered.
/// <code><![CDATA[
/// ctx.Register(HudServices.Registry, "mymod.clock", ScopeService<HudFrame>.Of<IHudClock>((frame, below) => new MyClock(frame, below)));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class HudServices
{
    /// <summary>
    /// The HUD services' entries, by a name of the mod's.
    /// </summary>
    public static readonly RegistryKey<ScopeService<HudFrame>> Registry = new("core.game.hudServices", RegistryTie.Registration);
}
