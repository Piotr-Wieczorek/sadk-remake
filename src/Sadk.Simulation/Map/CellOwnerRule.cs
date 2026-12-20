using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <summary>
/// What <see cref="ICellOwnerRule.Owner"/> is asked: a cell whose owner is recomputed and the territory sources around it,
/// in the original's list order (<see cref="MapSystem.AddTerritorySource"/>: the new source first, then the village's).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct CellOwnerQuery(MapPos Cell, IReadOnlyList<TerritorySource> Sources);

/// <summary>
/// <c>map.cellOwner</c> (mod-surface.md E8): which player owns a cell after a territory source came or went
/// (<c>Territory_ComputeCellOwner</c> S 00679510), so a mod can weigh the sources otherwise (a fixed reach, influence by
/// rank, a contested cell left without owner). The base game's (core.game, <see cref="CoreGameCellOwner"/>) is the
/// original's formula, <see cref="MapSystem.ComputeCellOwner"/>.
/// <para>
/// The recomputation of an area (<see cref="MapSystem.AddTerritorySource"/>, <see cref="MapSystem.RemoveTerritorySource"/>)
/// and of the whole map (<see cref="MapSystem.RecalcTerritoryAll"/>) resolve the rule once and ask it for every cell they
/// recompute; while the rule is the base game's alone they compute the formula without asking. An answer is −1 (no owner)
/// or a player slot (0..7); any other is refused. Which buildings are sources and with what range is the village's
/// (<c>Building.TerritoryRange</c>).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("map.cellOwner")]
public interface ICellOwnerRule
{
    /// <summary>
    /// The cell's owner: −1 or a player slot.
    /// </summary>
    int Owner(in CellOwnerQuery query);
}

/// <summary>
/// core.game's <c>map.cellOwner</c> (<see cref="ICellOwnerRule"/>): the original's formula (S 00679510,
/// <see cref="MapSystem.ComputeCellOwner"/>).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameCellOwner : ICellOwnerRule
{
    /// <summary>
    /// <see cref="MapSystem.ComputeCellOwner"/>.
    /// </summary>
    public virtual int Owner(in CellOwnerQuery q) => MapSystem.ComputeCellOwner(q.Cell, q.Sources);
}
