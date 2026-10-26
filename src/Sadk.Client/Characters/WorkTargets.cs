using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// What a working worker's figure faces, read from the logic worker as the original's render logic reads it every logic tick
/// while the action timer kind is 4 or 5 (<c>CharacterWorker::Update</c> S 006c8ab0; animation-models.md §3.10), by the
/// workplace's working mode (<c>BuildingProperty +0x80</c>):
/// <list type="bullet">
/// <item><description>1 (mining): the work object, the map object of the workplace's linked deposit
/// (<c>FindWorkObject</c> S 006c8650: deposit reference <c>+0x50</c>, <c>MapObjLayer::GetInstanceByUniqueAndType</c>
/// S 0068e150), faced by <c>UpdateFellingObject</c> S 006c87d0 (a tree) or <c>FaceWorkObject</c> S 006c86d0, at the
/// translation of its world matrix (the instance's virtual <c>+0x20</c>, S 0048ac80: <c>+0x1c</c>, translation <c>+0x30</c>),
/// which <c>MapObjLayer::AddInstance</c> S 0068dd40 set to the vertex plus the landscape element's offset
/// (<c>SpawnLandscapeObject</c> S 00690240) [known]: the match faces the drawn object's translation
/// (<see cref="IWorkObjects"/>, the object layer's placement with the offset); <see cref="Of"/> answers the deposit's fine
/// position, which the feed faces only without the objects layer [deviation: no element offset there; the shipped trees
/// and stones have none];</description></item>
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

    /// <summary>
    /// The deposit whose map object a worker of a mining workplace works at (<c>CharacterWorker::FindWorkObject</c> S 006c8650:
    /// the job's target reference <c>+0x50</c>, here the workplace's linked deposit), null for none or another working mode.
    /// </summary>
    public static long? DepositOf(World world, Worker worker) =>
        world.TryGetSystem<VillageSystem>(out var village) && village.ById(worker.WorkplaceBuilding) is { } b
        && b.Definition.Production.WorkingMode == Sadk.Engine.Content.BuildingWorkingMode.Mining && b.Deposit.IsValid
            ? b.Deposit.Value : null;

    /// <summary>
    /// What a builder faces while its action timer kind is 4 (<c>CharacterConstructor::Update</c> S 006c8480; animation-models.md
    /// §3.10), null for nothing: with a valid site (<c>Constructor +0x188</c>, id <c>+0x19c</c>), the ship it builds when its
    /// ship reference is valid (<c>+0x120</c>, id <c>+0x134</c>: the ship movement's cell, <c>NNavy::Movement +0x04</c>), else
    /// the site's entrance cell (<c>Building +0xf8</c>), at the cell's centre (<c>TerrainGrid::CellToWorldPos</c>).
    /// </summary>
    public static FinePos? SiteOf(World world, Constructor builder)
    {
        if (!builder.Site.IsValid) return null;
        if (builder.ConstructionShip.IsValid)
            return world.TryGetSystem<NavySystem>(out var navy) && navy.ShipById(builder.ConstructionShip) is { } ship
                ? HexGrid.SampleVertex(ship.Movement.Cell) : null;
        return world.TryGetSystem<VillageSystem>(out var village) && village.ById(builder.Site) is { Entrance.IsNone: false } site
            ? HexGrid.SampleVertex(site.Entrance) : null;
    }

    /// <summary>
    /// The rough path a settler walks (<see cref="WalkPath"/>): the street path's cells and index in street mode, else the free
    /// path's (<c>Path::Mode</c>, <c>SettlerMovement +0x44</c>), the cells as the logic keeps them.
    /// </summary>
    public static WalkPath WalkPathOf(Settler settler)
    {
        var path = settler.Movement.Rough.Path;
        return path.Mode == Core.Game.Settlers.Kernels.PathMode.Street
            ? new WalkPath(new CellView(path.Street.Cells), path.Street.Index)
            : new WalkPath(new CellView(path.Free.Cells), path.Free.Index);
    }

    // the logic's cells read as map positions, without a copy (read in the tick they are handed over)
    sealed class CellView(IReadOnlyList<Core.Game.Map.Kernels.GridCell> cells) : IReadOnlyList<MapPos>
    {
        public MapPos this[int index] => MapGrid.Of(cells[index]);
        public int Count => cells.Count;
        public IEnumerator<MapPos> GetEnumerator() => cells.Select(MapGrid.Of).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// The opponent a soldier fights (<c>Soldier +0x278</c>, the fight state's <c>+0x48</c>; <c>CharacterSoldier::Update</c>
    /// S 006c7f80 faces it while the reference is valid), at its movement's fine position (<c>+0x11c</c>,
    /// <c>FaceEntity</c> S 006c7b10); null for none.
    /// </summary>
    public static FinePos? OpponentOf(World world, long soldier) =>
        world.TryGet<ISoldierView>(new EntityId(soldier), out var s) && s.Opponent.IsValid
        && world.TryGet<IEntityView>(s.Opponent, out var opponent) ? opponent.FinePos : null;

    /// <summary>
    /// The ship a standing settler faces (<c>CharacterSettler::UpdateShipRideFacing</c> S 006c7140), null for none: with a
    /// valid ship reference in its movement (<c>SettlerMovement +0x178</c>) and not aboard it (aboard: no wait flag reference
    /// <c>+0x158</c> and the flag wait state <c>+0x1cc</c> 4), the cell of the ship's movement when it lies on the map.
    /// </summary>
    public static FinePos? ShipRideOf(World world, Settler settler)
    {
        var m = settler.Movement;
        if (m.Ship < 0 || (m.WaitFlag < 0 && m.FlagWaitState == 4)) return null;
        if (!world.TryGetSystem<NavySystem>(out var navy) || navy.ShipById(new EntityId(m.Ship)) is not { } ship) return null;
        var c = ship.Movement.Cell;
        return world.Map is { } map && c.X >= 0 && c.Y >= 0 && c.X < map.Width && c.Y < map.Height ? HexGrid.SampleVertex(c) : null;
    }
}
