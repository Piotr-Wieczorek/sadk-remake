using Core.Game;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The named work behaviours (docs/remake/mods.md §14.1): the base game's twelve under the working modes' names and its step
/// list <c>work.steps</c>, a mod's
/// behaviour added or replacing one by name, the load error of a name nothing registers, the match identity's record of a
/// mod's behaviours, and the view of their properties the info box reads.
/// </summary>
public sealed class WorkBehaviourTests
{
    static SimulationSource Mod(params Type[] types) => SimulationSource.Of("test", types);

    static VillageSystem VillageOf(SimulationCatalog catalog) =>
        new World(catalog, new MatchSetup { Players = new[] { 0, 1 } }).System<VillageSystem>();

    [Fact]
    public void CoreGameRegistersTheTwelveBaseBehavioursAndTheStepListAndRecordsNothing()
    {
        var c = SimKit.Catalog(SimKit.CoreGame);
        var modes = Enum.GetValues<BuildingWorkingMode>();
        Assert.Equal(12, modes.Length);
        Assert.Equal(modes.Select(WorkBehaviourNames.BaseName).Append(StepListWork.Name).Order(StringComparer.Ordinal),
            c.Named.Registry(WorkBehaviourNames.Registry)!.Names);
        foreach (var (name, implementation) in c.Named.Registry(WorkBehaviourNames.Registry)!.Entries)
        {
            Assert.Equal("core.game", implementation.Owner);
            Assert.IsAssignableFrom<IWorkBehaviour>(implementation.Instance);
        }
        // the base game alone: no record (the identity's part not recorded), nothing in the checksum
        Assert.Null(c.Named.Record);
        var identity = MatchIdentity.Of(c, null);
        Assert.Null(identity.Named);
        var w = new SimBinaryWriter();
        identity.Write(w);
        Assert.Null(MatchIdentity.Read(new SimBinaryReader(w.ToArray())).Named);
        Assert.Null((identity with { EngineVersion = "", MatchSettings = null }).Named);
        var older = new SimBinaryWriter();
        (identity with { EngineVersion = "", MatchSettings = null }).Write(older);
        Assert.Equal(1, older.ToArray()[0]);                                    // without the parts of form 2 and 3: form 1
    }

    [Fact]
    public void AModAddsABehaviourAndReplacesABaseOneByName()
    {
        var c = SimKit.Catalog(SimKit.CoreGame, Mod(typeof(NeverWorks), typeof(TestIdling)));
        var village = VillageOf(c);
        var own = new BuildingDef { Name = "saltworks" };
        own.Production.Behaviour = new SlotUse("test.neverWorks");
        Assert.IsType<NeverWorks>(village.WorkOf(own));
        var tower = new BuildingDef { Name = "tower" };
        tower.Production.WorkingMode = BuildingWorkingMode.Idling;
        Assert.IsType<TestIdling>(village.WorkOf(tower));
        Assert.True(village.TraitsOf(tower).Scholar);
        var mine = new BuildingDef { Name = "mine", Size = 8 };
        Assert.IsType<ProducingWork>(village.WorkOf(mine));
        // a mod's names are recorded, every name with the mod that supplies it, and survive the identity's binary form; a name
        // core.game alone registers is not recorded
        var record = c.Named.Record!;
        Assert.Contains(("workBehaviour:test.neverWorks", $"test:{typeof(NeverWorks).FullName}"), record);
        Assert.Contains(("workBehaviour:work.idling", $"test:{typeof(TestIdling).FullName}"), record);
        Assert.DoesNotContain(record, r => r.Name == "workBehaviour:work.mining");
        var identity = MatchIdentity.Of(c, null);
        var w = new SimBinaryWriter();
        identity.Write(w);
        var read = MatchIdentity.Read(new SimBinaryReader(w.ToArray()));
        Assert.Equal(record, read.Named);
        Assert.Empty(read.Compare(identity, "the save"));
        var other = MatchIdentity.Of(SimKit.Catalog(SimKit.CoreGame, Mod(typeof(NeverWorks))), null);
        Assert.Contains(read.Compare(other, "the save"), x => x.Contains("named implementations"));
    }

