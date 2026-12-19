using Godot;
using Sadk.Engine.Intents;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// A running match's tick driver on the game screen (docs/remake/sim-boundary.md §4): the <see cref="SimDriver"/> that advances
/// the host every frame, the game screen's clock keys (pause, speed) and, for an unattended run, the stop after a number of
/// ticks with the command log written. The match (<see cref="MatchView"/>) or the debug world's overlay owns it; the debug
/// panel (<see cref="SimDebugView"/>) only shows it. It runs while the tree is paused, as the original's game screen does.
/// </summary>
public sealed partial class MatchSession : Node
{
    readonly SimDriver driver = new();
    readonly CurrentMatch match = null!;
    readonly IntentEmitter intents = null!;
    readonly Action<string>? hotkeyClick;
    readonly int ticks;
    readonly string? log;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MatchSession() { }

    /// <param name="host">the tick driver it advances</param>
    /// <param name="match">the game's current match (pause, keys)</param>
    /// <param name="intents">where its keys emit</param>
    /// <param name="ticks">an unattended run's tick count (0: it runs on)</param>
    /// <param name="log">where the unattended run writes its command log (null: not written)</param>
    /// <param name="hotkeyClick">clicks a HUD button for its hotkey (the game screen's frame; null without one)</param>
    public MatchSession(SimHost host, CurrentMatch match, IntentEmitter intents, int ticks = 0, string? log = null, Action<string>? hotkeyClick = null)
    {
        Name = "MatchSession";
        ProcessMode = ProcessModeEnum.Always;
        Host = host;
        this.match = match;
        this.intents = intents;
        this.ticks = ticks;
        this.log = log;
        this.hotkeyClick = hotkeyClick;
        driver.Host = host;
    }

    public SimHost Host { get; } = null!;

    /// <summary>
    /// The tick driver's node: its <see cref="SimDriver.Published"/> records reach the match's consumers in order.
    /// </summary>
    public SimDriver Driver => driver;

    /// <summary>
    /// After the unattended run's <c>ticks</c>, or when the simulation failed: whether the log was written (when asked) and the
    /// simulation did not fail.
    /// </summary>
    public event Action<bool>? Finished;

    /// <summary>
    /// The command log was written to the path (<see cref="WriteLog"/>).
    /// </summary>
    public event Action<string>? LogWritten;

    /// <summary>
    /// The unattended run ended or the simulation failed.
    /// </summary>
    public bool Done { get; private set; }

    /// <summary>
    /// The driver stops advancing the host.
    /// </summary>
    public void Stop() => driver.Host = null;

    public override void _Ready()
    {
        driver.Advanced += _ => Check();
        driver.Failed += _ => Finish(false);
        AddChild(driver);
    }

    /// <summary>
    /// The game screen's keys: the pause key always; the others are swallowed while the session hangs
    /// (<see cref="CurrentMatch.TakesKey"/>). The camera's keys are not the game screen's and stay.
    /// </summary>
    public override void _UnhandledInput(InputEvent e)
    {
        foreach (var (action, intent) in new[] { (CurrentMatch.PauseAction, "core.game.pause"), (CurrentMatch.SpeedAction, "core.game.cyclespeed"),
                     (CurrentMatch.HudAction, CurrentMatch.HudAction), (CurrentMatch.NetInfoAction, CurrentMatch.NetInfoAction) })
        {
            if (!e.IsActionPressed(action)) continue;
            GetViewport().SetInputAsHandled();
            if (!match.TakesKey(action)) return;
            // btSpeed's hotkey v clicks it while it is shown and enabled (HandleHotkey S 0049ffc0); the pause is no button
            if (action == CurrentMatch.SpeedAction) hotkeyClick?.Invoke("btSpeed");
            intents.Emit(intent);
            return;
        }
    }

    void Check()
    {
        if (Done || ticks <= 0 || Host.Clock.Tick < ticks - 1) return;
        driver.Host = null;
        var finished = Host.FinishLog();
        GD.Print($"core.game.simdebug: {finished.EndTick + 1} ticks, net tick {Host.Net.NetTick}, {finished.Commands.Count} commands, state hash {finished.EndStateHash:x8}");
        Finish(log is null || WriteLog(log));
    }

    void Finish(bool ok)
    {
        if (Done) return;
        Done = true;
        Finished?.Invoke(ok && driver.Failure is null);
    }

    /// <summary>
    /// Writes the command log (to the user folder's <c>replays/</c> when no path is given); false when it cannot.
    /// </summary>
    public bool WriteLog(string? path)
    {
        path ??= Path.Combine(OS.GetUserDataDir(), "replays", $"simdebug-{DateTime.Now:yyyyMMdd-HHmmss}.sadkreplay");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var written = Host.FinishLog();
            written.Write(path, Host.Commands);
            LogWritten?.Invoke(path);
            GD.Print($"core.game.simdebug: log written to {path}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PrintErr($"core.game.simdebug: cannot write {path}: {e.Message}");
            return false;
        }
    }
}
