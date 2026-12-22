using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Rules;
using Core.Game.Rendering.BuildMode;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Base;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Placement rules (mods.md §14.1): <c>placement.nearWater</c> on a flat fixture map with a line of shore cells, run by the
/// site check after the original's tests, answered to build mode through the placement view, and checked at load.
/// </summary>
public sealed class PlacementRuleTests
{
    const int W = 24, H = 24, ShoreX = 15;
    static readonly MapPos Start = new(8, 10);
    static readonly MapPos Near = new(13, 10), Far = new(4, 12);

    static PropertiesHarness Types(int distance)
    {
        var h = new PropertiesHarness();
        h.Create("plank", "gp_create", "00000301");
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setSize", G("castle"), 4);
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("bp_setTerritoryRange", G("castle"), 9);
        h.Call("bp_setExploreRadius", G("castle"), 12);
        h.Call("bp_setWorkerLimit", G("castle"), 0);
        h.Call("bp_setConstructionTime", G("castle"), -1);
        foreach (var (key, id) in new[] { ("hut", "00000202"), ("saltworks", "00000203") })
        {
            h.Create(key, "bp_create", id);
            h.Call("bp_setSize", G(key), 7);
            h.Call("bp_setConstructionTime", G(key), 100);
        }
        foreach (var b in new[] { "castle", "hut", "saltworks" }) h.Call("tp_addBuilding", G("bavarians"), G(b));
        h.Registry.Get<BuildingDef>(BaseKinds.Building, "saltworks").Placement.Rules
            .Add(new SlotUse(NearWater.Name, ("distance", distance.ToString())));
        h.Registry.Freeze();
        return h;
    }

