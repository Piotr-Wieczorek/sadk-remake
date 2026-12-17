using Sadk.Engine;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// What a match's installers share (<see cref="MatchView"/>): the run's context and parameters, the world's host and its
/// read-only views, the slot the match is shown as, the shown map, the HUD's root and the one UI builder and icon config of
/// the match's panels. Made once the world is built and its map shown.
/// </summary>
public sealed record MatchContext
{
    public required RenderContext Render { get; init; }
    [ModApi]
    public required IntentEmitter Intents { get; init; }
    public required MatchParams Params { get; init; }
    [ModApi]
    public required MatchView View { get; init; }
    public required CurrentMatch Match { get; init; }

    /// <summary>
    /// The handlers whose targets the installers bind (<see cref="MatchHandlers"/>).
    /// </summary>
    public required MatchHandlers Handlers { get; init; }

    public required SimHost Host { get; init; }

    /// <summary>
    /// The match's events on the main thread, after the ticks ran (<see cref="MatchEvents"/>): where a part reacts to what the
    /// simulation did and shows it.
    /// </summary>
    public MatchEvents Events { get; init; } = new();

    /// <summary>
    /// The world through its read-only views (sim-boundary.md §6.1) as the presentation reads them: the host's
    /// <see cref="Sadk.Engine.Simulation.ReadModel.ShownWorld"/>, which reads the published frame for the views switched over and
    /// the live world otherwise (sim-boundary.md §4.4).
    /// </summary>
    [ModApi]
    public required IWorldView World { get; init; }

    /// <summary>
    /// The world's grids as the main thread may read them at any time: the grid mirror, which the tick records' patches keep
    /// (sim-boundary.md §4.4, "Grids and queries"); null while the world has no map. It is what the world's drawing reads
    /// beside the records, and all it reads of the world.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IMapView? Grids => World.Map;

    public required MatchSetup Setup { get; init; }
    public required MatchSeat Seat { get; init; }
    /// <summary>
    /// The registry the world's types come from (the debug commands look their types up in it).
    /// </summary>
    public required Sadk.Engine.Registry.Registry? Registry { get; init; }
    [ModApi]
    public required MapRenderer Renderer { get; init; }

    /// <summary>
    /// The shown map (its geometry: <see cref="Geometry"/>).
    /// </summary>
    public required MapData Map { get; init; }

    /// <summary>
    /// The HUD's root control.
    /// </summary>
    public required Control Ui { get; init; }

    /// <summary>
    /// The panels' builder (<c>templates.xml</c>), shared by the settings panel and the HUD's panels.
    /// </summary>
    public required UiBuilder PanelUi { get; init; }

    /// <summary>
    /// <c>iconconfig.xml</c>, read once for every panel that shows its icons.
    /// </summary>
    public required Panels.IconConfig Icons { get; init; }

    public required PlayerColours Colours { get; init; }

    /// <summary>
    /// The local player's messages (hud-panels.md §3.7).
    /// </summary>
    public required Messages.MessageStore Messages { get; init; }

    /// <summary>
    /// The logic tick's length in seconds.
    /// </summary>
    public required float TickSeconds { get; init; }

    /// <summary>
    /// Optional chat transport for a networked match (<see cref="Sadk.Session.Net.NetChat"/>); null uses <see cref="OfflineChat"/>.
    /// </summary>
    public IChatTransport? Chat { get; init; }

    /// <summary>
    /// The local player's slot (<see cref="MatchSeat.Slot"/>).
    /// </summary>
    [ModApi]
    public int Local => Seat.Slot;

    [ModApi]
    public MapGeometry Geometry => Map.Geometry;

    /// <summary>
    /// The game screen's frame once the HUD is installed (<see cref="MatchHud"/>); the hotkeys of the parts installed before it
    /// click its buttons through <see cref="HotkeyClick"/>.
    /// </summary>
    public MatchBinding<Hud.HudFrame> Frame { get; } = new();

    /// <summary>
    /// A hotkey clicks its HUD button while it is shown and enabled (<c>HandleHotkey</c> S 0049ffc0); nothing before the HUD is
    /// installed.
    /// </summary>
    public void HotkeyClick(string button) => Frame.Target?.HotkeyClick(button);

    /// <summary>
    /// The way back out of the match (the run's <c>back</c>, else the main menu).
    /// </summary>
    public Intent Back => Intent.Parse(Params.Back ?? "core.mainmenu.main");
}

/// <summary>
/// A handler's target for one match: the intents are declared once in the mod's table (docs/remake/mods.md §11a), but what
/// their handlers act on (the build mode, a panel, the HUD) exists only while a match's view has installed it. The installer
/// binds it and the binding's disposal takes it back; outside a match the target is null and the handler does nothing.
/// </summary>
public sealed class MatchBinding<T> where T : class
{
    /// <summary>
    /// The bound target, or null.
    /// </summary>
    public T? Target { get; private set; }

    /// <summary>
    /// Binds the target until the returned binding is disposed (a later binding replaces it; disposing an older one leaves the
    /// later one bound).
    /// </summary>
    public IDisposable Bind(T target)
    {
        Target = target;
        return new Undo(() => { if (ReferenceEquals(Target, target)) Target = null; });
    }
}

/// <summary>
/// What a match installed, undone in the reverse order of installation (<see cref="MatchView.Close"/>).
/// </summary>
public sealed class MatchInstalls : IDisposable
{
    readonly Stack<IDisposable> installed = new();

    /// <summary>
    /// The installed part's undo, run before every part installed earlier.
    /// </summary>
    public T Add<T>(T undo) where T : IDisposable
    {
        installed.Push(undo);
        return undo;
    }

    /// <summary>
    /// <see cref="Add{T}"/> for an action.
    /// </summary>
    public void Add(Action undo) => installed.Push(new Undo(undo));

    public void Dispose()
    {
        while (installed.Count > 0) installed.Pop().Dispose();
    }
}

/// <summary>
/// An action run once, on the first disposal.
/// </summary>
public sealed class Undo : IDisposable
{
    Action? undo;

    public Undo(Action undo) => this.undo = undo;

    /// <summary>
    /// The undos in order as one.
    /// </summary>
    public static IDisposable All(params IDisposable[] undos) => new Undo(() => { foreach (var u in undos) u.Dispose(); });

    public void Dispose()
    {
        var run = undo;
        undo = null;
        run?.Invoke();
    }
}
