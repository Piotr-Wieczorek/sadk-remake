namespace Core.Game.Settlers.Kernels;

/// <summary>
/// <c>NMovement::Interpolator</c> (ctor S 00774ae0; settlers-jobs.md §3.8.1): the progress of the current step, shared by a
/// movement's cell-grid and fine-grid movers. All arithmetic is float32 in the original's order (the x87 runs at 24-bit
/// precision, app-shell.md §3.3; C# <c>float</c> rounds the same way).
/// <list type="bullet">
/// <item><see cref="Progress"/> −1 = not moving; "moving" tests are <c>progress &gt;= 0</c>.</item>
/// <item>A step starts at <c>progress = carryOver</c> (<see cref="SyncValue"/>); every tick <see cref="Advance"/> adds the
/// step rate; at <c>progress &gt;= 1</c> the overshoot is kept in <see cref="CarryOver"/>; the step is complete when
/// <c>progress &gt; 1</c> (strictly).</item>
/// <item>Every walk start zeroes progress and carry (<see cref="Zero"/>), so the carry lives only within one walk: every
/// free walk, every street leg and every fine walk starts at 0.</item>
/// </list>
/// </summary>
public sealed class Interpolator
{
    /// <summary>
    /// <c>+0x04</c>: the progress of the current step; −1 when not moving.
    /// </summary>
    public float Progress
    {
        get => progress;
        private set
        {
            bool was = progress >= 0f;
            progress = value;
            if (was != value >= 0f) MovingChanged?.Invoke();
        }
    }

    float progress = -1f;

    /// <summary>
    /// Called when <see cref="IsMoving"/> changes (a walk or step starts, the movement ends): the owner marks what the
    /// presentation draws of it (docs/remake/sim-boundary.md §4.4). Presentation bookkeeping: the simulation's results do not
    /// depend on it.
    /// </summary>
    internal Action? MovingChanged { get; set; }

    /// <summary>
    /// <c>+0x08</c>: the overshoot of the last advance that reached 1; not cleared when a step does not complete.
    /// </summary>
    public float CarryOver { get; private set; }

    /// <summary>
    /// <c>+0x0c</c>: progress per tick of the current step (<see cref="StepRate"/>).
    /// </summary>
    public float StepRate { get; set; }

    /// <summary>
    /// <c>progress &gt;= 0</c> (false for NaN, as the original's unordered compare).
    /// </summary>
    public bool IsMoving => Progress >= 0f;

    /// <summary>
    /// The current step is complete: <c>progress &gt; 1</c>.
    /// </summary>
    public bool StepComplete => Progress > 1f;

    /// <summary>
    /// <c>Interpolator::Reset</c> S 007749f0: progress −1, carry 0 (the movement ends).
    /// </summary>
    public void Reset()
    {
        Progress = -1f;
        CarryOver = 0f;
    }

    /// <summary>
    /// <c>Interpolator::Zero04_08</c> S 007749e0, a walk start: carry 0, progress 0.
    /// </summary>
    public void Zero()
    {
        CarryOver = 0f;
        Progress = 0f;
    }

    /// <summary>
    /// <c>Interpolator::SyncValue</c> S 00774a00, a step start: <c>progress = carryOver</c>.
    /// </summary>
    public void SyncValue() => Progress = CarryOver;

    /// <summary>
    /// <c>Interpolator::Advance</c> S 00774a10: <c>progress = (float)(stepRate + progress)</c>; if <c>progress &gt;= 1</c>,
    /// <c>carryOver = (float)(progress − 1)</c>.
    /// </summary>
    public void Advance()
    {
        float p = StepRate + Progress;
        Progress = p;
        if (p >= 1f) CarryOver = p - 1f;
    }

    /// <summary>
    /// Restores a saved interpolator (<c>Interpolator::Load</c>).
    /// </summary>
    public void Restore(float progress, float carryOver, float stepRate)
    {
        Progress = progress;
        CarryOver = carryOver;
        StepRate = stepRate;
    }
}

/// <summary>
/// The step rate of one step (settlers-jobs.md §3.8.1), float32 in the original's operation order. With the shipped speed
/// 0.058 and factor 1.0 the cell rate is <c>0.057999995f</c> (not 0.058f) and the fine rate <c>0.23199998f</c>, so flat
/// cells take 18, 17, 17, 17, 18, ... ticks and fine steps 5, 4, 4, ...
/// </summary>
public static class StepRate
{
    /// <summary>
    /// <c>NMovement::Rough::BeginStep</c> S 00773a40: <c>1.0 / ((float)dist / (slopeFactor · speed))</c>. <c>speed</c> is the
    /// settler's base speed already scaled for its owner (<c>SacrificeModifierQuery::GetScaledValueForUnitKind</c>
    /// S 00663310), <c>slopeFactor</c> the cell step factor (<c>SlopeRules.CellStepFactor</c>).
    /// </summary>
    public static float Cell(int distance, float slopeFactor, float speed)
    {
        float v = slopeFactor * speed;
        float steps = distance / v;
        return 1.0f / steps;
    }

    /// <summary>
    /// <c>NMovement::Fine::BeginStep</c> S 00773ec0: <c>1.0 / ((float)dist / (slopeFactor · speed · 4.0))</c>.
    /// </summary>
    public static float Fine(int distance, float slopeFactor, float speed)
    {
        float v = slopeFactor * speed;
        v *= 4.0f;
        float steps = distance / v;
        return 1.0f / steps;
    }
}
