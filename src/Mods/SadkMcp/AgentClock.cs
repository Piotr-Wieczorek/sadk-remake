using Godot;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace SadkMcp;

/// <summary>
/// The agent's clock: with the setting <c>clock=agent</c> the match holds between the agent's calls and runs only while a call
/// waits, so the agent's thinking costs no game time. Holding switches the tick driver's node off (<c>ProcessMode</c>
/// <c>Disabled</c>): the host then gets neither simulation nor real seconds, so no tick becomes due and the session does not hang
/// (its hang counts real seconds without a tick), and the agent's commands still run at once between two ticks, as a player's
/// clicks run offline. Nothing in the simulation knows of it; to the world no time passes. With <c>clock=realtime</c> the driver
/// is left alone.
/// <para>
/// A wait releases the driver until the world's tick reaches the target; it is checked after each of the driver's frames
/// (<see cref="SimDriver.Advanced"/>), so a frame that runs several ticks (a slow frame at speed 3) may overshoot by those.
/// The first tick always runs, since the session drops commands before it.
/// </para>
/// <para>
/// While the match holds, the driver publishes nothing either: what the agent's own commands changed (a new site, a finished
/// street) is in the world but not yet on the game screen, which draws from the published events. A click on such an object
/// finds nothing until the next advance, as a player's click in the frame of their own command would. The tools say so
/// (<see cref="Advances"/>).
/// </para>
/// </summary>
public sealed class AgentClock
{
    readonly GameScreen screen;
    readonly Func<bool> agentMode;
    SimDriver? driver;
    ISimHost? host;
    int target = -1;
    TaskCompletionSource<int>? reached;

    public AgentClock(GameScreen screen, Func<bool> agentMode)
    {
        this.screen = screen;
        this.agentMode = agentMode;
    }

    /// <summary>
    /// The match holds now (agent clock, the first tick done, no wait running).
    /// </summary>
    public bool Holding => driver is not null && driver.ProcessMode == Node.ProcessModeEnum.Disabled;

    public bool AgentMode => agentMode();

    /// <summary>
    /// Once a frame: follows the match's driver as it comes and goes, and holds or releases it.
    /// </summary>
    public void Update()
    {
        var d = screen.Driver;
        if (d != driver)
        {
            Detach();
            if (d?.Host is { } h)
            {
                driver = d;
                host = h;
                d.Advanced += OnAdvanced;
            }
        }
        if (driver is null || host is null) return;
        if (!agentMode())
        {
            Run(true);
            Finish();
            return;
        }
        Run(host.Clock.Tick < 0 || target > host.Clock.Tick);
    }

    /// <summary>
    /// Lets the match run <paramref name="ticks"/> ticks and completes with the tick reached (or the tick at the moment the match
    /// ends or the wait is given up).
    /// </summary>
    public Task<int> RunTicks(int ticks)
    {
        if (host is null) return Task.FromResult(-1);
        Finish();
        target = host.Clock.Tick + Math.Max(1, ticks);
        reached = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Run(true);
        return reached.Task;
    }

    /// <summary>
    /// Ends a running wait where the match stands now (a time-out); the match holds again.
    /// </summary>
    public void Finish()
    {
        target = -1;
        var r = reached;
        reached = null;
        r?.TrySetResult(host?.Clock.Tick ?? -1);
        if (driver is not null && host is not null && agentMode() && host.Clock.Tick >= 0) Run(false);
    }

    /// <summary>
    /// The driver back to its own clock (unload).
    /// </summary>
    public void Release()
    {
        target = -1;
        reached?.TrySetResult(host?.Clock.Tick ?? -1);
        reached = null;
        Detach();
    }

    /// <summary>
    /// The driver's advances so far: each publishes what happened since the one before (the ticks' events and those of the
    /// commands sent between them), so the game screen draws it.
    /// </summary>
    public long Advances { get; private set; }

    void OnAdvanced(FrameTicks frame)
    {
        Advances++;
        if (host is null || !agentMode() || target < 0) return;
        if (host.Clock.Tick >= target) Finish();
    }

    void Run(bool on)
    {
        if (driver is null) return;
        var mode = on ? Node.ProcessModeEnum.Always : Node.ProcessModeEnum.Disabled;
        if (driver.ProcessMode != mode) driver.ProcessMode = mode;
    }

    void Detach()
    {
        if (driver is not null)
        {
            driver.Advanced -= OnAdvanced;
            if (GodotObject.IsInstanceValid(driver)) driver.ProcessMode = Node.ProcessModeEnum.Always;
        }
        reached?.TrySetResult(-1);
        reached = null;
        target = -1;
        driver = null;
        host = null;
    }
}
