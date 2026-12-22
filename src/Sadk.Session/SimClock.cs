namespace Sadk.Session;

/// <summary>
/// The tick driver's clock after a frame (docs/remake/sim-boundary.md §4.1). Simulation seconds are the scaled time the
/// driver was fed (Godot's process step, which <c>Engine.TimeScale</c> scales): they decide only when a tick runs, never what
/// it computes.
/// </summary>
/// <param name="Tick">the last executed tick, -1 before tick 0</param>
/// <param name="TickInterval">simulation seconds per tick (the registry's <c>GameConfig</c>, 0.1 by default)</param>
/// <param name="NextTickTime">simulation seconds at which tick <c>Tick + 1</c> is due: the original's float32 sum of the tick
/// interval (logic-core.md §3.1), the time the save stores and the simulation reads</param>
/// <param name="Now">accumulated simulation seconds (the original's <c>accumulatedTime</c>)</param>
/// <param name="SimDelta">this frame's simulation seconds as the accumulator took them (the original's <c>frameDelta</c>):
/// one tick interval for a frame over the clamp, the rolled-back difference after a stall</param>
/// <param name="RealDelta">this frame's real seconds: interface, camera, audio</param>
/// <param name="TimeScale">the speed the presentation's time scale follows: the session's <see cref="GameSpeed"/>, or the
/// presentation's local time scale over it (<see cref="SimHost.SetLocalTimeScale"/>)</param>
/// <param name="GameSpeed">the session's game speed (the speed command's, the same on every machine)</param>
/// <param name="Stalled">the transport refused a due tick this frame (the lockstep gate)</param>
/// <param name="Hang">whether the session counts as hanging, and why</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct SimClock(
    int Tick,
    double TickInterval,
    double NextTickTime,
    double Now,
    double SimDelta,
    double RealDelta,
    float TimeScale,
    int GameSpeed,
    bool Stalled,
    HangState Hang)
{
    /// <summary>
    /// The interpolation factor between the previous and the current tick sample (rendering.md §2.2:
    /// <c>1 − (nextTickTime − now) / interval</c>). While stalled, the faithful picture follows the rolled-back accumulator
    /// (the original's saw-tooth); the smooth one (the faithful look switched off) holds at 1 (sim-boundary.md §4.1).
    /// </summary>
    public float Alpha(bool faithful) =>
        Stalled && !faithful ? 1f : Math.Clamp((float)(1.0 - (NextTickTime - Now) / TickInterval), 0f, 1f);
}

/// <summary>
/// Why a session hangs (the original's <c>IsGameHanging</c> S 00408860 and <c>GetHangReason</c> S 0040d260).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public enum HangReason
{
    None,

    /// <summary>
    /// No tick has run yet: the original counts a running match as hanging until its first logic tick was accepted.
    /// </summary>
    NotStarted,

    /// <summary>
    /// The last tick ran longer ago than the hang threshold (2 s of real time).
    /// </summary>
    NoTick,

    /// <summary>
    /// The transport reports a reason of its own (a reconnect, a lost connection).
    /// </summary>
    Transport,
}

/// <summary>
/// The hang state: while hanging, commands submitted without <c>force</c> are dropped, not queued (game-commands.md §3.1).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct HangState(HangReason Reason, string? Detail = null)
{
    public static HangState None => default;
    public bool IsHanging => Reason != HangReason.None;
    public override string ToString() => Reason == HangReason.None ? "running" : Detail is null ? Reason.ToString() : $"{Reason}: {Detail}";
}
