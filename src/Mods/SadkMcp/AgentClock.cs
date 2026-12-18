using Godot;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace SadkMcp;

/// <summary>
/// The agent's clock: with the setting <c>clock=agent</c> the match holds between the agent's calls and runs only while a call
/// waits, so the agent's thinking costs no game time. Holding is the tick driver's (<see cref="SimDriver.Hold"/>, the host's
/// <see cref="ISimHost.SetHeld"/>): for the host neither simulation nor real time passes then, so no tick becomes due and the
/// session does not hang (its hang counts real seconds without a tick), while the agent's commands run between two ticks, as
/// a player's clicks run offline, the questions the game screen and the tools ask of the world are answered, and what a
/// command changed is published and drawn. Nothing in the simulation knows of it; to the world no time passes. With
/// <c>clock=realtime</c> the driver is left alone.
/// <para>
/// A wait releases the driver until the world's tick reaches the target; it is checked after each of the driver's frames
/// (<see cref="SimDriver.Advanced"/>), and the simulation runs on its own thread until it has the hold again, so the ticks of
/// that frame and the one that runs may come on top (none or one at speed 1, more at a higher speed). The first tick always
/// runs, since the session drops commands before it.
/// </para>
/// <para>
/// What the agent's own commands changed (a new site, a finished street) is on the game screen a few frames later; the
/// tools wait for it with a question to the simulation's thread (<c>PlayerTools.Settled</c>) before they look.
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
    public bool Holding => driver is not null && GodotObject.IsInstanceValid(driver) && driver.Hold;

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

    void OnAdvanced(FrameTicks frame)
    {
        if (host is null || !agentMode() || target < 0) return;
        if (host.Clock.Tick >= target) Finish();
    }

    void Run(bool on)
    {
        if (driver is null) return;
        if (driver.Hold == on) driver.Hold = !on;
    }

    void Detach()
    {
        if (driver is not null)
        {
            driver.Advanced -= OnAdvanced;
            if (GodotObject.IsInstanceValid(driver)) driver.Hold = false;
        }
        reached?.TrySetResult(-1);
        reached = null;
        target = -1;
        driver = null;
        host = null;
    }
}
