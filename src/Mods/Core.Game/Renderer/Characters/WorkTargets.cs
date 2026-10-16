using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// What a working worker's figure faces, read from the logic worker as the original's render logic reads it every logic tick
/// while the action timer kind is 4 or 5 (<c>CharacterWorker::Update</c> S 006c8ab0; animation-models.md §3.10), by the
/// workplace's working mode (<c>BuildingProperty +0x80</c>):
/// <list type="bullet">
/// <item><description>1 (mining): the work object, the map object of the workplace's linked deposit
/// (<c>FindWorkObject</c> S 006c8650: deposit reference <c>+0x50</c>), faced by <c>UpdateFellingObject</c> S 006c87d0 (a tree)
/// or <c>FaceWorkObject</c> S 006c86d0, at its position (instance <c>+0x30</c>; here the deposit's fine position, where the
/// map objects draw it [inferred]);</description></item>
/// <item><description>0 and 2: the cell of the linked deposit (<c>+0x20</c>); 3: the field connection's cell (<c>building
/// +0x94</c>, unless -1); 7: the hunted animal's current cell (<c>+0x30</c>), each at the cell's centre
/// (<c>TerrainGrid::CellToWorldPos</c>; <c>UpdateWorkplaceWork</c> S 006c88c0);</description></item>
/// <item><description>any other mode, or without the reference: nothing.</description></item>
/// </list>
/// </summary>
public static class WorkTargets
{
    /// <summary>
    /// The fine position the worker faces, null for none.
    /// </summary>
    public static FinePos? Of(World world, Worker worker)
    {
        if (!world.TryGetSystem<VillageSystem>(out var village) || village.ById(worker.WorkplaceBuilding) is not { } b) return null;
        var resources = world.TryGetSystem<ResourceSystem>(out var r) ? r : null;
        switch (b.Definition.Production.WorkingMode)
        {
            case Sadk.Engine.Content.BuildingWorkingMode.Mining:
                return b.Deposit.IsValid && resources?.DepositById(b.Deposit) is { } work ? work.FinePos : null;
            case Sadk.Engine.Content.BuildingWorkingMode.Foresting:
            case Sadk.Engine.Content.BuildingWorkingMode.Farming:
                return b.Deposit.IsValid && resources?.DepositById(b.Deposit) is { } d ? HexGrid.SampleVertex(d.Cell) : null;
            case Sadk.Engine.Content.BuildingWorkingMode.Fishing:
                return b.FieldConnection.IsNone ? null : HexGrid.SampleVertex(b.FieldConnection);
            case Sadk.Engine.Content.BuildingWorkingMode.Hunting:
                return b.Animal.IsValid && resources?.AnimalById(b.Animal) is { } a ? HexGrid.SampleVertex(a.Cell) : null;
            default:
                return null;
        }
    }
}
