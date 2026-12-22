using Godot;
using Sadk.Engine.Intents;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The simulation this game runs (core.game's one object of the class): the overlay of the test world sets it now, a
/// match mode later. Its handlers are how the interface reaches the simulation: a button or key emits an intent, the
/// handler submits a command, and the command runs where the session schedules it (docs/remake/sim-boundary.md §7). Nothing
/// in the interface calls the simulation.
/// <para>
/// It also keeps the game screen's local state that is no simulation state: the offline pause (<see cref="TogglePause"/>,
/// <see cref="LocalPause"/>) and the input rule while the session hangs (<see cref="TakesKey"/>).
/// </para>
/// </summary>
public sealed partial class CurrentMatch
{
    /// <summary>
    /// The input action of the pause key (the original's <c>p</c>, ingame-ui.md §3.3.3); it emits <c>core.game.pause</c>.
    /// </summary>
    public const string PauseAction = "core.game.pause";

    /// <summary>
    /// The input action of the speed button's hotkey (the original's <c>v</c> on <c>btSpeed</c>, <c>menuingame.xml</c>); it
    /// emits <c>core.game.cyclespeed</c>.
    /// </summary>
    public const string SpeedAction = "core.game.cyclespeed";

    /// <summary>
    /// The input action of the HUD toggle (F10; the original's hidden developer icon <c>!Hide Ui for screenies...</c> of
    /// <c>nMenu::Game::SetupHud</c> S 005ed700, which the release never shows): it emits <c>core.game.hud.toggle</c>, which
    /// hides the game screen's panels, the world's markers and the mouse pointer for pictures of the world, and shows them
    /// again (<see cref="MatchView.HideHud"/>).
    /// </summary>
    public const string HudAction = "core.game.hud.toggle";

    /// <summary>
    /// The input action of the network info dialog's key (the original's <c>x</c>, <c>nMenu::Game::OnChar</c> S 005eb180, network
    /// roles only): it emits <c>core.game.netinfo</c>, which opens or closes <see cref="Hud.NetInfoDialog"/> in a network match.
    /// </summary>
    public const string NetInfoAction = "core.game.netinfo";

    /// <summary>
    /// The game screen's keys with their default keys, declared by core.game's client entry point (rebindable in
    /// <c>settings.xml &lt;Input&gt;</c>).
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (PauseAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.P } }),
        (SpeedAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.V } }),
        (HudAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.F10 } }),
        (NetInfoAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.X } }),
    };

    readonly IntentEmitter intents;
    readonly LocalPause pause = new();

    public CurrentMatch(IntentEmitter intents) => this.intents = intents;

    /// <summary>
    /// The running match's tick driver as a part sees it (<see cref="IMatchHost"/>); null outside a match.
    /// </summary>
    public IMatchHost? Host { get; private set; }

    /// <summary>
    /// The running match's services (<see cref="MatchContext.Services"/>), bound by the match while it runs: the save handler asks
    /// them for the match's <see cref="IMatchDriver"/>, so a mod's wrap of it is the one that saves.
    /// </summary>
    internal MatchBinding<Sadk.Engine.Mods.ServiceContainer> Services { get; } = new();

    /// <summary>
    /// The save adapter of the match's message list (sim-boundary.md §7), bound by the match while it runs: what a save writes
    /// into the local player's <c>Messages</c> record (<see cref="SaveMatch"/>).
    /// </summary>
    internal MatchBinding<Messages.LocalMessageArchive> MessageArchive { get; } = new();

    /// <summary>
    /// The running match's view, bound by the match while it runs.
    /// </summary>
    internal MatchBinding<MatchView> View { get; } = new();

    /// <summary>
    /// The cinematic screen is open (the pause key does nothing then); set by the cinematic screen once it exists.
    /// </summary>
    public bool CinematicOpen { get; set; }

    /// <summary>
    /// The game is paused (offline only).
    /// </summary>
    public bool Paused => pause.Paused;

    /// <summary>
    /// The pause began (true) or ended (false). The match's audio (<c>Sadk.Presentation.Audio.MatchAudio</c>) pauses and resumes the effects, the
    /// emitters and the voice here, as the original's <c>Sound_PauseAll</c> S 00569ff0 / <c>Sound_ResumeAll</c> S 0056a020 do;
    /// the pause panel fades.
    /// </summary>
    public event Action<bool>? PauseChanged;

    /// <summary>
    /// A match's simulation begins (its game screen is open).
    /// </summary>
    public void Begin(IMatchHost host, MapFacts? map = null)
    {
        Host = host;
        MapInfo = map;
    }

    /// <summary>
    /// The running match's map facts (its name for a save's default name), as the match read them when it was set up; null
    /// outside a match.
    /// </summary>
    public MapFacts? MapInfo { get; private set; }

    /// <summary>
    /// The match's game screen closes: a pause ends with it and its sounds resume (<c>nMenu::Game::OnLeave</c> S 005eb030).
    /// </summary>
    public void End(IMatchHost host)
    {
        if (Host != host) return;
        if (pause.Paused) SetPaused(false);
        if (optionsStop)
        {
            // the options panel's stop ends with the match (the destructor runs with the game screen's)
            optionsStop = false;
            ((SceneTree)Godot.Engine.GetMainLoop()).Paused = false;
        }
        Host = null;
        MapInfo = null;
    }

    /// <summary>
    /// The camera the match is seen through now (set by the match's node); it decides how a left or right click on the world is
    /// made (<see cref="BuildMode.BuildController.WorldClickFires"/>).
    /// </summary>
    public MatchCameraStyle CameraStyle { get; set; }

    /// <summary>
    /// The session hangs (no tick for 2 s of real time, or none yet, or the transport's reason): the game screen's keys
    /// and its left clicks on the world are swallowed, except the pause key (<c>OnChar</c> S 005eb180,
    /// <c>OnMouseButton0Down</c> S 005eaae0); the camera's keys, the wheel and the other buttons stay (camera-input-cutscenes.md
    /// §3.9), and the HUD's buttons still click, while the commands they send are dropped.
    /// </summary>
    public bool Hanging => Host?.Clock.Hang.IsHanging ?? false;

    /// <summary>
    /// Whether the game screen takes a key of <c>action</c> now: the pause key always, the others not while the session
    /// hangs, and while the HUD is hidden only those that open no hidden panel (<see cref="KeysWithoutHud"/>).
    /// </summary>
    public bool TakesKey(string action) => action == PauseAction || !Hanging && (HudShown || KeysWithoutHud.Contains(action));

    /// <summary>
    /// The HUD toggle (<see cref="HudAction"/>): the toggle's hiding of the game screen on or off
    /// (<see cref="MatchView.HideHud"/>: the panels, the world's markers and the mouse pointer).
    /// </summary>
    [Handler(HudAction)]
    void ToggleHud() => View.Target?.ToggleHud();

    /// <summary>
    /// The network info dialog's key (<see cref="NetInfoAction"/>): the dialog opened or closed; nothing outside a network match.
    /// </summary>
    [Handler(NetInfoAction)]
    void ToggleNetInfo() => View.Target?.ToggleNetInfo();

    /// <summary>
    /// The game screen's panels are shown (<see cref="MatchView.HudShown"/>); true outside a match.
    /// </summary>
    public bool HudShown => View.Target?.HudShown ?? true;

    /// <summary>
    /// The HUD was shown (true) or hidden (false); the pause panel follows it.
    /// </summary>
    public event Action<bool>? HudChanged;

    internal void NoteHud(bool shown) => HudChanged?.Invoke(shown);

    /// <summary>
    /// A dialog the player must answer opens: the HUD is shown again (<see cref="MatchView.RevealHud"/>).
    /// </summary>
    internal void RevealHud() => View.Target?.RevealHud();

    /// <summary>
    /// The game screen's keys that work while the HUD is hidden besides the pause: the speed, the HUD toggle, the quick save
    /// and quick load and the settings panel (which shows the HUD again).
    /// </summary>
    static readonly HashSet<string> KeysWithoutHud = new(StringComparer.Ordinal)
    {
        SpeedAction, HudAction, SaveAction, QuickLoadAction, Panels.IngameSettingsPanel.SettingsAction,
    };

    /// <summary>
    /// The pause key (<c>nMenu::System::TogglePause</c> S 005da400): offline only (a local session), with the game screen
    /// open and no cinematic screen. Pausing keeps the time scale, pauses the scene tree (the world's animations, particles
    /// and timers stop; the tick driver goes on without simulation time), takes the hover and focus from the interface,
    /// pauses the sounds and fades the pause panel in; unpausing sets the kept time scale again, at least 1
    /// (<c>nMenu::Game::SetPaused</c> S 005ea9b0). The original's chat line <c>!Pause</c> for a session of another role cannot
    /// happen: the roles that have peers return before it.
    /// </summary>
    [Handler("core.game.pause")]
    void TogglePause()
    {
        if (!LocalPause.Allowed(Host, screenOpen: Host is not null, CinematicOpen)) return;
        SetPaused(!pause.Paused);
    }

    void SetPaused(bool paused)
    {
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        if (paused)
        {
            pause.Pause((float)Godot.Engine.TimeScale);
            tree.Paused = true;
            tree.Root.GuiReleaseFocus();
            PauseChanged?.Invoke(true);
            intents.Emit("core.game.pausepanel");
            return;
        }
        float scale = pause.Resume();
        tree.Paused = false;
        PresentationClock.SetGameSpeed(scale);
        PauseChanged?.Invoke(false);
    }

    // the options panel holds the match (OptionsPanel::ctor S 005e62f0) and whether the tree was paused before it
    bool optionsStop, pausedBeforeOptions;

    /// <summary>
    /// The options panel stops an offline match while it exists (<c>OptionsPanel::ctor</c> S 005e62f0: when the user profile is
    /// set up and the session is in no network role 1..4, the game speed is kept and set to 0, so no tick becomes due): the
    /// remake stops the scene tree and with it the tick driver's time, as the pause does but without the pause panel, its sounds'
    /// pause and its hover reset (those belong to <c>SetPaused</c> S 005ea9b0, not to the options). Nothing in a network session,
    /// and nothing outside a match. A pause and its end meanwhile behave as the original's: the end gives back the speed kept by
    /// the pause, at least 1 (<see cref="LocalPause.Resume"/>), so the match runs on under the panel.
    /// </summary>
    public void StopForOptions()
    {
        if (optionsStop || Host is not { Local: true }) return;
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        pausedBeforeOptions = tree.Paused;
        optionsStop = true;
        tree.Paused = true;
    }

    /// <summary>
    /// The panel is freed (<c>OptionsPanel::dtor</c> S 005e61b0): the kept game speed comes back, so the match runs again unless
    /// it was paused before or is paused now.
    /// </summary>
    public void ResumeAfterOptions()
    {
        if (!optionsStop) return;
        optionsStop = false;
        if (pausedBeforeOptions || pause.Paused || Host is null) return;
        ((SceneTree)Godot.Engine.GetMainLoop()).Paused = false;
    }

    /// <summary>
    /// The speed button (<c>btSpeed</c> of the original's game screen): the next speed of the cycle 1 → 2 → 3 → 1,
    /// <c>floor(current) % 3 + 1</c> (<c>SendCycleGameSpeedCommand</c> S 00782950), as <see cref="SetGameSpeed"/>. Nothing
    /// while paused: the game screen does not read the button then (<c>nMenu::Game::Update</c> S 005efea0 stops before it).
    /// </summary>
    [Handler("core.game.cyclespeed")]
    void CycleSpeed()
    {
        if (Host is not { } host || pause.Paused) return;
        int next = (int)MathF.Floor(host.Clock.TimeScale) % 3 + 1;
        var result = host.Submit(new SetGameSpeed(next));
        if (!result.Queued) GD.Print($"core.game.cyclespeed: {result}");
    }

    /// <summary>
    /// Declares the game screen's input actions (<see cref="Actions"/>) and returns what takes them back.
    /// </summary>
    internal static IDisposable DeclareActions() => DeclareActions(Actions);

    /// <summary>
    /// Declares input actions with their default events and returns what takes them back.
    /// </summary>
    internal static IDisposable DeclareActions(IEnumerable<(string Action, InputEvent[] Events)> actions)
    {
        var declared = actions.Where(a => InputActions.Declare(a.Action, a.Events)).Select(a => a.Action).ToList();
        return new Undo(() => { foreach (var a in declared) InputActions.Remove(a); });
    }
}