    /// <summary>
    /// A flat buildable map with one column of shore cells.
    /// </summary>
    static S2mMap Fixture()
    {
        var m = new S2mMap
        {
            Width = W, Height = H, VertexWidth = 4 * W + 1, VertexHeight = 4 * H + 1, UidCounter = 1000, MinHeight = -100,
        };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        m.Patterns = new int[W * H];
        m.GridStates = Enumerable.Range(0, W * H).Select(i => GridBits.Buildable | (i % W == ShoreX ? GridBits.Shore : 0)).ToArray();
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), W * H).ToArray();
        m.Territory = Enumerable.Repeat(-1, W * H).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[W * H]).ToArray();
        m.Continent = Enumerable.Repeat(-1, W * H).ToArray();
        m.Info.Name = "fixture";
        m.Info.Width = W;
        m.Info.Height = H;
        m.Info.StartPositions.Add(new Cell(Start.X, Start.Y));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        return m;
    }

    internal static World Build(int distance = 3) =>
        new(MatchKit.Catalog(), new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""),
            Slots = Enumerable.Range(0, 8).Select(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101, Name: "p0") : new MatchSlot(Colour: i)).ToArray(),
        }, new WorldInputs(Types(distance).Registry, Fixture()));

    static BuildingDef Def(World w, string key) => w.Registry!.Get<BuildingDef>(BaseKinds.Building, key);

    static int ShoreDistance(MapPos anchor) =>
        Enumerable.Range(0, H).Min(y => HexGrid.Distance(HexGrid.Step(anchor, 1), new MapPos(ShoreX, y)));

    [Fact]
    public void NearWaterAllowsOnlySitesWithAShoreCellWithinItsDistance()
    {
        var world = Build(distance: 3);
        var q = world.System<MapSystem>().Query;
        Assert.InRange(ShoreDistance(Near), 1, 3);
        Assert.True(ShoreDistance(Far) > 3);
        // the original's tests allow both sites; the rule refuses the far one
        Assert.True(q.CanPlaceBuildingAt(7, Near, 0));
        Assert.True(q.CanPlaceBuildingAt(7, Far, 0));
        Assert.True(q.CanPlaceBuildingTypeAt(Def(world, "hut"), Far, 0));
        Assert.True(q.CanPlaceBuildingTypeAt(Def(world, "saltworks"), Near, 0));
        Assert.False(q.CanPlaceBuildingTypeAt(Def(world, "saltworks"), Far, 0));
        // the rule comes after the original's tests: a site those refuse stays refused
        Assert.False(q.CanPlaceBuildingTypeAt(Def(world, "saltworks"), Near, 1));
        // the shared shore search finds the nearest shore cell from the entrance
        var shore = world.System<MapSystem>().NearestShoreCell(HexGrid.Step(Near, 1), 3);
        Assert.Equal((ShoreX, ShoreDistance(Near)), (shore.X, HexGrid.Distance(shore, HexGrid.Step(Near, 1))));
    }

    [Fact]
    public void ADistanceTooShortRefusesEverySiteOffTheShore()
    {
        var world = Build(distance: 0);
        var q = world.System<MapSystem>().Query;
        Assert.False(q.CanPlaceBuildingTypeAt(Def(world, "saltworks"), Near, 0));
        Assert.True(q.CanPlaceBuildingTypeAt(Def(world, "hut"), Near, 0));
    }

    [Fact]
    public void BuildModeAsksTheRulesThroughThePlacementView()
    {
        // the menu's tabs come from the placement classes' looks (core.game.plotLooks), which core.game registers: run alone,
        // no other test has registered them
        Renderer.BaseSelection.Ensure();
        var world = Build(distance: 3);
        var view = world.View<IBuildingPlacementQueries>()!;
        var saltworks = Def(world, "saltworks");
        Assert.True(view.PlacementRulesAllow(0, saltworks, Near));
        Assert.False(view.PlacementRulesAllow(0, saltworks, Far));
        Assert.True(view.PlacementRulesAllow(0, Def(world, "hut"), Far));
        Assert.Equal(view.CanPlaceBuildingTypeAt(0, saltworks, Far), world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(saltworks, Far, 0));
        // the menu opened at a cell: the cell's flags hold the original's tests, the rules disable what they refuse there
        var tribe = world.Registry!.Get<TribeDef>(BaseKinds.Tribe, "bavarians");
        var map = world.Map!;
        bool Enabled(MapPos cell, string key) =>
            BuildMenuModel.For(tribe, map.ConstructionFlagsAt(cell, 0), rulesAllow: b => view.PlacementRulesAllow(0, b, cell))
                .Single(e => e.Entry.Key == key).Enabled;
        Assert.True(Enabled(Near, "saltworks"));
        Assert.False(Enabled(Far, "saltworks"));
        Assert.True(Enabled(Far, "hut"));
    }

    [Fact]
    public void TheLoadRefusesAnUnknownRuleAndBadParametersNamingTheBuilding()
    {
        var catalog = MatchKit.Catalog();
        Assert.True(catalog.Named.TryGet<IPlacementRule>(PlacementRules.Registry, NearWater.Name, out var rule));
        Assert.IsType<NearWater>(rule);
        // core.game alone registers it with its behaviours: nothing is recorded
        Assert.Null(catalog.Named.Record);
        var h = Types(3);
        var errors = new Diagnostics();
        SlotUses.Check(h.Registry, catalog.Named, errors);
        Assert.Empty(errors);

        var bad = new PropertiesHarness();
        foreach (var (key, id) in new[] { ("a", "00000201"), ("b", "00000202"), ("c", "00000203") }) bad.Create(key, "bp_create", id);
        bad.Registry.Get<BuildingDef>(BaseKinds.Building, "a").Placement.Rules.Add(new SlotUse("placement.nearLava", ("distance", "2")));
        bad.Registry.Get<BuildingDef>(BaseKinds.Building, "b").Placement.Rules.Add(new SlotUse(NearWater.Name));
        bad.Registry.Get<BuildingDef>(BaseKinds.Building, "c").Placement.Rules.Add(new SlotUse(NearWater.Name, ("distance", "far")));
        bad.Registry.Freeze();
        SlotUses.Check(bad.Registry, catalog.Named, errors);
        Assert.Contains("[base] building 'a': unknown placement rule 'placement.nearLava'", errors.Texts());
        Assert.Contains(errors.Texts(), e => e.StartsWith("[base] building 'b': placement rule placement.nearWater:") && e.Contains("distance is missing"));
        Assert.Contains(errors.Texts(), e => e.StartsWith("[base] building 'c': placement rule placement.nearWater(distance=far):") && e.Contains("distance=\"far\""));
        Assert.Equal(3, errors.Count);
    }

    // the shapes the named implementations refuse, named with the mod: no rule interface, abstract, no constructor without
    // parameters, no name, a name the mod registers twice
    [Fact]
    public void AWrongPlacementRuleClassIsACatalogError()
    {
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("test", typeof(SimTestTypes.LooseRule),
            typeof(SimTestTypes.AbstractRule), typeof(SimTestTypes.RuleWithArgument), typeof(SimTestTypes.NamelessRule),
            typeof(SimTestTypes.TwiceRuleA), typeof(SimTestTypes.TwiceRuleB)) });
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.StartsWith("[test] SimTestTypes.LooseRule") && e.Contains("exactly one slot interface"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.StartsWith("[test] SimTestTypes.AbstractRule") && e.Contains("must be concrete"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.StartsWith("[test] SimTestTypes.RuleWithArgument") && e.Contains("needs a public constructor"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.StartsWith("[test] SimTestTypes.NamelessRule") && e.Contains("needs a name"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.StartsWith("[test] SimTestTypes.TwiceRuleB") && e.Contains("test.twice"));
        Assert.Equal(5, c.Diagnostics.Errors.Count());
    }

    // a mod's class whose constructor takes the contract wraps the one registered before it; a second mod's wraps the first's;
    // the record lists the stack bottom first, as a rule's layers; a wrapper with nothing below it is an error
    [Fact]
    public void AModsClassTakingTheContractWrapsTheOneBeforeItAndStacks()
    {
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("first", typeof(SimTestTypes.WrappedNearWater)),
            SimulationSource.Of("second", typeof(SimTestTypes.WrappedAgainNearWater)) });
        Assert.Empty(c.Diagnostics.Errors);
        Assert.True(c.Named.TryGet<IPlacementRule>(PlacementRules.Registry, NearWater.Name, out var rule));
        var top = Assert.IsType<SimTestTypes.WrappedAgainNearWater>(rule);
        var middle = Assert.IsType<SimTestTypes.WrappedNearWater>(top.Below);
        Assert.IsType<NearWater>(middle.Below);
        Assert.Contains(("placement:placement.nearWater",
            $"core.game:{typeof(NearWater).FullName}>first:{typeof(SimTestTypes.WrappedNearWater).FullName}>second:{typeof(SimTestTypes.WrappedAgainNearWater).FullName}"),
            c.Named.Record!);

        var lone = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("test", typeof(SimTestTypes.WrapsNothing)) });
        Assert.Contains(lone.Diagnostics.Errors.Texts(), e => e.StartsWith("[test] SimTestTypes.WrapsNothing") && e.Contains("nothing is registered"));
    }

    // a mod's rule under the base name replaces core.game's, and the match records it with the named implementations; the
    // names core.game alone registers stay out of the record
    [Fact]
    public void AModsRuleReplacesTheBaseOneAndIsRecorded()
    {
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("test", typeof(SimTestTypes.EverywhereNearWater)) });
        Assert.Empty(c.Diagnostics.Errors);
        Assert.True(c.Named.TryGet<IPlacementRule>(PlacementRules.Registry, NearWater.Name, out var rule));
        Assert.IsType<SimTestTypes.EverywhereNearWater>(rule);
        Assert.Equal(new[] { ("placement:placement.nearWater", $"test:{typeof(SimTestTypes.EverywhereNearWater).FullName}") }, c.Named.Record!);
        Assert.True(c.Named.Contains("workBehaviour", "work.mining"));
    }
}
