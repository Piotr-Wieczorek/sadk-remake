using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;
using Sadk.Session;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// What a match part needs of the match's driver beyond <see cref="IMatchHost"/> (docs/remake/mod-api.md §5.2): a save now or
/// when every machine takes it, the save's file extension, the command log, the local time scale and the driver's numbers. The
/// match's service (<c>c.Services.Get&lt;IMatchDriver&gt;()</c>), offered by the base game's session part
/// (<see cref="MatchSession"/>) from its install on; core.game's autosave, quick save, save handler, cinematic and performance
/// rows use it as a mod's would.
/// </summary>
[ModApi(Since = "0.4")]
public interface IMatchDriver
{
    /// <summary>
    /// The extension the match's saves are written with: <c>.aav</c>, or <c>.aavx</c> when a mod of the match changes the
    /// simulation (<see cref="SaveGame.FileExtensionFor(World)"/>); fixed for the match.
    /// </summary>
    string SaveExtension { get; }

    /// <summary>
    /// Asks for a save without waiting for it (docs/remake/sim-boundary.md §9): the thread that holds the world captures it
    /// between two ticks, a worker writes the file at <paramref name="path"/> (none: only captured), then
    /// <paramref name="then"/> runs on the main thread, failed or not (<see cref="SaveTicket.Error"/>).
    /// </summary>
    /// <param name="path">the save file, null for a save that is only captured</param>
    /// <param name="messages">the presentation's message lists the save keeps (copied on the calling thread)</param>
    /// <param name="then">called on the main thread when the save is complete or has failed</param>
    /// <param name="gate">the tick of a save every machine of a network match takes after the same tick (<see cref="SaveDue"/>):
    /// the capture lets the ticks go on</param>
    SaveTicket Save(string? path, IMessageArchive? messages = null, Action<SaveTicket>? then = null, int? gate = null);

    /// <summary>
    /// The tick whose save every machine of a network match takes before the ticks go on (the network autosave,
    /// docs/remake/multiplayer.md §9), null while none is due.
    /// </summary>
    int? SaveDue { get; }

    /// <summary>
    /// Writes the session's command log so far with its end (the last tick and the world's state hash then) to
    /// <paramref name="path"/> (the user folder's <c>replays/</c> when null), which <c>Sadk.Headless replay --log=</c> runs again;
    /// false when the file cannot be written.
    /// </summary>
    bool WriteLog(string? path);

    /// <summary>
    /// The presentation's own time scale over the session's game speed while it holds, else null (local, never a command: the
    /// cinematic's ramp, <c>nMenu::Cinematic::Update</c> S 005fb3e0).
    /// </summary>
    float? LocalTimeScale { get; }

    /// <summary>
    /// Sets the local time scale (above 0): how many ticks run per real second, never what a tick computes; it holds until the
    /// session's speed command runs.
    /// </summary>
    void SetLocalTimeScale(float scale);

    /// <summary>
    /// Drops the local time scale: the session's game speed rules again.
    /// </summary>
    void ClearLocalTimeScale();

    /// <summary>
    /// The due ticks that have not run (above 0 the simulation does not keep up with the speed).
    /// </summary>
    int Owed { get; }

    /// <summary>
    /// The milliseconds the simulation's ticks took on the thread that ran them, summed (the performance display's time per tick).
    /// </summary>
    double TickTotalMs { get; }
}

/// <summary>
/// The match's driver service over its tick driver (<see cref="IMatchDriver"/>): what the session part offers
/// (<see cref="MatchSession.Service"/>). Plain C#, no node: a tool or a test drives a host through it as the game does.
/// </summary>
public sealed class SessionDriver : IMatchDriver
{
    readonly SimHost host;
    readonly Func<string> defaultLogPath;

    /// <param name="host">the tick driver</param>
    /// <param name="defaultLogPath">where <see cref="WriteLog"/> writes without a path</param>
    public SessionDriver(SimHost host, Func<string> defaultLogPath)
    {
        this.host = host;
        this.defaultLogPath = defaultLogPath;
        // by the world's catalog and patches, fixed for the match: read as the service is made, before the simulation's thread
        // runs (SaveGame.FileExtensionFor)
        saveExtension = SaveGame.FileExtensionFor(host.World);
    }

