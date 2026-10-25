namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A building's door (the "work cycle" of <c>S2CG::Building</c>: <c>workCyclePending</c>, <c>workCycleEndTime</c>;
/// sadk-resurrected <c>docs/sim/rendering.md</c> §3.9 "Door and work animations", <c>docs/sim/audio.md</c> §3.9), separate from
/// Godot so the tests can run it. Times are the logic clock's (<c>timeInfo[0]</c>, the time of the next tick), as float32.
/// </summary>
public sealed class DoorCycle
{
    /// <summary>
    /// <c>workCyclePending</c>: the door is open and will close.
    /// </summary>
    public bool Pending { get; private set; }

    /// <summary>
    /// <c>workCycleEndTime</c>: when it closes; −1 while closed.
    /// </summary>
    public float CloseTime { get; private set; } = -1f;

    /// <summary>
    /// <c>Building::TriggerWorkCycle</c> S 006aa640: the close time moves to <paramref name="time"/> + 0.6 at every trigger; true
    /// when no cycle was pending, so the door opens now (the caller plays <c>DoorOpen</c> and its sound when the building has a
    /// model and is not under construction; the cycle is pending either way).
    /// </summary>
    public bool Trigger(float time)
    {
        CloseTime = (float)(time + BuildingRules.DoorHoldSeconds);
        if (Pending) return false;
        Pending = true;
        return true;
    }

    /// <summary>
    /// The door step of <c>Building::Update</c> S 006abcf0 (per logic tick, not while demolishing): with a cycle pending and
    /// <c>CloseTime &lt;= time</c> the cycle ends (true: the caller plays <c>PlayStateAnimation(1)</c> S 006aa3b0, the closing
    /// clip and its sound).
    /// </summary>
    public bool Close(float time)
    {
        if (!Pending || !(CloseTime <= time)) return false;
        CloseTime = -1f;
        Pending = false;
        return true;
    }

    /// <summary>
    /// The clips stop (the building is under construction again): no cycle pending.
    /// </summary>
    public void Reset()
    {
        Pending = false;
        CloseTime = -1f;
    }
}
