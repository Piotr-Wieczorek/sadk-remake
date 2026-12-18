using System.Text;
using Core.Game;
using Sadk.Engine;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Tests.Renderer;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Components with their own state (mods.md §14.2) over the base game's data: core.game's woodcutter given a counter (made
/// when the building is finished) and a site counter (made on the construction site) by an XML update, with the test types of
/// <c>tests/SimTestTypes/ComponentTestTypes.cs</c>. Their states are made and kept as the construction goes, ticked after the
/// village, shown as sections through the view and the info box, driven by their command, saved, checksummed, kept on a
/// change of owner and removed with the building; a match without components writes nothing of them. The load's checks run
/// on a small registry of their own.
/// </summary>
public sealed class BuildingComponentTests
{
    const string Xml = """
        <Defs>
          <Update kind="building" key="woodCutter">
            <Components>
              <Component use="test.counter" step="2"/>
              <Component use="test.siteCounter"/>
            </Components>
          </Update>
        </Defs>
        """;

    static readonly Lazy<Sadk.Engine.Registry.Registry?> Shared = new(() => MatchKit.RegistryWith(r =>
        Assert.Empty(XmlDefinitions.Apply(r, "comptest", DataSubStage.Updates, new[] { ("defs/comptest.xml", Encoding.UTF8.GetBytes(Xml)) }))));

    static SimulationCatalog Catalog => MatchKit.Catalog(SimulationSource.Of("comptest", typeof(CounterType), typeof(SiteCounterType)));

    static readonly MapPos Cutter = new(51, 60);

    sealed record Session(World World, Sadk.Session.SimHost Host, Building Building, RegistryEntry Type);

    /// <summary>
    /// MP_2P_steinfjord without computer players, a woodcutter site of player 0 placed.
    /// </summary>
    static Session? Open(SimulationCatalog? catalog = null)
    {
        if (Shared.Value is not { } registry) return null;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var world = new World(catalog ?? Catalog, MatchKit.WithoutComputers(map), new WorldInputs(registry, map.Map));
        var type = registry.Get(BaseKinds.Building, "woodCutter");
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, Cutter.X, Cutter.Y), 0).Accepted);
        world.TakeEvents();
        return new Session(world, MatchKit.Host(world), world.System<VillageSystem>().BuildingAt(Cutter)!, type);
    }

    static void Finish(Session s) => s.World.System<VillageSystem>().CompleteFromScript(s.Building);

    static string[] Names(Building b) => b.ComponentStates.Select(c => c.Name).ToArray();

    [Fact]
    public void ASiteHasItsSiteComponentsAndTheFinishedBuildingAllInTheTypesOrder()
    {
        if (Open() is not { } s) return;
        var d = s.Type.As<BuildingDef>();
        Assert.Equal(new[] { "test.counter(step=2)", "test.siteCounter" }, d.Components.Select(c => c.ToString()));
        Assert.True(s.Building.UnderConstruction);
        Assert.Equal(new[] { SiteCounterType.Name }, Names(s.Building));
        var site = s.Building.Component<CounterState>(SiteCounterType.Name);
        Assert.NotNull(site);
        Assert.Null(s.Building.Component<CounterState>(CounterType.Name));
        Finish(s);
        Assert.True(s.Building.Finished);
        Assert.Equal(new[] { CounterType.Name, SiteCounterType.Name }, Names(s.Building));
        Assert.Same(site, s.Building.Component<CounterState>(SiteCounterType.Name));
        // the castle's type has none
        Assert.All(s.World.System<VillageSystem>().Buildings.Where(b => b != s.Building), b => Assert.Empty(b.ComponentStates));
    }

    [Fact]
    public void TheyTickAfterTheVillageAndShowTheirSectionsInTheInfoBox()
    {
        if (Open() is not { } s) return;
        Finish(s);
        s.Host.Step(3);
        var counter = s.Building.Component<CounterState>(CounterType.Name)!;
        Assert.Equal(6, counter.Count);
        Assert.Equal(3, s.Building.Component<CounterState>(SiteCounterType.Name)!.Count);
        var sections = ((IWorldView)s.World).View<IComponentView>()!.SectionsOf(s.Building.Id);
        Assert.Equal(new[] { CounterType.Name, SiteCounterType.Name }, sections.Select(x => x.Component));
        Assert.Equal(new ComponentRow[] { new ComponentText("!COUNTING"), new ComponentBar("!COUNT", 6, 100), new ComponentButton("!RESET", 1) },
            sections[0].Rows);
        Assert.Equal("!COUNTER", sections[0].Title);
        // the typed snapshot: of the named component, or the first that offers one
        var view = ((IWorldView)s.World).View<IComponentView>()!;
        Assert.Equal(new CounterView(6, 2), view.StateOf<CounterView>(s.Building.Id, CounterType.Name));
        Assert.Equal(new CounterView(3, 1), view.StateOf<CounterView>(s.Building.Id, SiteCounterType.Name));
        Assert.Equal(new CounterView(6, 2), view.StateOf<CounterView>(s.Building.Id));
        Assert.Null(view.StateOf<CounterView>(s.Building.Id, "test.none"));
        Assert.Null(view.StateOf<string>(s.Building.Id));
        Assert.Throws<ArgumentException>(() => view.StateOf<CounterState>(s.Building.Id));
        // the info box of the selected building reads them through the view
        BaseSelection.Ensure();
        var target = new SelectionTarget(GameSelection.Building, s.Building.Id);
        var kind = InfoBoxes.Choose(s.World, 0, target);
        var part = InfoBoxes.Read(s.World, kind, target)!;
        Assert.Equal(sections.Select(x => (x.Component, x.Title, x.Rows.Count)), part.Sections.Select(x => (x.Component, x.Title, x.Rows.Count)));
        Assert.Empty(((IWorldView)s.World).View<IComponentView>()!.SectionsOf(s.World.System<VillageSystem>().Buildings.First(b => b.Owner == 0).Id));
    }

    [Fact]
    public void AButtonsCommandIsValidatedAndExecutedByTheComponentsType()
    {
        if (Open() is not { } s) return;
        Finish(s);
        s.Host.Step(2);
        long id = s.Building.Id.Value;
        Assert.Equal(CommandResult.Refused("component-action"), s.World.Execute(new ComponentAction(id, CounterType.Name, 2), 0));
        Assert.Equal(CommandResult.Refused("no-such-component"), s.World.Execute(new ComponentAction(id, "test.none", 1), 0));
        Assert.Equal(CommandResult.Refused("no-such-component"), s.World.Execute(new ComponentAction(-5, CounterType.Name, 1), 0));
        Assert.True(s.World.Execute(new ComponentAction(id, CounterType.Name, 1), 0).Accepted);
        Assert.Equal(0, s.Building.Component<CounterState>(CounterType.Name)!.Count);
        // the command has its id and a wire form of its own
        Assert.True(s.World.Catalog.Commands.TryGet("core.game.componentaction", out _));
    }

    static bool HasRecord(byte[] save, string name)
    {
        var tag = new byte[8];
        var bytes = Encoding.ASCII.GetBytes(name);
        BitConverter.TryWriteBytes(tag.AsSpan(0, 4), Crc32.Compute(bytes));
        BitConverter.TryWriteBytes(tag.AsSpan(4, 4), (uint)bytes.Length);
        return save.AsSpan().IndexOf(tag) >= 0;
    }

    [Fact]
    public void TheyAreSavedAndChecksummedAndALoadedMatchContinuesInStep()
    {
        if (Open() is not { } s) return;
        Finish(s);
        s.Host.Step(5);
        var save = s.Host.Save();
        Assert.True(HasRecord(save, "Remake Components"));
        var loaded = World.Load(s.World.Catalog, s.World.Registry!, SaveGame.Parse(save, s.World.Registry!));
        Assert.Empty(loaded.BuildWarnings);
        var b = loaded.System<VillageSystem>().ById(s.Building.Id)!;
        Assert.Equal((10, 5), (b.Component<CounterState>(CounterType.Name)!.Count, b.Component<CounterState>(SiteCounterType.Name)!.Count));
        var host = MatchKit.Host(loaded);
        host.Flush();
        Assert.Equal(save, host.Save());
        for (int i = 0; i < 20; i++)
        {
            s.Host.Step(1);
            host.Step(1);
            Assert.Equal(s.World.ComputeStateHash(), loaded.ComputeStateHash());
            Assert.Equal(s.World.ComputeStateHash(), loaded.ComputeStateHash());
        }
        // the state enters the checksum
        uint before = s.World.ComputeStateHash();
        s.Building.Component<CounterState>(CounterType.Name)!.Count++;
        Assert.NotEqual(before, s.World.ComputeStateHash());
    }

    [Fact]
    public void AChangeOfOwnerKeepsThemAndTheBuildingTakesThemAway()
    {
        if (Open() is not { } s) return;
        Finish(s);
        s.Host.Step(2);
        var village = s.World.System<VillageSystem>();
        var states = s.Building.ComponentStates.Select(c => c.State).ToList();
        var taken = village.TransferBuildingOwnership(s.Building, 1, notify: false)!;
        Assert.Equal(1, taken.Owner);
        Assert.Equal(states, taken.ComponentStates.Select(c => c.State));
        Assert.Empty(s.Building.ComponentStates);
        village.DestroyBuilding(taken);
        for (int i = 0; i < 200 && village.ById(taken.Id) is not null; i++) s.Host.Step(1);
        Assert.Null(village.ById(taken.Id));
        Assert.Empty(taken.ComponentStates);
        Assert.False(HasRecord(s.Host.Save(), "Remake Components"));
    }

    [Fact]
    public void AMatchWithoutComponentsWritesNothingOfThem()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), MatchKit.WithoutComputers(MatchKit.Map("MP_2P_steinfjord")));
        var host = MatchKit.Host(world);
        host.Step(3);
        Assert.All(world.System<VillageSystem>().Buildings, b => Assert.Empty(b.ComponentStates));
        var w = new ChecksumWriter();
        world.System<VillageRemakeStateSystem>().WriteChecksum(w);
        world.System<VillageRemakeStateSystem>().WriteState(w);
        Assert.Equal(new ChecksumWriter().Value, w.Value);
        Assert.False(HasRecord(host.Save(), "Remake Components"));
    }

    // a registry of its own: a building and a good, with the given components
    static (Sadk.Engine.Registry.Registry Registry, Diagnostics Problems) Checked(SlotUse[] building, SlotUse[]? good = null)
    {
        var r = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(r, "engine");
        var b = new BuildingDef();
        foreach (var u in building) b.Components.Add(u);
        r.Define(BaseKinds.Building, "mill", b, "comptest");
        var g = new GoodDef();
        foreach (var u in good ?? Array.Empty<SlotUse>()) g.Components.Add(u);
        r.Define(BaseKinds.Good, "flour", g, "comptest");
        var problems = new Diagnostics();
        ComponentTypes.Check(Catalog, r, problems);
        return (r, problems);
    }

    [Fact]
    public void TheLoadRefusesUnknownTypesBadParametersDuplicatesAndComponentsOutsideBuildings()
    {
        Assert.Empty(Checked(new[] { new SlotUse(CounterType.Name, ("step", "3")) }).Problems);
        Assert.Contains("unknown component type 'test.nope'", Checked(new[] { new SlotUse("test.nope") }).Problems.Texts().Single());
        Assert.Contains("step must be 1 or more", Checked(new[] { new SlotUse(CounterType.Name, ("step", "0")) }).Problems.Texts().Single());
        Assert.Contains("is not an integer", Checked(new[] { new SlotUse(CounterType.Name, ("step", "x")) }).Problems.Texts().Single());
        Assert.Contains("listed twice", Checked(new[] { new SlotUse(CounterType.Name), new SlotUse(CounterType.Name) }).Problems.Texts().Single());
        Assert.Contains("buildings only", Checked(Array.Empty<SlotUse>(), new[] { new SlotUse(CounterType.Name) }).Problems.Texts().Single());
    }

    [Fact]
    public void ComponentsEnterTheRecordsCanonicalFormOnlyWhenThereAreAny()
    {
        static string Sum(Action<BuildingDef> change)
        {
            var r = new Sadk.Engine.Registry.Registry();
            BaseKinds.Register(r, "engine");
            var b = new BuildingDef();
            change(b);
            r.Define(BaseKinds.Building, "mill", b, "comptest");
            r.Freeze();
            return r.Get(BaseKinds.Building, "mill").Checksum;
        }
        string plain = Sum(_ => { });
        Assert.Equal(plain, Sum(b => b.Components.Clear()));
        Assert.NotEqual(plain, Sum(b => b.Components.Add(new SlotUse(CounterType.Name))));
        Assert.NotEqual(Sum(b => b.Components.Add(new SlotUse(CounterType.Name, ("step", "1")))), Sum(b => b.Components.Add(new SlotUse(CounterType.Name, ("step", "2")))));
    }
}