    /// <summary>
    /// A mod wraps a base behaviour on the layer base (every member asks the one below unless it overrides it) or derives a
    /// behaviour of its own from an unsealed base class.
    /// </summary>
    [Fact]
    public void AModWrapsABaseBehaviourOnTheLayerBaseOrDerivesFromIt()
    {
        var c = SimKit.Catalog(SimKit.CoreGame, Mod(typeof(IdleMiners), typeof(PlainMining)));
        var village = VillageOf(c);
        var woodcutter = new BuildingDef { Name = "woodcutter" };
        woodcutter.Production.WorkingMode = BuildingWorkingMode.Mining;
        var layer = Assert.IsType<IdleMiners>(village.WorkOf(woodcutter));
        Assert.IsType<MiningWork>(layer.Lower);
        Assert.False(layer.Start(default));
        Assert.True(layer.LinksDeposit);
        Assert.True(layer.PutsDownExtraUnits);
        Assert.True(layer.WorksAtDeposit);
        Assert.False(layer.WorkTargetMoves(default));
        Assert.Contains(("workBehaviour:work.mining", $"core.game:{typeof(MiningWork).FullName}>test:{typeof(IdleMiners).FullName}"), c.Named.Record!);
        var own = new BuildingDef { Name = "plainpit" };
        own.Production.Behaviour = new SlotUse("test.plainMining");
        var plain = Assert.IsType<PlainMining>(village.WorkOf(own));
        Assert.True(plain.LinksDeposit);
        Assert.False(plain.PutsDownExtraUnits);
    }

    [Fact]
    public void ANameNothingRegistersIsALoadErrorNamingTheBuilding()
    {
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var lost = new BuildingDef { Name = "lost" };
        lost.Production.Behaviour = new SlotUse("test.missing");
        registry.Define(BaseKinds.Building, "lostBuilding", lost, "test", 0x3001);
        registry.Define(BaseKinds.Building, "plain", new BuildingDef { Name = "plain" }, "test", 0x3002);
        registry.Freeze();
        var c = SimKit.Catalog(SimKit.CoreGame);
        var errors = new Sadk.Engine.Diagnostics();
        SlotUses.Check(registry, c.Named, errors);
        Assert.Equal(new[] { "[test] building 'lostBuilding': unknown work behaviour 'test.missing'" }, errors.Texts());
        var e = Assert.Throws<InvalidOperationException>(() => VillageOf(c).WorkOf(lost));
        Assert.Contains("test.missing", e.Message);
        Assert.Contains("lost", e.Message);
    }

    [Fact]
    public void AWrongWorkBehaviourClassIsACatalogError()
    {
        var c = SimKit.Build(new[] { SimKit.CoreGame, Mod(typeof(LooseBehaviour)) });
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("LooseBehaviour") && e.Contains("exactly one slot interface"));
    }

    // the view the info box reads (SelectionRules.BuildingKind) gives what the working mode tests gave: sacrifice 9, mine
    // size 8 with 6, scholar 11, and the woodcutter's work object 1, for every shipped building type
    [Fact]
    public void TheInfoBoxViewGivesTheWorkingModesKinds()
    {
        if (!MatchKit.Available) return;
        var village = VillageOf(SimKit.Catalog(SimKit.CoreGame));
        int n = 0;
        foreach (var e in MatchKit.Registry.Entries(BaseKinds.Building))
        {
            var d = e.As<BuildingDef>();
            var mode = d.Production.WorkingMode;
            Assert.Equal(new WorkBehaviourTraits(WorkBehaviourNames.BaseName(mode), mode == BuildingWorkingMode.Sacrifice,
                d.Size == 8 && mode == BuildingWorkingMode.Producing, mode == BuildingWorkingMode.Scholar, mode == BuildingWorkingMode.Mining),
                ((IWorkBehaviourView)village).TraitsOf(d));
            n++;
        }
        Assert.True(n > 100, $"{n} building types");
    }

    // a mod's behaviour named by a shipped building's definition runs for its worker in a match; the match records it
    [Heavy]
    [Fact]
    public void AModBehaviourRunsForTheBuildingWhoseDefinitionNamesIt()
    {
        if (MatchKit.RegistryWith(r => r.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter").As<BuildingDef>()
                .Production.Behaviour = new SlotUse("test.neverWorks")) is not { } registry) return;
        var catalog = MatchKit.Catalog(Mod(typeof(NeverWorks)));
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.Setup(map) with { GodPlayers = new[] { 0 } };
        var world = new World(catalog, setup, new WorldInputs(registry, map.Map));
        Assert.Contains(world.Identity.Named!, p => p.Name == "workBehaviour:test.neverWorks");
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var type = registry.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter");
        var def = type.As<BuildingDef>();
        Assert.IsType<NeverWorks>(village.WorkOf(def));
        var path = new List<MapPos>();
        var cell = HexGrid.Spiral(castle.Cell, 12).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)
            && ((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var site = village.BuildingAt(cell)!;
        int before = NeverWorks.Starts, worked = 0;
        for (int i = 0; i < 2500; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            if (site.WorkerSlots.Any(id => world.System<SettlerSystem>().ById(id) is Worker { State: SettlerStates.Work })) worked++;
        }
        Assert.True(site.WorkerCount > 0, "the woodcutter got its worker");
        Assert.True(NeverWorks.Starts > before, "the mod's behaviour chose the next work");
        Assert.Equal(0, worked);
    }
}
