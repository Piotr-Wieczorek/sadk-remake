using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Rendering.Buildings;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The marks of the render inputs (docs/remake/sim-boundary.md §4.4): the announcement after a tick compares only the entities
/// marked where a source of their inputs was written and those it watches every tick; with
/// <see cref="World.CheckRenderInputMarks"/> (on in every <see cref="SettlerStreamTests.Run"/>) it compares every other entity
/// too and throws at a difference, a source written without its mark. The cases where a mark is easy to miss, each followed
/// record by record by the stream proofs' mirrors: a loaded match, a sacrifice that speeds the carriers and the production, the
/// buffs from a sacrifices view a mod's system offers (no write of it is seen), a buff through a product rule a mod supplies, a
/// territory taken from a player, and the editor's edits.
/// </summary>
public sealed class RenderInputMarkTests(ITestOutputHelper output)
{
    [Fact]
    public void AMatchLoadedFromASaveFollowsRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var run = new SettlerStreamTests.Run(world, output);
        for (int t = 0; t < 300; t++) run.Step();
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        var buildings = new WorldStreamTests.BuildingsProbe();
        var goods = new WorldStreamTests.GoodsProbe();
        var animals = new WorldStreamTests.AnimalsProbe();
        var again = new SettlerStreamTests.Run(loaded, output, [buildings, goods, animals]);
        for (int t = 0; t < 300; t++) again.Step();
        again.Report("MP_2P_steinfjord, loaded");
        output.WriteLine($"  buildings: {buildings}\n  goods: {goods}\n  animals: {animals}");
        Assert.True(buildings.Compared > 0 && goods.Carried > 0 && animals.Walking > 0, $"{buildings}; {goods}; {animals}");
    }

    /// <summary>
    /// A sacrifice of the carriers' speed and one of the production speed, started and aborted: the tables change in a tick, and a
    /// carrier's speed effect (the settlers' comparison) and a workshop's production time buff follow, on and off again.
    /// </summary>
    [Theory]
    [InlineData(SacrificeEffectType.CarrierSpeed)]
    [InlineData(SacrificeEffectType.ProductionSpeed)]
    public void ASacrificeOfTheSpeedsFollowsRecordByRecord(SacrificeEffectType effect)
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var village = world.System<VillageSystem>();
        var workshop = Place(world, d => d.Production.WorkingMode == BuildingWorkingMode.Producing && d.Production.Product.Good is { IsResolved: true });
        var buildings = new WorldStreamTests.BuildingsProbe();
        var speeds = new SpeedProbe();
        Func<bool> holds = effect == SacrificeEffectType.CarrierSpeed ? () => speeds.Now > 0 : () => village.BuffsOf(workshop).Holds != 0;
        var (run, entry, held, over) = Sacrifice(world, effect, [buildings, speeds], compareSettlers: true, holds, workshop);
        run.Report($"MP_2P_steinfjord, {entry.Key}");
        output.WriteLine($"  {speeds.Raised} speed effects raised, {speeds.Lowered} lowered; {buildings}");
        Assert.True(held && over, $"{entry.Key}: held {held}, over {over}");
        if (effect == SacrificeEffectType.CarrierSpeed) Assert.True(speeds.Raised > 0 && speeds.Lowered > 0, $"{speeds.Raised} raised, {speeds.Lowered} lowered");
    }

    /// <summary>
    /// The buffs from a sacrifices view a mod's system offers ahead of core.game's (<see cref="TickedSacrifices"/>): its territory
    /// flag follows the tick, a value of the view alone, and the view counts each change in its
    /// <see cref="ISacrificesView.ModifiersVersion"/>, so the buildings are compared when it changes, not after every tick. A
    /// finished guard house of a god player shows it (a headquarters and a site are compared every tick anyway).
    /// </summary>
    [Fact]
    public void BuffsFromAModsSacrificesViewFollowRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0 } },
            MatchKit.Catalog(SimulationSource.Of("test", typeof(TickedSacrifices))));
        Assert.IsType<TickedSacrifices>(world.View<ISacrificesView>());
        var village = world.System<VillageSystem>();
        var tower = Place(world, d => d.Military.TerritoryBuilding && d.Military.TerritoryRange > 0 && !VillageSystem.IsHeadquartersType(d));
        var buildings = new WorldStreamTests.BuildingsProbe();
        var run = new SettlerStreamTests.Run(world, output, [buildings], compareSettlers: false);
        bool before = false, during = false, after = false;
        for (int t = 0; t < TickedSacrifices.To + 60; t++)
        {
            run.Step();
            Assert.False(tower.UnderConstruction, "the guard house of a god player is finished at once");
            bool holds = village.BuffsOf(tower)[village.BuffKinds.IndexOf(BuildingBuffNames.Territory)] == true;
            if (world.Tick < TickedSacrifices.From) before |= holds;
            else if (world.Tick < TickedSacrifices.To) during |= holds;
            else after |= holds;
        }
        output.WriteLine($"MP_2P_steinfjord: tick {world.Tick}: {tower.Type?.Key} buffed before {before}, during {during}, after {after}; {buildings}");
        Assert.True(!before && during && !after, $"buffed before {before}, during {during}, after {after}");
    }

    /// <summary>
    /// A mod's sacrifices view that changes an answer without counting it (<see cref="SilentSacrifices"/>) is found by the check:
    /// the tick its territory flag rises throws, naming the building whose buff changed unmarked.
    /// </summary>
    [Fact]
    public void AModsSacrificesViewThatDoesNotCountAChangeIsFoundByTheCheck()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0 } },
            MatchKit.Catalog(SimulationSource.Of("test", typeof(SilentSacrifices))));
        Assert.IsType<SilentSacrifices>(world.View<ISacrificesView>());
        Place(world, d => d.Military.TerritoryBuilding && d.Military.TerritoryRange > 0 && !VillageSystem.IsHeadquartersType(d));
        var run = new SettlerStreamTests.Run(world, output, [new WorldStreamTests.BuildingsProbe()], compareSettlers: false);
        InvalidOperationException? thrown = null;
        for (int t = 0; t < TickedSacrifices.From + 20 && thrown is null; t++)
            try { run.Step(); }
            catch (InvalidOperationException x) { thrown = x; }
        Assert.NotNull(thrown);
        Assert.Contains("unmarked", thrown!.Message);
        Assert.InRange(world.Tick, TickedSacrifices.From - 1, TickedSacrifices.From + 1);
    }

    /// <summary>
    /// A buff through a product rule a mod supplies (<see cref="OnePlusWhileDoubled"/>, a layer over core.game's): a farm's
    /// product buff holds while the corn doubling runs, as the mod's rule answers the query the doubling flag changes, and goes
    /// when the sacrifice is aborted.
    /// </summary>
    [Fact]
    public void ABuffThroughAModsProductRuleFollowsRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded), MatchKit.Catalog(SimulationSource.Of("test", typeof(OnePlusWhileDoubled))));
        Assert.IsType<OnePlusWhileDoubled>(world.Rules.Get<IProductAmountRule>());
        var village = world.System<VillageSystem>();
        var farm = Place(world, d => d.Production.WorkingMode == BuildingWorkingMode.Farming);
        var buildings = new WorldStreamTests.BuildingsProbe();
        var (_, entry, held, over) = Sacrifice(world, SacrificeEffectType.CornDoubleProduction, [buildings], compareSettlers: false,
            () => village.BuffsOf(farm)[village.BuffKinds.IndexOf(BuildingBuffNames.Product)] == true, farm);
        output.WriteLine($"MP_2P_steinfjord: {entry.Key}: {buildings}");
        Assert.True(held && over, $"{entry.Key}: held {held}, over {over}");
    }

    /// <summary>
    /// A territory taken from a player in a tick (<see cref="TerritoryTaker"/>: a source of player 1 beside player 0's castle):
    /// what stood on the land is checked and goes, and the settlers, buildings and goods follow.
    /// </summary>
    [Fact]
    public void ATerritoryTakenFollowsRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.Setup(loaded), MatchKit.Catalog(SimulationSource.Of("test", typeof(TerritoryTaker))));
        var buildings = new WorldStreamTests.BuildingsProbe();
        var goods = new WorldStreamTests.GoodsProbe();
        var run = new SettlerStreamTests.Run(world, output, [buildings, goods]);
        for (int t = 0; t < TerritoryTaker.At + 200; t++) run.Step();
        var taker = world.System<TerritoryTaker>();
        output.WriteLine($"MP_2P_steinfjord: tick {world.Tick}: {taker.Taken} cells taken; {buildings}; {goods}");
        Assert.True(taker.Taken > 0, "no cell of player 0 taken");
    }

    /// <summary>
    /// The editor's edits on a standing world (<see cref="MapEditing"/>: an animal and a building added, the edit undone and done
    /// again): the editor announces in full after every frame, and the collection after the edits finds every change marked.
    /// </summary>
    [Fact]
    public void TheEditorsEditsAreMarked()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        world.CheckRenderInputMarks = true;
        var motion = new List<MotionSample>();
        world.CollectMotion(motion);
        world.TakeEvents();
        var edit = new MapEditing(world);
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var map = world.System<MapSystem>();
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = MapEditing.BuildingTypes(tribe, Core.Game.Map.PlacementClassSet.Base).First(e => e.Definition is BuildingDef { Size: 7 });
        var at = HexGrid.Spiral(castle.Cell, 16).First(c => HexGrid.Distance(c, castle.Cell) >= 5 && edit.CheckBuilding(type, 0, c) == BuildingCheck.Ok);
        var animalType = world.Registry!.Entries(BaseKinds.Animal)[0];
        var grass = HexGrid.Spiral(at, 12).First(c => HexGrid.Distance(c, at) >= 4 && map.InMap(c) && !map.HasBits(c, GridBits.Blocked | GridBits.Building | GridBits.Water));
        edit.Begin("test");
        var building = edit.AddBuilding(type, 0, at);
        var animal = edit.AddAnimal(animalType, grass);
        var record = edit.End();
        Assert.True(building.IsValid && animal.IsValid);
        void Frame(string what)
        {
            world.AnnounceRenderInputs();
            motion.Clear();
            world.CollectMotion(motion);
            output.WriteLine($"{what}: {world.TakeEvents().Length} events, {motion.Count} samples");
        }
        Frame("added");
        edit.Undo(record);
        Frame("undone");
        edit.Redo(record);
        Frame("done again");
        Assert.Contains(motion, m => m.Id == animal);
    }

    // a building of player 0 whose type the test asks for (its tribe's types first, then the registry's), placed on player 0's
    // land nearest its castle before the first tick (a building takes ids, which the host's fences allow only in a tick or a
    // command)
    static Building Place(World world, Func<BuildingDef, bool> kind)
    {
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var types = tribe.Buildings.Select(r => r.Entry!).Concat(world.Registry!.EntriesById(BaseKinds.Building))
            .Where(e => e.Definition is BuildingDef d && kind(d));
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var map = world.System<MapSystem>();
        foreach (var type in types)
            foreach (var c in HexGrid.Spiral(castle.Cell, 30))
                if (HexGrid.Distance(c, castle.Cell) >= 4 && map.Query.CanPlaceBuildingTypeAt((BuildingDef)type.Definition!, c, 0))
                    return world.System<VillageSystem>().PlaceBuilding(world.System<PlayerTable>()[0], type, c);
        // a type no cell takes (a farm wants its ground): on free land of player 0, as SacrificeTests places a flame
        bool Free(MapPos c) => HexGrid.Distance(c, castle.Cell) >= 5 && HexGrid.Spiral(c, 3).All(n => map.InMap(n) && map.TerritoryAt(n) == 0
            && !map.HasBits(n, GridBits.Blocked | GridBits.Building | GridBits.Water)
            && !map.ObjectAt(n, CellLayer.Flag).IsValid && !map.ObjectAt(n, CellLayer.Street).IsValid);
        return world.System<VillageSystem>().PlaceBuilding(world.System<PlayerTable>()[0], types.First(), HexGrid.Spiral(castle.Cell, 30).First(Free));
    }

    // the plainest sacrifice of player 0 whose effects include the type, before the first tick: a flame with it researched,
    // ordered and its cost delivered, as SacrificeTests does (the flame's update starts it in the first tick); a street from the
    // castle to the building, for a carrier; stepped until what it does holds, 20 more, aborted, and stepped until it no longer
    // holds
    (SettlerStreamTests.Run Run, RegistryEntry Entry, bool Held, bool Over) Sacrifice(World world, SacrificeEffectType effect,
        IReadOnlyList<IStreamProbe> probes, bool compareSettlers, Func<bool> holds, Building to)
    {
        var sacrifices = world.System<SacrificeSystem>();
        var entry = world.Registry!.EntriesById(BaseKinds.Sacrifice)
            .Where(e => e.Definition is SacrificeDef { Target: SacrificeTarget.Owner } d && d.Effects.Any(x => x.Type == effect))
            .OrderBy(e => e.Key.Length).ThenBy(e => e.Key, StringComparer.Ordinal).First();
        var def = (SacrificeDef)entry.Definition;
        var flame = SacrificeTests.PlaceFlame(world, 0);
        sacrifices.PlayerData(0).Research.Researched[entry.OriginalId!.Value] = 0;
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, entry.OriginalId!.Value), 0).Accepted);
        flame.Requests.ClearAll();
        foreach (var cost in def.Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        var run = new SettlerStreamTests.Run(world, output, probes, compareSettlers);
        run.Step();
        var net = world.System<StreetNetSystem>();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var from = net.FlagById(castle.EntranceFlag)!.Cell;
        var toFlag = net.FlagById(to.EntranceFlag)!.Cell;
        Assert.True(run.Host.Submit(new StartStreet(from.X, from.Y, false)).Queued && run.Host.Submit(new ExtendStreet(toFlag.X, toFlag.Y)).Queued);
        bool held = false, over = false;
        for (int t = 0; t < 600 && !held; t++)
        {
            run.Step();
            held = holds();
        }
        for (int t = 0; t < 20; t++) run.Step();
        Assert.True(run.Host.Submit(new AbortSacrifice(flame.Id.Value)).Queued);
        for (int t = 0; t < 200 && !over; t++)
        {
            run.Step();
            over = !holds();
        }
        for (int t = 0; t < 10; t++) run.Step();
        return (run, entry, held, over);
    }

    // counts the settlers' speed effects as the records turn them on and off
    sealed class SpeedProbe : IStreamProbe
    {
        readonly Dictionary<long, bool> raised = new();
        public int Raised, Lowered;

        /// <summary>
        /// The settlers whose speed effect holds now.
        /// </summary>
        public int Now => raised.Values.Count(v => v);

        public void Apply(TickRecord record)
        {
            foreach (var e in record.Events.Span)
                if (e is SettlerRenderInputsChanged i)
                {
                    bool was = raised.GetValueOrDefault(i.Settler.Value);
                    if (i.Inputs.SpeedRaised && !was) Raised++;
                    if (!i.Inputs.SpeedRaised && was) Lowered++;
                    raised[i.Settler.Value] = i.Inputs.SpeedRaised;
                }
        }

        public void Compare(IWorldView world, TickRecord last) { }
    }

    /// <summary>
    /// A mod's sacrifices view, first in tick order: core.game's answers, with every player's territory flag raised by one from
    /// tick <see cref="From"/> to <see cref="To"/> (a value of the view alone), each change counted in its
    /// <see cref="ModifiersVersion"/> on top of core.game's.
    /// </summary>
    [SimSystem("test.tickedSacrifices", Before = "core.game.sacrifices")]
    public class TickedSacrifices : SimSystem, ISacrificesView
    {
        public const int From = 100, To = 200;

        protected ISacrificesView Core => World.System<SacrificeSystem>();

        public virtual int ModifiersVersion => Core.ModifiersVersion + (World.Tick >= To ? 2 : World.Tick >= From ? 1 : 0);

        public IReadOnlyList<RunningSacrificeInfo> RunningOf(int player) => Core.RunningOf(player);
        public IReadOnlyList<RunningSacrificeInfo> IncomingOf(int player) => Core.IncomingOf(player);
        public IReadOnlyList<(RegistryEntry Definition, float Progress)> CooldownsOf(int player) => Core.CooldownsOf(player);
        public (RegistryEntry Definition, EntityId Building, float Progress)? ResearchOf(int player) => Core.ResearchOf(player);
        public IReadOnlyList<RegistryEntry> Offers(int player) => Core.Offers(player);
        public bool IsResearched(int player, RegistryEntry definition) => Core.IsResearched(player, definition);
        public (int State, RegistryEntry? Definition, float Delivered)? BuildingState(EntityId building) => Core.BuildingState(building);
        public int CheckCanOrder(EntityId building, RegistryEntry definition) => Core.CheckCanOrder(building, definition);
        public int CheckCanStart(EntityId building) => Core.CheckCanStart(building);
        public int AbortOrCancelBlockReason(EntityId building) => Core.AbortOrCancelBlockReason(building);
        public int ResearchState(EntityId building, RegistryEntry definition) => Core.ResearchState(building, definition);
        public float Effective(int player, int type) => Core.Effective(player, type);
        public int Flag(int player, int type) =>
            Core.Flag(player, type) + (type == (int)SacrificeEffectType.ExpandTerritory && World.Tick is >= From and < To ? 1 : 0);
        public bool Paused => Core.Paused;
        public IReadOnlyList<EntityId> SacrificeBuildings => Core.SacrificeBuildings;
        public RunningSacrificeInfo? ActiveAt(EntityId building) => Core.ActiveAt(building);
    }

    /// <summary>
    /// <see cref="TickedSacrifices"/> without the count of its own changes: what a mod's view must not do.
    /// </summary>
    [SimSystem("test.silentSacrifices", Before = "core.game.sacrifices")]
    public sealed class SilentSacrifices : TickedSacrifices
    {
        public override int ModifiersVersion => Core.ModifiersVersion;
    }

    /// <summary>
    /// <c>production.productAmount</c> as a mod layers it over core.game's: one more unit than the slot while the doubling flag is
    /// set, the slot's amount otherwise.
    /// </summary>
    [SlotImplementation]
    public sealed class OnePlusWhileDoubled(IProductAmountRule below) : ProductAmountLayer(below)
    {
        public override int Amount(in ProductAmountQuery query) => query.DoublingFlag > 0 ? query.Amount + 1 : query.Amount;
    }

    /// <summary>
    /// At tick <see cref="At"/> a territory source of player 1 with radius 5, seven cells from player 0's castle: the land around
    /// it changes hands in the tick.
    /// </summary>
    [SimSystem("test.territoryTaker", After = "core.game.village")]
    public sealed class TerritoryTaker : SimSystem
    {
        public const int At = 150;

        /// <summary>
        /// The cells of player 0 that became player 1's.
        /// </summary>
        public int Taken { get; private set; }

        public override void Update()
        {
            if (World.Tick != At) return;
            var castle = World.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
            var map = World.System<MapSystem>();
            var source = castle.Cell;
            for (int i = 0; i < 7; i++) source = HexGrid.Step(source, 1);
            var cells = HexGrid.Spiral(source, 5).Where(c => map.InMap(c) && map.TerritoryAt(c) == 0).ToList();
            map.AddTerritorySource(source, 5, 1, true);
            Taken = cells.Count(c => map.TerritoryAt(c) == 1);
        }
    }
}