    // its members are the interface's alone (explicit): the class is the base game's, the interface the surface
    readonly string saveExtension;

    string IMatchDriver.SaveExtension => saveExtension;

    SaveTicket IMatchDriver.Save(string? path, IMessageArchive? messages, Action<SaveTicket>? then, int? gate) =>
        host.RequestSave(path, messages, then, gate);

    int? IMatchDriver.SaveDue => host.SaveDue;

    float? IMatchDriver.LocalTimeScale => host.LocalTimeScale;

    void IMatchDriver.SetLocalTimeScale(float scale) => host.SetLocalTimeScale(scale);

    void IMatchDriver.ClearLocalTimeScale() => host.ClearLocalTimeScale();

    int IMatchDriver.Owed => host.Owed;

    double IMatchDriver.TickTotalMs => host.TickTotalMs;

    bool IMatchDriver.WriteLog(string? path) => WriteLog(path);

    /// <summary>
    /// The command log was written to the path (<see cref="IMatchDriver.WriteLog"/>).
    /// </summary>
    public event Action<string>? LogWritten;

    /// <summary>
    /// Writing the command log to the path failed, with the reason.
    /// </summary>
    public event Action<string, Exception>? LogFailed;

    /// <summary>
    /// <see cref="IMatchDriver.WriteLog"/>: the command log so far with its end, to <paramref name="path"/> or the default path.
    /// </summary>
    internal bool WriteLog(string? path)
    {
        path ??= defaultLogPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            host.FinishLog().Write(path, host.Commands);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogFailed?.Invoke(path, e);
            return false;
        }
        LogWritten?.Invoke(path);
        return true;
    }
}

/// <summary>
/// A running match's tick driver on the game screen (docs/remake/sim-boundary.md §4): the <see cref="SimDriver"/> that advances
/// the host every frame, the game screen's clock keys (pause, speed) and, for an unattended run, the stop after a number of
/// ticks with the command log written. The match (<see cref="MatchView"/>) or the debug world's overlay owns it; the debug
/// panel (<see cref="SimDebugView"/>) only shows it. Its <see cref="Service"/> is the match's <see cref="IMatchDriver"/>. It
/// runs while the tree is paused, as the original's game screen does.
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
        Service = new SessionDriver(host, () => Path.Combine(OS.GetUserDataDir(), "replays", $"simdebug-{DateTime.Now:yyyyMMdd-HHmmss}.sadkreplay"));
        Service.LogWritten += written => GD.Print($"core.game.simdebug: log written to {written}");
        Service.LogFailed += (failed, e) => GD.PrintErr($"core.game.simdebug: cannot write {failed}: {e.Message}");
    }

    /// <summary>
    /// The tick driver the session advances: the driver's code only (the match's view, the debug world); a part has the
    /// context's <see cref="MatchContext.Host"/> and the match's <see cref="IMatchDriver"/>.
    /// </summary>
    public SimHost Host { get; } = null!;

    /// <summary>
    /// The driver as a match part sees it (<see cref="IMatchHost"/>): what the debug panel shows.
    /// </summary>
    public IMatchHost MatchHost => Host;

    /// <summary>
    /// The match's driver service (<see cref="IMatchDriver"/>) over <see cref="Host"/>, which the session part offers in the
    /// match's services.
    /// </summary>
    public SessionDriver Service { get; } = null!;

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
    /// The command log was written to the path (<see cref="WriteLog"/>, the service's <see cref="IMatchDriver.WriteLog"/>).
    /// </summary>
    public event Action<string>? LogWritten
    {
        add => Service.LogWritten += value;
        remove => Service.LogWritten -= value;
    }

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
            if (!e.IsActionPressed(InputActions.Name(action))) continue;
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
    public bool WriteLog(string? path) => Service.WriteLog(path);
}
