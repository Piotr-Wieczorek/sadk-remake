using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The names of the step library's target queries (<see cref="ITargetQueryKind"/>, mod-surface.md E10): what a step list's
/// <c>&lt;Find/&gt;</c> names as its one parameter, its value the query's argument.
/// </summary>
[ModApi(Since = "0.4")]
public static class TargetQueryNames
{
    /// <summary>
    /// The piece registry of the target queries.
    /// </summary>
    public const string Registry = "work.targetQuery";

    /// <summary>
    /// The nearest shore cell within the argument's cells (<see cref="CoreGameShoreQuery"/>): <c>&lt;Find shore="6"/&gt;</c>.
    /// </summary>
    public const string Shore = "work.query.shore";

    /// <summary>
    /// The query a step list's <c>&lt;Find/&gt;</c> names by its parameter: a word of the library (<c>shore</c>) is its
    /// query under <c>work.query.</c>, a name with a dot (a mod's, <c>salzfeld.well</c>) is the registered name as written.
    /// </summary>
    public static string NameOf(string parameter) => parameter.Contains('.') ? parameter : "work.query." + parameter;
}

/// <summary>
/// A target query of the step library (mod-surface.md E10), registered by name (<see cref="TargetQueryNames.Registry"/>,
/// <c>[SlotImplementation("mymod.well")]</c>): where a <see cref="Job.Find"/> goes, by an argument the step gives
/// (<c>&lt;Find mymod.well="radius"/&gt;</c>: the building's working radius). A step list names it by its parameter
/// (<see cref="TargetQueryNames.NameOf"/>); a coded behaviour asks it by name with <see cref="TargetQueries.Named"/>. A query
/// reads the world and may draw the simulation's random generator (<c>World.Random</c>), nothing else; one object serves
/// every match. A class under a name core.game or another mod registers replaces it, or wraps it with a constructor taking
/// the contract.
/// </summary>
[ModApi(Since = "0.4")]
[Slot(TargetQueryNames.Registry, Pieces = true)]
public interface ITargetQueryKind
{
    /// <summary>
    /// The target cell for the worker at its building with the step's <paramref name="argument"/>, <see cref="MapPos.None"/>
    /// for none.
    /// </summary>
    MapPos Find(in WorkContext job, int argument);
}

/// <summary>
/// <c>work.query.shore</c>: the nearest shore cell (<see cref="GridBits.Shore"/>) within <c>argument</c> cells over walkable
/// ground from the building's entrance flag cell (anchor + direction 1), the fisher's search without its fish test
/// (<see cref="GroundResources.NearestShoreCell"/>, <c>NMovie::LookForFishing::Start</c> S 0077f670): the cell
/// <c>placement.nearWater</c> tests for.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(TargetQueryNames.Shore)]
public class CoreGameShoreQuery : ITargetQueryKind
{
    /// <inheritdoc/>
    public virtual MapPos Find(in WorkContext job, int argument) =>
        job.Village.World.System<MapSystem>().NearestShoreCell(HexGrid.Step(job.Building.Cell, 1), argument);
}
