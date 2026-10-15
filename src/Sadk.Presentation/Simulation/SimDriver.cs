using Godot;
using Sadk.Presentation.Rendering;
using Sadk.Session;

namespace Sadk.Presentation.Simulation;

/// <summary>
/// The tick driver's node (docs/remake/sim-boundary.md §4.1, §4.2): every frame it advances its host with Godot's process
/// step, which <c>Engine.TimeScale</c> scales (so the game speed is the time scale), and the real step of the presentation
/// clock; then it hands the frame's tick records to its consumers in order (<see cref="Published"/>), and sets the time
/// scale from the simulation's game speed when the speed command changed it. Nothing else sets the time scale of a match.
/// <para>
/// It is pausable: while the scene tree is paused (an offline pause, <c>SceneTree.Paused</c>) it is not processed and no tick
/// runs, and Godot's animations, particles and timers stop with it. It runs in <c>_Process</c>, not in the physics step: a
/// stall or a pause must not make physics frames that Godot would interpolate across (godot-capabilities.md §6). When it
/// leaves the tree the time scale goes back to 1. A simulation that throws stops: the driver keeps the exception
/// (<see cref="Failure"/>) and advances no further.
/// </para>
/// </summary>
public sealed partial class SimDriver : Node
{
    public SimDriver()
    {
        Name = "SimDriver";
        ProcessMode = ProcessModeEnum.Pausable;
    }

    /// <summary>
    /// The host it advances; none: the driver idles.
    /// </summary>
    public ISimHost? Host { get; set; }

    /// <summary>
    /// Each published tick record, in order, after the frame's advance.
    /// </summary>
    public event Action<TickRecord>? Published;

    /// <summary>
    /// After every frame's advance and its records.
    /// </summary>
    public event Action<FrameTicks>? Advanced;

    /// <summary>
    /// The simulation threw; the driver stopped.
    /// </summary>
    public event Action<Exception>? Failed;

    public Exception? Failure { get; private set; }

    public override void _Process(double delta)
    {
        if (Host is not { } host || Failure is not null) return;
        FrameTicks frame;
        try { frame = host.Advance(delta, PresentationClock.Current.RealDelta); }
        catch (Exception e)
        {
            Failure = e;
            GD.PrintErr($"the simulation stopped at tick {host.Clock.Tick}: {e}");
            Failed?.Invoke(e);
            return;
        }
        foreach (var record in frame.Records) Published?.Invoke(record);
        Advanced?.Invoke(frame);
        float speed = host.Clock.TimeScale;
        if (speed > 0 && Math.Abs(Godot.Engine.TimeScale - speed) > 1e-6) PresentationClock.SetGameSpeed(speed);
    }

    public override void _ExitTree()
    {
        if (Godot.Engine.TimeScale != 1) PresentationClock.SetGameSpeed(1);
    }
}
