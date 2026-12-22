using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Net;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The military building in the match (sadk-resurrected docs/sim/rendering.md §3.9 "Military flags", ingame-ui.md §3.6, §3.7,
/// game-commands.md §5.1): the flag the building feed gives a guard house from the world's views while it is built, finished
/// and unoccupied (the bare pole) and occupied (the flag of its soldiers); the military box's soldier slots and border icon; the
/// soldier-kind action's availability and its command reaching the simulation; the barracks box's company and costs and its
/// toggles. The world cases need the converted installation (MP_2P_steinfjord: the local castle at (46, 56)).
/// </summary>
public sealed class MilitaryBoxTests(ITestOutputHelper output)
{
    static readonly MapPos GuardHouse = new(52, 56);

    sealed class Run
    {
        public required World World { get; init; }
        public required MenuSelection Selection { get; init; }
        public List<IGameCommand> Sent { get; } = new();
        public SimulationBuildings Feed { get; } = new(_ => Colors.White);

        public void Tick(int n)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                // the buildings' render inputs (the flags) come with the tick's events, as the tick driver collects them
                World.AnnounceRenderInputs();
                foreach (var e in World.TakeEvents()) Feed.Apply(e);
            }
        }
    }

    static Run? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        Run? run = null;
        var selection = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c =>
            {
                run!.Sent.Add(c);
                return world.Execute(c, 0).Accepted;
            });
        run = new Run { World = world, Selection = selection };
        foreach (var e in world.TakeEvents()) run.Feed.Apply(e);
        return run;
    }

    [Fact]
    public void FlagRulesFollowTheTypes()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var guard = (BuildingDef)registry.Get(BaseKinds.Building, "guardHouse").Definition;
        var castle = (BuildingDef)registry.Get(BaseKinds.Building, "castle").Definition;
        var wood = (BuildingDef)registry.Get(BaseKinds.Building, "woodCutter").Definition;
        // HasMilitaryFlag S 0055fd00: a territory range and a soldier limit, or the headquarters' three flags
        Assert.True(BuildingRules.HasMilitaryFlag(guard));
        Assert.True(BuildingRules.IsMilitaryBuilding(guard));
        Assert.True(BuildingRules.HasMilitaryFlag(castle));
        Assert.False(BuildingRules.HasMilitaryFlag(wood));
        // the mesh (S 006d2a13): 0 the inactive pole, 1 + n swords, 12 + n bows, n capped at 10
        var looks = TestPaths.BaseBuildingLooks;
        Assert.Equal(0, BuildingRules.FlagMesh(new MilitaryFlagState(false, 3, 0, true, 0), looks));
        Assert.Equal(1, BuildingRules.FlagMesh(new MilitaryFlagState(true, 0, 0, true, 0), looks));
        Assert.Equal(3, BuildingRules.FlagMesh(new MilitaryFlagState(true, 2, 0, true, 0), looks));
        Assert.Equal(12 + 10, BuildingRules.FlagMesh(new MilitaryFlagState(true, 14, 1, true, 1), looks));
        // a kind the base document gives no flag shows the default kind's (0, the swords'), not the bowmen's
        Assert.Equal(1 + 4, BuildingRules.FlagMesh(new MilitaryFlagState(true, 4, 2, true, 1), looks));
        // the texture (S 006d2ec0): the zone of a military building, 0 for the headquarters
        Assert.Equal(2, BuildingRules.FlagTexture(new MilitaryFlagState(true, 1, 0, true, 2)));
        Assert.Equal(0, BuildingRules.FlagTexture(new MilitaryFlagState(true, 1, 0, true, -1)));
        Assert.Equal(0, BuildingRules.FlagTexture(new MilitaryFlagState(true, 1, 0, false, 2)));
    }

    [Fact]
    public void AGuardHouseGetsThePoleThenTheFlagAndItsBoxShowsTheGarrison()
    {
        if (Open() is not { } r) return;
        var world = r.World;
        var village = world.System<VillageSystem>();
        var guardType = world.Registry!.Get(BaseKinds.Building, "guardHouse");
        Assert.True(world.Execute(new PlaceBuilding(guardType.OriginalId!.Value, GuardHouse.X, GuardHouse.Y), 0).Accepted);
        Assert.True(world.Execute(new StartStreet(52, 55, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(46, 55), 0).Accepted);
        foreach (var e in world.TakeEvents()) r.Feed.Apply(e);
        var site = village.BuildingAt(GuardHouse)!;
        long id = site.Id.Value;

        // the castle (the headquarters) carries its flag from the start: occupied, its stocked soldiers counted
        var castle = village.Buildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
        r.Tick(1);
        var castleFlag = r.Feed.StateOf(castle.Id.Value)!.Flag;
        Assert.NotNull(castleFlag);
        Assert.True(castleFlag!.Active);
        Assert.Equal(Math.Min(10, MilitarySystemStored(castle)), castleFlag.Soldiers);
        Assert.False(castleFlag.Military);

        // the site: a flag state exists, but the layer draws none while the construction has work left (DrawFlags tests the
        // two remainders)
        Assert.True(r.Feed.StateOf(id)!.UnderConstruction);
        Assert.False(r.Feed.StateOf(id)!.Flag!.Active);

        // finished and not occupied yet: the bare pole (mesh 0); then the first soldier: the flag of its kind and count
        int finished = -1, occupied = -1;
        for (int t = 0; t < 1500 && occupied < 0; t++)
        {
            r.Tick(1);
            var s = r.Feed.StateOf(id)!;
            if (finished < 0 && !s.UnderConstruction)
            {
                finished = world.Tick;
                Assert.False(s.Flag!.Active);
                Assert.Equal(0, BuildingRules.FlagMesh(s.Flag, TestPaths.BaseBuildingLooks));
            }
            if (s.Flag is { Active: true }) occupied = world.Tick;
        }
        output.WriteLine($"finished at {finished}, flag raised at {occupied}");
        Assert.True(finished > 0 && occupied >= finished);
        Assert.True(site.TerritoryActive);
        var flag = r.Feed.StateOf(id)!.Flag!;
        Assert.Equal(0, flag.SoldierKind);
        Assert.True(flag.Military);
        Assert.Equal(1 + flag.Soldiers, BuildingRules.FlagMesh(flag, TestPaths.BaseBuildingLooks));
        Assert.Equal(Garrisons.ProximityZoneA(site), flag.Zone);

        // the military box (kind 3): the slots of the HP-scaled capacity, the garrison's soldiers, the border icon's zone
        Assert.True(r.Selection.SelectAt(GuardHouse));
        Assert.Equal(SelectionKind.TerritoryBuilding, r.Selection.Kind);
        var box = BaseSelection.Read<MilitaryBoxPart>(world, r.Selection.Kind, r.Selection.Target).Content!;
        Assert.Equal(Garrisons.Capacity(site), box.Capacity);
        Assert.Equal(site.Military.Garrison.Count + site.Orders.Count, box.Soldiers.Count);
        Assert.All(box.Soldiers.Take(site.Military.Garrison.Count), s => Assert.True(s is { Amount: 1, Max: 1, NotAvailable: false } && s.Progress >= 0));
        Assert.Equal(Garrisons.ProximityZoneA(site), box.Zone);
        Assert.Equal("100%", InfoBoxMilitary.HealthPercent(box.Health));

        // the kind toggle: button 3 shows 14 "set to bowmen" (kind 0); available while every soldier is a swordsman in no fight
        Assert.Equal(GameActions.MilitarySetToBowMen, r.Selection.Actions[2]);
        Assert.Equal(0, site.SoldierKind);
        Assert.Equal((true, 0), r.Selection.Availability(GameActions.MilitarySetToBowMen));
        Assert.Equal(GameActions.MilitarySetToBowMen, r.Selection.Press(2));
        Assert.Equal(0x20012u, OriginalOf(world, r.Sent[^1]));
        Assert.Equal(1, site.SoldierKind);
        // with swordsmen still in it the kind cannot switch back (GetToggleSoldierKindBlockReason 1) while some are present
        if (site.Military.Garrison.Count > 0)
            Assert.Equal((false, 1), r.Selection.Availability(GameActions.MilitarySetToBowMen));
        // the flag follows the wanted kind at once (the bow set)
        r.Tick(1);
        if (r.Feed.StateOf(id)!.Flag is { Active: true } bowFlag)
        {
            Assert.Equal(1, bowFlag.SoldierKind);
            Assert.Equal(12 + bowFlag.Soldiers, BuildingRules.FlagMesh(bowFlag, TestPaths.BaseBuildingLooks));
        }
        // selected again, button 3 offers 13 "set to swordsmen" (SetSelectionKind reads the kind at selection)
        r.Selection.Reset();
        Assert.True(r.Selection.SelectAt(GuardHouse));
        Assert.Equal(GameActions.MilitarySetToSwordsMen, r.Selection.Actions[2]);
    }

    [Fact]
    public void TheBarracksBoxShowsItsCompanyAndCostsAndItsTogglesReachTheSimulation()
    {
        if (Open() is not { } r) return;
        var world = r.World;
        var village = world.System<VillageSystem>();
        var ms = world.System<MapSystem>();
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        Building? barracks = null;
        foreach (var key in new[] { "casernClayStone", "casernHalCross", "casernSwordBow" })
        {
            var type = world.Registry!.Get(BaseKinds.Building, key);
            var def = (BuildingDef)type.Definition;
            var cell = HexGrid.Spiral(ms.Info.StartPositions[0], 20).FirstOrDefault(c => ms.InMap(c) && ms.Query.CanPlaceBuildingTypeAt(def, c, 0), MapPos.None);
            if (cell.IsNone || !world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted) continue;
            barracks = village.BuildingAt(cell);
            output.WriteLine($"{key} at {cell}");
            break;
        }
        Assert.NotNull(barracks);
        Assert.True(r.Selection.SelectAt(barracks!.Cell));
        // the box's content does not depend on the construction; the kind of the finished barracks is 2
        var box = BaseSelection.Read<MilitaryBoxPart>(world, SelectionKind.Casern, r.Selection.Target).Content!;
        var config = world.System<MilitarySystem>().Config;
        for (int kind = 0; kind < 2; kind++)
        {
            var levels = SoldierTable.LevelRange(config, tribe, kind, true).Take(InfoBoxMilitary.CompanyLevels).ToList();
            for (int i = 0; i < InfoBoxMilitary.CompanyLevels; i++)
            {
                var slot = box.Company[kind * InfoBoxMilitary.CompanyLevels + i];
                if (i < levels.Count) Assert.Equal(SoldierTable.GetSoldier(config, tribe, kind, levels[i])!.Entry, slot!.Value.Good);
                else Assert.Null(slot);
            }
        }
        // the costs: the training slots' soldier goods' costs split into own and shared goods, each "%u/%u"
        var training = barracks.Training!;
        var std = training.Slots[0].Costs.Select(c => c.Good!.Entry!).ToHashSet();
        var bow = training.Slots[1].Costs.Select(c => c.Good!.Entry!).ToHashSet();
        Assert.Equal(std.Intersect(bow).Count(), box.CostBoth.Count);
        if (std.Except(bow).Any()) Assert.Contains(box.CostStd!.Value.Good, std.Except(bow));
        if (bow.Except(std).Any()) Assert.Contains(box.CostBow!.Value.Good, bow.Except(std));
        Assert.All(box.CostBoth, c => Assert.Matches(@"^\d+/\d+$", c.Text));
        Assert.Equal(training.Upgrade.Cost[0].Good!.Entry, box.Upgrade!.Value.Good);

        // the toggles of buttons 2..4 swap by the switches and send 0x20018 (slot 0, slot 1) and 0x20019
        r.Selection.SetKind(SelectionKind.Casern, refreshPanel: false);
        bool sword = training.Slots[0].Enabled, up = training.Upgrade.Enabled;
        Assert.Equal(sword ? GameActions.CasernDisableTrainingSword : GameActions.CasernEnableTrainingSword, r.Selection.ShownAction(1));
        Assert.Equal(up ? GameActions.CasernDisableUpgrading : GameActions.CasernEnableUpgrading, r.Selection.ShownAction(3));
        r.Selection.Press(1);
        Assert.Equal(new ToggleCasernTraining(barracks.Id.Value, 0), r.Sent[^1]);
        Assert.NotEqual(sword, training.Slots[0].Enabled);
        Assert.Equal(sword ? GameActions.CasernEnableTrainingSword : GameActions.CasernDisableTrainingSword, r.Selection.ShownAction(1));
        r.Selection.Press(2);
        Assert.Equal(new ToggleCasernTraining(barracks.Id.Value, 1), r.Sent[^1]);
        r.Selection.Press(3);
        Assert.Equal(0x20019u, OriginalOf(world, r.Sent[^1]));
        Assert.NotEqual(up, training.Upgrade.Enabled);
    }

    static int MilitarySystemStored(Building b) =>
        b.OutputStock.Entries.Where(e => e.Key.Definition is GoodDef { SettlerType: SettlerType.Soldier }).Sum(e => e.Value);

    static uint OriginalOf(World world, IGameCommand c) =>
        world.Catalog.Commands.Types.First(t => t.Type == c.GetType()).Original ?? 0;
}
