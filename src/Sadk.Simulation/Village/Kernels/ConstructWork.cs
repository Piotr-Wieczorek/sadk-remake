using Core.Game.Logic;
using Sadk.Engine.Content;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The builder's work on one unit of material: the arithmetic of <c>NMovie::Construct</c> (<c>Start</c> S 0077fe70,
/// <c>Update</c> S 0077fb50; village-buildings.md §3.4 steps 2 to 5). The settler side (walking, the hammer animation)
/// stays with the caller, which calls <see cref="Update"/> on every update in which the builder is not moving and
/// does what the returned step says.
/// <para>
/// One unit is 4 walks and 4 × <c>trunc(constructTime)</c> + 1 strokes (121 with the shipped <c>cfg_setConstructTime(30)</c>)
/// of <c>workPerStroke = (1 / total) / (constructTime × 4)</c>, slightly more than <c>1 / total</c>. A stroke after
/// which nothing remains ends the strokes of that position; the positions not yet visited are still walked, each with
/// one stroke that changes nothing. <c>workPerStroke</c> is fixed for the whole unit, so the strokes of the last frame
/// unit left after the frame phase reached 0 go to the main phase at the frame's rate.
/// </para>
/// </summary>
public sealed partial class ConstructWork
{
    /// <summary>
    /// The builder positions of one unit (the four <c>bp_setConstructionPosition</c> points; cases 0..3 of S 0077fb50).
    /// </summary>
    public static int PositionCount => 4;

    /// <summary>
    /// The next builder position, 0..3; 4 after the fourth walk (the final stroke) (+0x08).
    /// </summary>
    public int Phase { get; private set; }

    /// <summary>
    /// Strokes left at the current position (+0x10).
    /// </summary>
    public int StrokesLeft { get; private set; }

    /// <summary>
    /// The work of one stroke (+0x0c), fixed by <see cref="Start"/>.
    /// </summary>
    public float WorkPerStroke { get; private set; }

    /// <summary>
    /// <c>workPerStroke = (1 / total) / (constructTime × 4)</c> in float32 (S 0077fe70; the 4.0 is a float constant of the
    /// code, one share per builder position, <see cref="PositionCount"/>). A list without units or a construction time of 0
    /// (a mod's data; a negative time is refused when the data loads) is built by one stroke: an infinite share, the
    /// original's x87 quotient made explicit. <see cref="ConstructionSite.AdvanceWork"/> clamps the remaining to 0 and
    /// reports the completion as the crossing below 0 (a share of exactly 1 would stop on 0 and report nothing).
    /// </summary>
    public static float ComputeWorkPerStroke(int totalUnits, float constructTime) =>
        totalUnits > 0 && constructTime > 0f ? 1f / totalUnits / (constructTime * PositionCount) : float.PositiveInfinity;

    /// <summary>
    /// <c>Construct::Start</c> S 0077fe70 on the effective construction: phase and strokes to 0; <c>total</c> = the total
    /// units of <c>cost</c> when the frame phase is done, else of <c>frameCost</c> (both lists of the type being built);
    /// then one unit leaves the site stock: in the frame phase the first <c>frameCost</c> good (a <c>RemoveOne</c> that
    /// may fail), in the main phase the first good of <c>cost</c>, in list order, that the stock holds (none: nothing).
    /// </summary>
    public void Start(ConstructionSite site, IReadOnlyList<GoodAmount> frameCost, IReadOnlyList<GoodAmount> cost, float constructTime)
    {
        Phase = 0;
        StrokesLeft = 0;
        bool frameDone = site.IsFramePhaseDone;
        WorkPerStroke = ComputeWorkPerStroke(GoodLists.TotalUnits(frameDone ? cost : frameCost), constructTime);
        if (frameDone)
        {
            foreach (var entry in cost)
                if (GoodLists.GoodOf(entry) is { } good && site.Stock.HasGood(good))
                {
                    site.Stock.RemoveOne(good);
                    break;
                }
        }
        else if (frameCost.Count > 0 && GoodLists.GoodOf(frameCost[0]) is { } first)
            site.Stock.RemoveOne(first);
    }

    /// <summary>
    /// <c>Construct::Update</c> S 0077fb50 for an update in which the builder is not moving. <c>hammerEnded</c>: the
    /// settler's action timer has run out (<c>owner+0x20 &lt;= 0</c>).
    /// <list type="bullet">
    /// <item>Strokes left: one stroke (<see cref="ConstructStepKind.Stroke"/>; restart the hammer animation, kind 4 for
    /// <c>constructTime</c> ticks, when it had ended); when nothing remains afterwards the strokes of the position end.</item>
    /// <item>No strokes left and the hammer still running: <see cref="ConstructStepKind.Wait"/>.</item>
    /// <item>No strokes left, phases 0..3: <see cref="ConstructStepKind.Walk"/> to position <see cref="ConstructStep.Position"/>
    /// (the caller resets the animation and moves the builder); the position gets <c>trunc(constructTime)</c> strokes.</item>
    /// <item>Phase 4: the final stroke; when nothing remains the site is completed and its stock cleared (the caller
    /// clears the ware requests); <see cref="ConstructStepKind.Finished"/>, the action ends.</item>
    /// </list>
    /// </summary>
    public ConstructStep Update(ConstructionSite site, bool hammerEnded, float constructTime)
    {
        if (StrokesLeft >= 1)
        {
            StrokesLeft--;
            bool notified = site.AdvanceWork(WorkPerStroke);
            if (site.RemainingA <= 0f && site.RemainingB <= 0f) StrokesLeft = 0;
            return new ConstructStep(ConstructStepKind.Stroke, -1, hammerEnded, notified, false);
        }
        if (!hammerEnded) return new ConstructStep(ConstructStepKind.Wait, -1, false, false, false);
        if (Phase < PositionCount)
        {
            int position = Phase;
            StrokesLeft = (int)constructTime;
            Phase++;
            return new ConstructStep(ConstructStepKind.Walk, position, false, false, false);
        }
        bool done = site.AdvanceWork(WorkPerStroke);
        bool completed = !site.IsUnderConstruction;
        if (completed)
        {
            done |= site.Complete();
            site.Stock.Clear();
        }
        return new ConstructStep(ConstructStepKind.Finished, -1, false, done, completed);
    }
}

/// <summary>
/// What <see cref="ConstructWork.Update"/> did and asks the caller to do.
/// </summary>
public enum ConstructStepKind
{
    /// <summary>
    /// Nothing: the hammer animation of the last stroke is still running.
    /// </summary>
    Wait,

    /// <summary>
    /// One stroke of work was applied.
    /// </summary>
    Stroke,

    /// <summary>
    /// Walk to the next builder position.
    /// </summary>
    Walk,

    /// <summary>
    /// The final stroke was applied; the action ends.
    /// </summary>
    Finished,
}

/// <summary>
/// One step of the builder's work.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Position">For <see cref="ConstructStepKind.Walk"/>: the builder position 0..3 to walk to; else -1.</param>
/// <param name="RestartHammer">For a stroke: the hammer animation had ended and is started again.</param>
/// <param name="BuildingCompleted">The "building completed" notification was raised (the main phase dropped below 0).</param>
/// <param name="SiteCompleted">For <see cref="ConstructStepKind.Finished"/>: no work remains; the site was completed.</param>
public readonly record struct ConstructStep(ConstructStepKind Kind, int Position, bool RestartHammer, bool BuildingCompleted, bool SiteCompleted);
