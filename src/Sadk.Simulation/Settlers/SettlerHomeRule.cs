using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The places a settler's home is searched (<see cref="ISettlerHomeRule"/>).
/// <c>[decision: closed — the original's searches]</c>: one value per call of <c>BuildingList_FindNearestReachable</c>
/// S 00557fe0 from the settler code.
/// </summary>
[ModApi(Since = "0.4")]
public enum HomeSearchSite
{
    /// <summary>
    /// <c>NMovie::MoveToHome::Start</c> S 007776f0, a settler without a home reference: the nearest home connected by the
    /// walking net from the settler's cell within <c>cfg HomeSearchRadius</c>, the home it walks to by street.
    /// </summary>
    TowardsHome,

    /// <summary>
    /// <c>MoveToHome::Start</c> S 007776f0, when the street walk did not start: a home connected from the cell in front
    /// (direction 1); found, the settler steps there.
    /// </summary>
    FromFront,

    /// <summary>
    /// <c>MoveToHome::Start</c> S 007776f0, the last try: the nearest home by distance within 1000 cells, whose flag's nearest
    /// linked flag within the search radius the settler walks to.
    /// </summary>
    Far,

    /// <summary>
    /// <c>Settler::Update</c> state 3 (going home) after <c>LeaveMap</c> ended: the nearest home by distance without a limit;
    /// within two cells the settler enters it, else it dies.
    /// </summary>
    Arrived,

    /// <summary>
    /// <c>UpdateSettlerVector</c> S 00654a10, a settler in state 2 (entered): the nearest home by distance without a limit takes
    /// the settler's value (<see cref="ISettlerHomes.OnSettlerEntered"/>).
    /// </summary>
    Entered,
}

/// <summary>
/// What <see cref="ISettlerHomeRule.Find"/> is asked: a settler's home searched at one of the original's places, with the
/// original's arguments of <c>BuildingList_FindNearestReachable</c> S 00557fe0.
/// </summary>
/// <param name="Settler">the settler</param>
/// <param name="Site">where the search is made</param>
/// <param name="From">the cell searched from</param>
/// <param name="List">the home list of the settler's type (<see cref="Settler.HomeListOf"/>)</param>
/// <param name="MaxDistance">the distance limit, −2 none (mode <see cref="HomeSearch.ByDistance"/> only)</param>
/// <param name="Mode">the search's mode</param>
/// <param name="Homes">the village's homes, whose <see cref="ISettlerHomes.FindNearest"/> is the original's search</param>
[ModApi(Since = "0.4")]
public readonly record struct SettlerHomeQuery(Settler Settler, HomeSearchSite Site, MapPos From, HomeList List, int MaxDistance,
    HomeSearch Mode, ISettlerHomes Homes)
{
    /// <summary>
    /// The original's answer: <see cref="ISettlerHomes.FindNearest"/> with the query's arguments.
    /// </summary>
    public HomeBuilding Original() => Homes.FindNearest(Settler.Player, From, List, MaxDistance, Mode);
}

/// <summary>
/// <c>settlers.home</c>: which building a settler goes home to, so a mod can send soldiers to the nearest castle, settlers to
/// the depot of their workplace's district, or keep a player's settlers out of one warehouse. The base game's (core.game,
/// <see cref="CoreGameSettlerHome"/>) is the original's search, <see cref="SettlerHomeQuery.Original"/>.
/// <para>
/// Asked at the five searches of the settler code (<see cref="HomeSearchSite"/>), only while a mod layers the rule. An answer
/// is <see cref="HomeBuilding.None"/> (no home: the settler strays, <c>settlers.noHome</c>) or a building
/// <see cref="ISettlerHomes.Resolve"/> finds, which is then taken as <c>Resolve</c> gives it; any other is refused. The
/// building need not be in the settler's home list: entering it gives it the settler's value as a home would.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("settlers.home")]
public interface ISettlerHomeRule
{
    /// <summary>
    /// The settler's home for the search.
    /// </summary>
    HomeBuilding Find(in SettlerHomeQuery query);
}

/// <summary>
/// core.game's <c>settlers.home</c> (<see cref="ISettlerHomeRule"/>): the original's search, S 00557fe0.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSettlerHome : ISettlerHomeRule
{
    /// <inheritdoc/>
    public virtual HomeBuilding Find(in SettlerHomeQuery q) => q.Original();
}
