using Sadk.Engine;
namespace Core.Game.Settlers.Kernels;

/// <summary>
/// The kinds of action the simulation starts on a settler's <see cref="ActionTimer"/> (settlers-jobs.md §2.5; constants in
/// the named movies). The kind tells the presentation which action animation plays; the simulation waits only on
/// <see cref="ActionTimer.Remaining"/>.
/// </summary>
[ModApi]
public static class ActionKinds
{
    /// <summary>
    /// No action running.
    /// </summary>
    public const int None = 0;

    /// <summary>
    /// First half of a pick-up or put-down (<c>Pickup::Start</c>, <c>PickupProduct::Start</c>, <c>Drop::Start</c>).
    /// </summary>
    public const int HandlingFirstHalf = 2;

    /// <summary>
    /// Second half of a pick-up or put-down (<c>Pickup::Update</c>, <c>Drop::Update</c>).
    /// </summary>
    public const int HandlingSecondHalf = 3;

    /// <summary>
    /// Work: <c>Working</c>, <c>ProduceGood</c>, hammering, <c>Fight</c>, <c>RotateCatapult</c>, digging.
    /// </summary>
    public const int Work = 4;

    /// <summary>
    /// The alternative work animation (an exhausted or flagged deposit, <c>ShootCatapult</c>, a digging variant).
    /// </summary>
    public const int AlternativeWork = 5;

    /// <summary>
    /// Dying (<c>Settler::StartDying</c> S 00656760).
    /// </summary>
    public const int Dying = 6;
}

/// <summary>
/// <c>NSettlers::Animation</c> (S 0065f0a0, <c>Settler +0x18</c>; settlers-jobs.md §2.5): the settler's action timer.
/// Simulation state: movies wait on <see cref="Remaining"/> <c>&lt;= 0</c>. Floats are float32 as in the original.
/// <para>
/// A duration of 3.3 lasts 4 ticks: the kind is visible for 3 ticks (remaining 2.3, 1.3, 0.3) and the timer runs out in
/// the 4th. The timer is ticked first in every <c>Settler::Update</c> (§3.2), so a timer started in tick <c>N</c> runs out
/// in tick <c>N + ceil(duration)</c> and the movie that waits for it sees that in the same tick.
/// </para>
/// </summary>
[ModApi]
public sealed class ActionTimer
{
    /// <summary>
    /// <c>+0x04</c>: the running kind (<see cref="ActionKinds"/>), 0 = none.
    /// </summary>
    public int Kind { get; private set; }

    /// <summary>
    /// <c>+0x08</c>: ticks left.
    /// </summary>
    public float Remaining { get; private set; }

    /// <summary>
    /// <c>+0x0c</c>: the duration the timer was started with; kept by <see cref="Reset"/>.
    /// </summary>
    public float Total { get; private set; }

    /// <summary>
    /// The test every movie makes: <c>remaining &lt;= 0</c>.
    /// </summary>
    public bool RanOut => Remaining <= 0f;

    /// <summary>
    /// The ticks since the start, <c>total − remaining</c> (float32; the dying rule compares it with 14.0 exactly).
    /// </summary>
    public float Elapsed => Total - Remaining;

    /// <summary>
    /// <c>Animation::Start(kind, duration)</c> S 0065f080: sets kind, remaining and total.
    /// </summary>
    public void Start(int kind, float duration)
    {
        Remaining = duration;
        Kind = kind;
        Total = duration;
        Started?.Invoke(this);
    }

    /// <summary>
    /// Called after every <see cref="Start"/>: the presentation's notice (<c>ActionTimerStarted</c>), never read back.
    /// </summary>
    public Action<ActionTimer>? Started { get; set; }

    /// <summary>
    /// <c>Animation::Tick</c> S 0065f040: when a kind runs, <c>remaining −= 1</c>; at <c>&lt;= 0</c> kind and remaining
    /// become 0.
    /// </summary>
    public void Tick()
    {
        if (Kind == ActionKinds.None) return;
        float r = Remaining - 1.0f;
        Remaining = r;
        if (r <= 0f)
        {
            Kind = ActionKinds.None;
            Remaining = 0f;
        }
    }

    /// <summary>
    /// <c>Animation::Reset</c> S 0065f030: kind and remaining 0, total kept. Every walk start calls it
    /// (<c>StartRoughMove</c> S 00657480, <c>MoveToFinePos</c> S 006574d0), whether or not the walk starts.
    /// </summary>
    public void Reset()
    {
        Kind = ActionKinds.None;
        Remaining = 0f;
    }

    /// <summary>
    /// Restores a saved timer (<c>NSettlers::Animation::Load</c>); not hashed (logic-core.md §8).
    /// </summary>
    public void Restore(int kind, float remaining, float total)
    {
        Kind = kind;
        Remaining = remaining;
        Total = total;
    }
}
