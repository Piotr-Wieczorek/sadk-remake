using Core.Game;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Military;
using Core.Game.Rendering;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The views the match's presentation reads instead of the systems (docs/remake/sim-boundary.md §4, §6.1): each reports what
/// its system holds, and reading them changes no state (the checksum stays).
/// </summary>
public sealed class MatchViewTests
{
    const string MapName = "MP_2P_steinfjord";

    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    static List<EntityId> Buildings(World world)
    {
        var map = world.Map!;
        var ids = new List<EntityId>();
        world.Query(EntityKind.Building, new GridRect(0, 0, map.Width - 1, map.Height - 1), ids);
        return ids;
    }

    [Fact]
    public void TheSeatIsTheFirstLocalHumanElseSlotZeroWatched()
    {
        var human = new MatchSetup { Slots = new[] { new MatchSlot(SlotKind.Computer), new MatchSlot(SlotKind.LocalHuman), new MatchSlot(SlotKind.LocalHuman) } };
        Assert.Equal(new MatchSeat(1, true), MatchSeat.Of(human));
        var computers = new MatchSetup { Slots = new[] { new MatchSlot(SlotKind.Computer), new MatchSlot(SlotKind.Computer) } };
        Assert.Equal(new MatchSeat(0, false), MatchSeat.Of(computers));
        Assert.Equal(new MatchSeat(0, false), MatchSeat.Of(new MatchSetup()));
    }

    [Fact]
    public void TheMapInfoAndThePlacementQueryAreTheMapSystems()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(MapName));
        var ms = world.System<MapSystem>();
        var info = world.View<IMapInfoView>()!;
        Assert.Equal(ms.Info.Name, info.Name);
        Assert.Equal(ms.Info.StartPositions, info.StartPositions);
        var placement = world.View<IBuildingPlacementQueries>()!;
        var types = MatchKit.Registry.EntriesById(BaseKinds.Building).Select(e => e.Definition).OfType<BuildingDef>().Take(6).ToArray();
        int placeable = 0;
        foreach (var type in types)
            foreach (var c in HexGrid.Spiral(info.StartPositions[0], 12))
            {
                bool can = placement.CanPlaceBuildingTypeAt(0, type, c);
                Assert.Equal(ms.Query.CanPlaceBuildingTypeAt(type, c, 0), can);
                if (can) placeable++;
            }
        Assert.True(placeable > 0);
    }

    [Fact]
    public void TheQuestsAreTheSlotsInUse()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(MapName));
        var script = world.System<MapScriptSystem>();
        var expected = script.Quests.All.Where(s => s.InUse).Select(s => s.ToEvent()).ToArray();
        Assert.Equal(expected, world.View<IMapScriptView>()!.Quests);
    }

    [Fact]
    public void TheBuffsAreTheRulesOverTheOwnersModifiers()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(MapName));
        var village = world.System<VillageSystem>();
        var sacrifices = world.View<ISacrificesView>()!;
        var view = world.View<IBuildingBuffsView>()!;
        // the zones as the building renderer heard them (GarrisonChanged), the rule's military test before the view
        var zones = new Dictionary<EntityId, int>();
        foreach (var e in world.TakeEvents())
            if (e is GarrisonChanged g) zones[g.Building] = g.Zone;
        uint before = world.ComputeStateHash();
        int applied = 0;
        foreach (var id in Buildings(world))
        {
            var b = village.ById(id)!;
            var def = b.Definition;
            bool military = VillageSystem.IsHeadquartersType(def) || def.Military.Catapult || def.Military.SoldierLimit != 0 && zones.GetValueOrDefault(id, -1) >= 0;
            var inputs = new BuffInputs(world.System<Core.Game.Sacrifices.SacrificeSystem>().ModifierKinds,
                t => sacrifices.Effective(b.Owner, t), t => sacrifices.Flag(b.Owner, t), military, b.Owner);
            var state = view.BuffsOf(id);
            for (int i = 0; i < village.BuffKinds.Count; i++)
            {
                Assert.Equal(village.BuffKinds[i].Runs(def, village.WorkOf(def), inputs), state[i]);
                if (state[i] is not null) applied++;
            }
        }
        Assert.True(applied > 0);
        Assert.Equal(default, view.BuffsOf(new EntityId(0x7fff_ffff)));
        Assert.Equal(before, world.ComputeStateHash());
    }

    // the settlers' work, paths and the soldiers' presence as the systems hold them, tick after tick of a free game whose
    // computer player builds
    [Fact]
    public void TheWorkViewIsTheSettlersState()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(MapName));
        var settlers = world.System<SettlerSystem>();
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var work = world.View<ISettlerWorkView>()!;
        int animated = 0, routes = 0, deposits = 0, soldiers = 0;
        for (int round = 0; round < 12; round++)
        {
            Run(world, 150);
            uint before = world.ComputeStateHash();
            foreach (var s in settlers.All)
            {
                var route = work.RouteOf(s.Id);
                Assert.NotNull(route);
                var path = s.Movement.Rough.Path;
                var cells = path.Mode == Core.Game.Settlers.Kernels.PathMode.Street ? path.Street.Cells : path.Free.Cells;
                Assert.Equal(cells.Select(MapGrid.Of), route!.Value.Cells);
                Assert.Equal(path.Mode == Core.Game.Settlers.Kernels.PathMode.Street ? path.Street.Index : path.Free.Index, route.Value.Index);
                if (cells.Count > 0) routes++;
                if (s is Worker w)
                {
                    float? speed = w.IsAwayFromWorkplace ? null : village.WorkerJobs.WorkAnimSpeedFactor(w);
                    Assert.Equal(speed, work.WorkAnimSpeed(s.Id));
                    if (speed is not null) animated++;
                    var b = village.ById(w.WorkplaceBuilding);
                    var deposit = b is { Definition.Production.WorkingMode: BuildingWorkingMode.Mining, Deposit.IsValid: true } ? b.Deposit : EntityId.None;
                    Assert.Equal(deposit, work.WorkDeposit(s.Id));
                    if (deposit.IsValid) deposits++;
                }
                else
                {
                    Assert.Null(work.WorkAnimSpeed(s.Id));
                    Assert.Equal(EntityId.None, work.WorkDeposit(s.Id));
                    Assert.Null(work.WorkTarget(s.Id));
                }
                if (s is not Constructor) Assert.Null(work.SiteTarget(s.Id));
                if (military.SoldierById(s.Id) is { } soldier && world.TryGet<ISoldierView>(s.Id, out var sv))
                {
                    Assert.Equal(military.IsPresentInBuilding(soldier, true), sv.PresentInBuilding);
                    soldiers++;
                }
            }
            Assert.Equal(before, world.ComputeStateHash());
        }
        Assert.Null(work.RouteOf(new EntityId(0x7fff_ffff)));
        Assert.True(animated > 0 && routes > 0 && soldiers > 0, $"animated {animated}, routes {routes}, deposits {deposits}, soldiers {soldiers}");
    }
}
