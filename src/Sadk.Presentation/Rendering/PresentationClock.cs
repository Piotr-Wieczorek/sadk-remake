using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The game's two clocks (docs/remake/renderer.md §17), one for the whole game.
/// <para>
/// <see cref="Game"/>, the presentation clock, advances by Godot's process step, which <c>Engine.TimeScale</c> scales,
/// and stands still while the scene tree is paused (<c>SceneTree.Paused</c>). The shaders read it as the global
/// <c>sadk_time</c>; animations, particles, timers and tweens that Godot runs follow the same time scale and pause by
/// themselves.
/// </para>
/// <para>
/// <see cref="Real"/> is wall time since the game started (<c>Time.GetTicksUsec</c>): never scaled, never paused.
/// Cameras, the interface and anything the player drives while the game is paused or sped up move with it
/// (<see cref="RealDelta"/>); the shaders read it as <c>sadk_real_time</c>.
/// </para>
/// <para>
/// Game speed (sim-boundary.md §4): the simulation's tick driver, once it exists, adds <see cref="GameDelta"/> to
/// its accumulator and runs one fixed tick per 0.1 s of it, so <c>Engine.TimeScale</c> is the game speed and frame
/// timing decides only when a tick runs, never what it computes. The speed is set through <see cref="SetGameSpeed"/>,
/// only from simulation state (the speed command's tick, a cut-scene's blend), never by presentation code. Pausing a game
/// without peers sets <c>SceneTree.Paused</c>; nodes that must keep working then (the interface, the camera, the
/// renderer's mirror and fog) run with <c>ProcessMode.Always</c>.
/// </para>
/// <para>
/// <see cref="ClockDriver"/> advances it once per frame before any other node; <see cref="Advance"/> does not touch Godot,
/// so tests drive the clock with it. A part of the game or a mod reads a renderer's clock through
/// <see cref="IPresentationClock"/> (<c>WorldRenderer.Clock</c>); only the driver advances it.
/// </para>
/// </summary>
public sealed class PresentationClock : IPresentationClock
{
    double realStart = double.NaN;
    double lastReal;

    /// <summary>
    /// The game's clock.
    /// </summary>
    public static PresentationClock Current { get; } = new();

    /// <summary>
    /// Presentation time in seconds: scaled by the game speed, stopped while paused.
    /// </summary>
    public double Game { get; private set; }

    /// <summary>
    /// How far <see cref="Game"/> moved in the last frame (0 while paused).
    /// </summary>
    public double GameDelta { get; private set; }

    /// <summary>
    /// Real time in seconds since the first frame.
    /// </summary>
    public double Real { get; private set; }

    /// <summary>
    /// How far <see cref="Real"/> moved in the last frame.
    /// </summary>
    public double RealDelta { get; private set; }

    /// <summary>
    /// Whether the scene tree was paused in the last frame.
    /// </summary>
    public bool Paused { get; private set; }

    /// <summary>
    /// One frame: <c>scaledDelta</c> is Godot's process step (already scaled by <c>Engine.TimeScale</c>), <c>realNow</c> a
    /// reading of a wall clock in seconds, <c>paused</c> whether the scene tree is paused.
    /// </summary>
    public void Advance(double scaledDelta, double realNow, bool paused)
    {
        if (double.IsNaN(realStart)) realStart = lastReal = realNow;
        RealDelta = Math.Max(0, realNow - lastReal);
        lastReal = realNow;
        Real = realNow - realStart;
        Paused = paused;
        GameDelta = paused ? 0 : Math.Max(0, scaledDelta);
        Game += GameDelta;
    }

    /// <summary>
    /// Sets the game speed (<c>Engine.TimeScale</c>); only simulation state may call this. A speed of 0 or below is
    /// refused: pausing is <c>SceneTree.Paused</c>, which Godot's own animations, particles and timers obey.
    /// </summary>
    public static void SetGameSpeed(double speed)
    {
        if (!(speed > 0)) throw new ArgumentOutOfRangeException(nameof(speed), speed, "the game speed must be above 0; pause with SceneTree.Paused");
        Godot.Engine.TimeScale = speed;
    }
}

/// <summary>
/// What a part reads of a presentation clock (<see cref="PresentationClock"/>): the game's time, scaled by the game speed
/// and stopped while paused, and real time, with the step of the last frame of each. Advancing the clock and setting the
/// game speed are the driver's (<see cref="ClockDriver"/>, the simulation's driver), not a part's.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IPresentationClock
{
    /// <summary>
    /// Presentation time in seconds: scaled by the game speed, stopped while paused.
    /// </summary>
    double Game { get; }

    /// <summary>
    /// How far <see cref="Game"/> moved in the last frame (0 while paused).
    /// </summary>
    double GameDelta { get; }

    /// <summary>
    /// Real time in seconds since the first frame: never scaled, never paused.
    /// </summary>
    double Real { get; }

    /// <summary>
    /// How far <see cref="Real"/> moved in the last frame; what the player drives (a camera, the interface) moves by it.
    /// </summary>
    double RealDelta { get; }

    /// <summary>
    /// Whether the scene tree was paused in the last frame.
    /// </summary>
    bool Paused { get; }
}

/// <summary>
/// Advances <see cref="PresentationClock.Current"/> every frame, before every other node, also while the tree is paused,
/// and hands both clocks to the shaders (<c>sadk_time</c>, <c>sadk_real_time</c>, wrapped at an hour so float precision
/// holds). There is one, under the tree's root: the game adds it at the start, a world renderer where none is
/// (<see cref="Ensure"/>).
/// </summary>
public sealed partial class ClockDriver : Node
{
    static ClockDriver? instance;

    public ClockDriver()
    {
        Name = "Clock";
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = int.MinValue;
    }

    public override void _EnterTree() => instance = this;

    public override void _ExitTree()
    {
        if (instance == this) instance = null;
    }

    // the globals it sets exist even where no game declared them (a tool drawing with a world renderer)
    public override void _Ready() => RenderGlobals.DeclareAll();

    public override void _Process(double delta)
    {
        var clock = PresentationClock.Current;
        clock.Advance(delta, Time.GetTicksUsec() / 1e6, GetTree().Paused);
        RenderGlobals.Set("sadk_time", (float)(clock.Game % 3600));
        RenderGlobals.Set("sadk_real_time", (float)(clock.Real % 3600));
    }

    /// <summary>
    /// Adds the driver under the tree's root unless it is there (or on its way there) already.
    /// </summary>
    public static void Ensure(Node inTree)
    {
        if (instance is not null && IsInstanceValid(instance)) return;
        instance = new ClockDriver();
        inTree.GetTree().Root.CallDeferred(Node.MethodName.AddChild, instance);
    }
}
