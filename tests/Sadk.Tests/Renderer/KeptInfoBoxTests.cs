using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Tests.Simulation;
using WarehouseBanMod;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The info boxes the view keeps (docs/remake/mod-api.md M12 "Kept info boxes"): one per box type, all dropped when what they
/// were built from changes (the world, the language, the interface's size, a registration of the boxes, their extensions, the
/// component rows' kinds, the widget kinds, the layout fonts or the button styles), and only the base game's own instances that
/// no mod extends. That a kept box shown again for another object shows what a box built anew shows is checked in the running
/// game (<c>core.game.infobox.walk</c>, docs/development.md "Game"): the tests build no Godot nodes.
/// </summary>
public sealed class KeptInfoBoxTests
{
    sealed class Kept(string name)
    {
        public string Name { get; } = name;
    }

    static InfoBoxSources Sources(IWorldView? world = null, string language = "en", float scale = 1f) => InfoBoxSources.Now(world, language, scale);

    // a world the boxes were built for (only its identity counts)
    sealed class FakeWorld : IWorldView
    {
        public int Tick => 0;
        public ISessionView Session => null!;
        public RuleSet Rules => null!;
        public MatchSettings MatchSettings => null!;
        public IMapView? Map => null;
        public TView? View<TView>() where TView : class => null;
        public bool TryGet<TView>(EntityId id, out TView view) where TView : class
        {
            view = null!;
            return false;
        }
        public void Query(EntityKind kind, GridRect cells, List<EntityId> into) { }
        public MatchSetup Setup => null!;
        public Sadk.Engine.Registry.Registry? Registry => null;
        public T? Config<T>(string key) where T : Sadk.Engine.Registry.Def => null;
    }

    [Fact]
    public void OneBoxIsKeptPerTypeAndAnotherBuildReplacesIt()
    {
        BaseSelection.Ensure();
        var kept = new KeptBoxes<Kept>();
        var dropped = new List<string>();
        var production = BaseSelection.Box(SelectionKind.Production);
        var store = BaseSelection.Box(SelectionKind.Depot);
        var now = Sources();

        var a = new Kept("production 1");
        kept.Keep(production, a, now, b => dropped.Add(b.Name));
        Assert.Same(a, kept.Find(production, now, b => dropped.Add(b.Name)));
        // the type's next build replaces its kept box: one per type, however often a type is shown
        for (int i = 2; i <= 5; i++) kept.Keep(production, new Kept($"production {i}"), now, b => dropped.Add(b.Name));
        Assert.Equal(1, kept.Count);
        Assert.Equal(new[] { "production 1", "production 2", "production 3", "production 4" }, dropped);
        kept.Keep(store, new Kept("store"), now, b => dropped.Add(b.Name));
        Assert.Equal(2, kept.Count);
        Assert.Null(kept.Find(BaseSelection.Box(SelectionKind.Flag), now, b => dropped.Add(b.Name)));
        // the box's holder lets go of one without dropping it (it frees it itself)
        var shown = kept.Find(store, now, b => dropped.Add(b.Name))!;
        kept.Forget(store, shown);
        Assert.False(kept.Holds(store, shown));
        Assert.Equal(1, kept.Count);
        Assert.Equal(4, dropped.Count);
    }

