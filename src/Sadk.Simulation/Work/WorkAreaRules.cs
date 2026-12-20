using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The base game's searches of a workplace for its work (mod-surface.md E6), what <see cref="IWorkAreaRule"/> is asked for.
/// <c>[decision: closed — the original's searches]</c>: one value per search site of the original; a mod's own search asks
/// the rule as it likes, or not.
/// </summary>
[ModApi(Since = "0.4")]
public enum WorkSearch
{
    /// <summary>The nearest free deposit of the product's mining good (<c>Building::UpdateDepositSearch</c> S 0055bfb0).</summary>
    Deposit,

    /// <summary>The nearest huntable animal (<c>Building::UpdateHuntTargetSearch</c> S 0055c050).</summary>
    Prey,

    /// <summary>A mine's nearest cell of its product's mining good (<c>Building::UpdateResourceSearch</c> S 0055ded0).</summary>
    MineCell,

    /// <summary>The forester's empty places for its planting type (<c>NMovie::LookForEmptyPlace::Start</c> S 00779330).</summary>
    PlantPlace,

    /// <summary>The fisher's shore cells next to fish (<c>NMovie::LookForFishing::Start</c> S 0077f670).</summary>
    FishingSpot,
}

/// <summary>
/// What <see cref="IWorkAreaRule.Area"/> is asked: a workplace's search for its work, with the centre and radius the original
/// searches with.
/// </summary>
/// <param name="Building">the workplace</param>
/// <param name="Search">which search</param>
/// <param name="Center">the cell the original searches around: the anchor, for the fisher the cell north-east of it (anchor +
/// direction 1)</param>
/// <param name="Radius">the original's radius: the type's working radius (<c>bp_setWorkingRadius</c>)</param>
[ModApi(Since = "0.4")]
public readonly record struct WorkAreaQuery(Building Building, WorkSearch Search, MapPos Center, int Radius);

/// <summary>
/// A search's area (<see cref="IWorkAreaRule"/>): around <paramref name="Center"/> within <paramref name="Radius"/> cells.
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct WorkArea(MapPos Center, int Radius);

/// <summary>
/// <c>work.area</c> (mod-surface.md E6): where a workplace searches for its work, so a mod can make woodcutters, foresters,
/// farmers, hunters, fishers and mines work around a chosen cell or in a wider or narrower circle. The base game's (core.game,
/// <see cref="CoreGameWorkArea"/>) answers the query's own centre and radius, the original's. Asked only while a mod layers
/// the rule, before the search, so a search keeps its one random draw (the forester's and the fisher's pick among the cells
/// found, S 00779330, S 0077f670); a negative radius is refused.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("work.area")]
public interface IWorkAreaRule
{
    /// <summary>
    /// The area the search goes over.
    /// </summary>
    WorkArea Area(in WorkAreaQuery query);
}

/// <summary>
/// core.game's <c>work.area</c> (<see cref="IWorkAreaRule"/>): the query's own centre and radius.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameWorkArea : IWorkAreaRule
{
    /// <inheritdoc/>
    public virtual WorkArea Area(in WorkAreaQuery q) => new(q.Center, q.Radius);
}

/// <summary>
/// What <see cref="IRestTimeRule.Ticks"/> is asked: a worker starts its rest at its workplace (<c>NMovie::Rest::Start</c>
/// S 0077b6d0).
/// </summary>
/// <param name="Building">the workplace</param>
/// <param name="RestTime">the type's rest time (<c>bp_setRestTime</c>)</param>
/// <param name="Factor">the owner's worker-pause factor of the sacrifices (<c>effective[13]</c>; 1 without the sacrifices)</param>
[ModApi(Since = "0.4")]
public readonly record struct RestTimeQuery(Building Building, int RestTime, float Factor);

/// <summary>
/// <c>work.restTime</c> (mod-surface.md E6): how many ticks a worker rests between two works, so a mod can make hungry or tired
/// workers rest longer. The base game's (core.game, <see cref="CoreGameRestTime"/>) is the original's
/// <c>trunc(restTime × factor)</c> in float32 (S 0077b6d0). Asked only while a mod layers the rule; a negative answer is
/// refused.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("work.restTime")]
public interface IRestTimeRule
{
    /// <summary>
    /// The rest's ticks.
    /// </summary>
    int Ticks(in RestTimeQuery query);
}

/// <summary>
/// core.game's <c>work.restTime</c> (<see cref="IRestTimeRule"/>): S 0077b6d0.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameRestTime : IRestTimeRule
{
    /// <inheritdoc/>
    public virtual int Ticks(in RestTimeQuery q) => Original(q.RestTime, q.Factor);

    /// <summary>
    /// <c>Rest::Start</c> S 0077b6d0: <c>trunc(restTime × factor)</c>, the product in float32.
    /// </summary>
    public static int Original(int restTime, float factor) => (int)(restTime * factor);
}

/// <summary>
/// The work's areas and rests as the world asks them (<see cref="VillageSystem.WorkAreas"/>): <c>work.area</c> and
/// <c>work.restTime</c> resolved once per world, asked only while a mod layers them, their answers checked.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class WorkAreas
{
    readonly RuleSlot<IWorkAreaRule> area;
    readonly RuleSlot<IRestTimeRule> rest;

    /// <summary>
    /// The two rules of <paramref name="rules"/>.
    /// </summary>
    public WorkAreas(RuleSet rules)
    {
        area = rules.Slot<IWorkAreaRule>();
        rest = rules.Slot<IRestTimeRule>();
    }

    /// <summary>
    /// The area of <paramref name="search"/> at <paramref name="b"/>: <paramref name="center"/> and <paramref name="radius"/>
    /// unless a mod layers <c>work.area</c>.
    /// </summary>
    public WorkArea Of(Building b, WorkSearch search, MapPos center, int radius)
    {
        if (area.IsBase) return new WorkArea(center, radius);
        var answer = area.Top.Area(new WorkAreaQuery(b, search, center, radius));
        if (answer.Radius < 0)
            throw new InvalidOperationException($"work.area answered the radius {answer.Radius} for the {search} search of {b.Type?.Key} {b.Id}: it must be 0 or more");
        return answer;
    }

    /// <summary>
    /// The rest's ticks at <paramref name="b"/> (<c>Rest::Start</c> S 0077b6d0).
    /// </summary>
    public int RestTicks(Building b, int restTime, float factor)
    {
        if (rest.IsBase) return CoreGameRestTime.Original(restTime, factor);
        int ticks = rest.Top.Ticks(new RestTimeQuery(b, restTime, factor));
        if (ticks < 0)
            throw new InvalidOperationException($"work.restTime answered {ticks} ticks for {b.Type?.Key} {b.Id}: it must be 0 or more");
        return ticks;
    }
}
