using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// What the settlers' render logics read of the logic settlers every logic tick (ISettlerWorkView, animation-models.md
/// §3.10): the workplace's references by its working mode, the builder's site or ship, the ship a waiting settler faces, the
/// rough path, the work animation's speed. Reads only: no state written, no random draw.
/// </para>
/// </remarks>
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

    // the working mode's reference (UpdateWorkplaceWork S 006c88c0), the workplace's work behaviour's (IWorkBehaviour.WorkTarget:
    // the mining work object FindWorkObject S 006c8650 at the deposit's fine position, the others at their cell's centre,
    // TerrainGrid::CellToWorldPos)
    FinePos? ISettlerWorkView.WorkTarget(EntityId worker) => ById(worker) is Worker w ? WorkTargetOf(w) : null;

    FinePos? WorkTargetOf(Worker w)
    {
        FindWorkSystems();
        if (workVillage?.ById(w.WorkplaceBuilding) is not { } b) return null;
        return workVillage.WorkOf(b).WorkTarget(new Work.WorkContext(workVillage, w, b));
    }

    EntityId ISettlerWorkView.WorkDeposit(EntityId worker) => ById(worker) is Worker w ? WorkDepositOf(w) : EntityId.None;

    EntityId WorkDepositOf(Worker w)
    {
        FindWorkSystems();
        return workVillage?.ById(w.WorkplaceBuilding) is { } b && workVillage.WorkOf(b).WorksAtDeposit && b.Deposit.IsValid
            ? b.Deposit : EntityId.None;
    }

    FinePos? ISettlerWorkView.SiteTarget(EntityId builder) => ById(builder) is Constructor c ? SiteTargetOf(c) : null;

    FinePos? SiteTargetOf(Constructor c)
    {
        FindWorkSystems();
        if (!c.Site.IsValid) return null;
        if (c.ConstructionShip.IsValid)
            return workNavy?.ShipById(c.ConstructionShip) is { } ship ? HexGrid.SampleVertex(ship.Movement.Cell) : null;
        return workVillage?.ById(c.Site) is { Entrance.IsNone: false } site ? HexGrid.SampleVertex(site.Entrance) : null;
    }

    FinePos? ISettlerWorkView.ShipRideTarget(EntityId settler) => ById(settler) is { } s ? ShipRideTargetOf(s) : null;

    FinePos? ShipRideTargetOf(Settler s)
    {
        var m = s.Movement;
        if (m.Ship < 0 || (m.WaitFlag < 0 && m.FlagWaitState == 4)) return null;
        FindWorkSystems();
        if (workNavy?.ShipById(new EntityId(m.Ship)) is not { } ship) return null;
        var c = ship.Movement.Cell;
        return World.Map is { } map && c.X >= 0 && c.Y >= 0 && c.X < map.Width && c.Y < map.Height ? HexGrid.SampleVertex(c) : null;
    }

    SettlerRoute? ISettlerWorkView.RouteOf(EntityId settler)
    {
        if (ById(settler) is not { } s) return null;
        var path = s.Movement.Rough.Path;
        return path.Mode == PathMode.Street
            ? new SettlerRoute(RouteView(path.Street.Cells), path.Street.Index)
            : new SettlerRoute(RouteView(path.Free.Cells), path.Free.Index);
    }

    // the live view of a path's cell list, made at its first question and kept while the list lives (a settler's paths keep
    // their lists for its life), so the presentation's question every tick allocates nothing; a view cache, not state: never
    // saved, hashed or iterated, one entry per list asked for, as many as there are
    RouteCells RouteView(IReadOnlyList<GridCell> cells) => routeViews.GetValue(cells, static c => new RouteCells(c));

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<GridCell>, RouteCells> routeViews = new();

    float? ISettlerWorkView.WorkAnimSpeed(EntityId worker) => ById(worker) is Worker w ? WorkAnimSpeedOf(w) : null;

    float? WorkAnimSpeedOf(Worker w)
    {
        FindWorkSystems();
        return !w.IsAwayFromWorkplace && workVillage is { } village ? village.WorkerJobs.WorkAnimSpeedFactor(w) : null;
    }

    // Carrier::GetStreetCached S 0065a6c0: the street path's reference while its id is valid, in any path mode
    EntityId ISettlerWorkView.CarrierStreet(EntityId carrier) => ById(carrier) is Carrier c ? CarrierStreetOf(c) : EntityId.None;

    static EntityId CarrierStreetOf(Carrier c) =>
        c.Movement.Rough.Path.Street.CurrentStreet >= 0 ? new EntityId(c.Movement.Rough.Path.Street.CurrentStreet) : EntityId.None;

    // CharacterMovement::UpdateLogic S 006c4f40: gameConfig.settlerSpeed < GetScaledValueForUnitKind S 00663310, in float32
    bool ISettlerWorkView.SpeedRaised(EntityId settler) => ById(settler) is { } s && SpeedRaisedOf(s);

    bool SpeedRaisedOf(Settler s)
    {
        float speed = Config.SettlerSpeed;
        float scaled = speed * (SacrificeSys?.SettlerSpeedFactor(s.Player, s.SettlerType) ?? 1f);
        return speed < scaled;
    }

    /// <summary>
    /// What the settler's figure's render logic reads of it (<see cref="SettlerRenderInputs"/>), each field as its view answers
    /// it: the look-at cell and the ship ride of every settler, a soldier's opponent and presence in its building, a builder's
    /// site, a worker's work target, deposit, behaviour trait and animation speed, a carrier's street, the speed effect. Reads
    /// only: no state written, no random draw, no id taken. <see cref="CollectMotion"/> announces what changed of it after every
    /// tick (<see cref="SettlerRenderInputsChanged"/>).
    /// </summary>
    public SettlerRenderInputs RenderInputsOf(Settler s)
    {
        var inputs = SettlerRenderInputs.None with
        {
            LookAt = s.LookAt,
            ShipRide = ShipRideTargetOf(s),
            SpeedRaised = SpeedRaisedOf(s),
        };
        switch (s)
        {
            case Worker w:
                FindWorkSystems();
                var workplace = workVillage?.ById(w.WorkplaceBuilding);
                return inputs with
                {
                    Work = WorkTargetOf(w),
                    WorkDeposit = WorkDepositOf(w),
                    WorksAtDeposit = workplace is not null && workVillage!.WorkOf(workplace).WorksAtDeposit,
                    WorkAnimSpeed = WorkAnimSpeedOf(w),
                };
            case Constructor c:
                return inputs with { Site = SiteTargetOf(c) };
            case Carrier c:
                return inputs with { CarrierStreet = CarrierStreetOf(c) };
            case ISoldierView soldier:
                // the opponent at its fine position while the reference is valid (CharacterSoldier::Update S 006c7f80)
                var opponent = soldier.Opponent.IsValid && World.TryGet<IEntityView>(soldier.Opponent, out var o) ? o.FinePos : (FinePos?)null;
                return inputs with { Opponent = opponent, PresentInBuilding = soldier.PresentInBuilding };
            default:
                return inputs;
        }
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