    [Fact]
    public void AChangeOfWhatTheBoxesWereBuiltFromDropsThemAll()
    {
        BaseSelection.Ensure();
        var production = BaseSelection.Box(SelectionKind.Production);
        var store = BaseSelection.Box(SelectionKind.Depot);
        var world = new object();
        var now = Sources();
        int Dropped(InfoBoxSources other)
        {
            var kept = new KeptBoxes<Kept>();
            int dropped = 0;
            kept.Keep(production, new Kept("production"), now, _ => dropped++);
            kept.Keep(store, new Kept("store"), now, _ => dropped++);
            Assert.True(kept.BuiltFrom(now));
            bool found = kept.Find(production, other, _ => dropped++) is not null;
            Assert.Equal(dropped == 0, found);
            Assert.Equal(dropped == 0 ? 2 : 0, kept.Count);
            return dropped;
        }
        // the same sources keep them
        Assert.Equal(0, Dropped(Sources()));
        // the language, the interface's size, another world (a new match, a load or a resync)
        Assert.Equal(2, Dropped(Sources(language: "de")));
        Assert.Equal(2, Dropped(Sources(scale: 1.25f)));
        Assert.Equal(2, Dropped(now with { World = new FakeWorld() }));
        // each registry's entries (a mod's registration that comes or goes replaces the snapshot)
        Assert.Equal(2, Dropped(now with { Boxes = world }));
        Assert.Equal(2, Dropped(now with { Extensions = world }));
        Assert.Equal(2, Dropped(now with { RowKinds = world }));
        Assert.Equal(2, Dropped(now with { WidgetKinds = world }));
        Assert.Equal(2, Dropped(now with { Fonts = world }));
        Assert.Equal(2, Dropped(now with { ButtonStyles = world }));
    }

    sealed class TestRowKind() : ComponentRowKind(typeof(ComponentRow))
    {
        public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row) => _ => { };
    }

    [Fact]
    public void TheSourcesFollowTheRegistrationsOfTheScopeInUse()
    {
        BaseSelection.Ensure();
        using var scope = RegistrySet.Current.OpenScope("test");
        using var used = RegistrySet.Use(scope);
        var before = Sources();
        Assert.Equal(before, Sources());
        // a mod's box, extension, row kind, widget kind, font and button style: each one a change, and its going away another
        var registrations = new Func<IDisposable>[]
        {
            () => scope.Register(InfoBoxes.Registry, "testmod.box", new InfoBox("testmod.box", "infoboxBuildingDefault", () => new FrameBoxPart()), "testmod"),
            () => scope.Register(InfoBoxes.Extensions, "testmod.extension", new BoxExtension(SelectionKind.Depot), "testmod"),
            () => scope.Register(ComponentRows.Registry, "testmod.row", new TestRowKind(), "testmod"),
            () => scope.Register(UiWidgetKinds.Registry, "testmod.widget", () => new Control(), "testmod"),
            () => scope.Register(UiLayoutFonts.Registry, "testmod.font", new UiLayoutFont("Regular"), "testmod"),
            () => scope.Register(UiButtonStyles.Registry, "999", UiButtonStyles.Default, "testmod"),
        };
        foreach (var register in registrations)
        {
            var at = Sources();
            var registration = register();
            var with = Sources();
            Assert.NotEqual(at, with);
            Assert.Equal(with, Sources());
            registration.Dispose();
            Assert.NotEqual(with, Sources());
        }
    }

    sealed class ModPart : InfoBoxPart
    {
    }

    [Fact]
    public void OnlyTheBaseGamesOwnInstancesAreKept()
    {
        // core.game's own instance is kept; a mod's (here the test assembly's) is made and built for each opening
        Assert.True(InfoBoxView.Keeps(new FlagBoxPart()));
        Assert.True(InfoBoxView.Keeps(new ProductionBoxPart()));
        Assert.False(InfoBoxView.Keeps(new ModPart()));
    }

    [Fact]
    public void AnInstanceAModExtendsIsNotKept()
    {
        var catalog = MatchKit.Available ? MatchKit.Catalog(new SimulationSource("warehouseban", new[] { typeof(Bans).Assembly })) : null;
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        world.TakeEvents();
        var s = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted);
        Assert.True(s.SelectAt(new MapPos(46, 56)));
        Assert.True(InfoBoxView.Keeps(InfoBoxes.Read(world, s.Kind, s.Target, "", 0, s)!));
        using var scope = RegistrySet.Current.OpenScope("test");
        using var used = RegistrySet.Use(scope);
        RefusalBox.Register(scope.For("warehouseban"));
        var extended = InfoBoxes.Read(world, s.Kind, s.Target, "", 0, s)!;
        Assert.NotEmpty(extended.Extensions);
        Assert.False(InfoBoxView.Keeps(extended));
    }
}
