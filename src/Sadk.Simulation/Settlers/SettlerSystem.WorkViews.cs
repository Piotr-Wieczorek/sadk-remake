using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

// What the settlers' render logics read of the logic settlers every logic tick (ISettlerWorkView, animation-models.md §3.10):
// the workplace's references by its working mode, the builder's site or ship, the ship a waiting settler faces, the rough path,
// the work animation's speed. Reads only: no state written, no random draw.
public sealed partial class SettlerSystem : ISettlerWorkView
{
    VillageSystem? workVillage;
    ResourceSystem? workResources;
    NavySystem? workNavy;
    bool workSystemsFound;

    void FindWorkSystems()
    {
        if (workSystemsFound) return;
        workSystemsFound = true;
        workVillage = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        workResources = World.TryGetSystem<ResourceSystem>(out var r) ? r : null;
        workNavy = World.TryGetSystem<NavySystem>(out var n) ? n : null;
    }

    // the working mode's reference (UpdateWorkplaceWork S 006c88c0; the mining work object FindWorkObject S 006c8650 at the
    // deposit's fine position, the others at their cell's centre, TerrainGrid::CellToWorldPos)
    FinePos? ISettlerWorkView.WorkTarget(EntityId worker)
    {
        FindWorkSystems();
        if (ById(worker) is not Worker w || workVillage?.ById(w.WorkplaceBuilding) is not { } b) return null;
        switch (b.Definition.Production.WorkingMode)
        {
            case BuildingWorkingMode.Mining:
                return b.Deposit.IsValid && workResources?.DepositById(b.Deposit) is { } work ? work.FinePos : null;
            case BuildingWorkingMode.Foresting:
            case BuildingWorkingMode.Farming:
                return b.Deposit.IsValid && workResources?.DepositById(b.Deposit) is { } d ? HexGrid.SampleVertex(d.Cell) : null;
            case BuildingWorkingMode.Fishing:
                return b.FieldConnection.IsNone ? null : HexGrid.SampleVertex(b.FieldConnection);
            case BuildingWorkingMode.Hunting:
                return b.Animal.IsValid && workResources?.AnimalById(b.Animal) is { } a ? HexGrid.SampleVertex(a.Cell) : null;
            default:
                return null;
        }
    }

    EntityId ISettlerWorkView.WorkDeposit(EntityId worker)
    {
        FindWorkSystems();
        return ById(worker) is Worker w && workVillage?.ById(w.WorkplaceBuilding) is { } b
               && b.Definition.Production.WorkingMode == BuildingWorkingMode.Mining && b.Deposit.IsValid
            ? b.Deposit : EntityId.None;
    }

    FinePos? ISettlerWorkView.SiteTarget(EntityId builder)
    {
        FindWorkSystems();
        if (ById(builder) is not Constructor c || !c.Site.IsValid) return null;
        if (c.ConstructionShip.IsValid)
            return workNavy?.ShipById(c.ConstructionShip) is { } ship ? HexGrid.SampleVertex(ship.Movement.Cell) : null;
        return workVillage?.ById(c.Site) is { Entrance.IsNone: false } site ? HexGrid.SampleVertex(site.Entrance) : null;
    }

    FinePos? ISettlerWorkView.ShipRideTarget(EntityId settler)
    {
        FindWorkSystems();
        if (ById(settler) is not { } s) return null;
        var m = s.Movement;
        if (m.Ship < 0 || (m.WaitFlag < 0 && m.FlagWaitState == 4)) return null;
        if (workNavy?.ShipById(new EntityId(m.Ship)) is not { } ship) return null;
        var c = ship.Movement.Cell;
        return World.Map is { } map && c.X >= 0 && c.Y >= 0 && c.X < map.Width && c.Y < map.Height ? HexGrid.SampleVertex(c) : null;
    }

    SettlerRoute? ISettlerWorkView.RouteOf(EntityId settler)
    {
        if (ById(settler) is not { } s) return null;
        var path = s.Movement.Rough.Path;
        return path.Mode == PathMode.Street
            ? new SettlerRoute(new RouteCells(path.Street.Cells), path.Street.Index)
            : new SettlerRoute(new RouteCells(path.Free.Cells), path.Free.Index);
    }

    float? ISettlerWorkView.WorkAnimSpeed(EntityId worker)
    {
        FindWorkSystems();
        return ById(worker) is Worker { IsAwayFromWorkplace: false } w && workVillage is { } village ? village.WorkAnimSpeedFactor(w) : null;
    }

    // the logic's cells read as map positions, without a copy (valid until the next advance)
    sealed class RouteCells(IReadOnlyList<GridCell> cells) : IReadOnlyList<MapPos>
    {
        public MapPos this[int index] => MapGrid.Of(cells[index]);
        public int Count => cells.Count;
        public IEnumerator<MapPos> GetEnumerator() => cells.Select(MapGrid.Of).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
