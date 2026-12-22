using Core.Game.Rendering;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The engine's world renderer parts that are plain C#: the layer registry per world kind with its constraints of the order
/// (core.game's map layers among them), the per-context cache, the fog's reference distance.
/// </summary>
public sealed class WorldRendererTests
{
    sealed class Probe : IWorldLayer
    {
        public required string Name { get; init; }
        public void Show(WorldRenderer renderer) { }
        public void Clear() { }
    }

    [Fact]
    public void LayersAreRegisteredPerWorldKindInOrderAndGoWithTheirRegistration()
    {
        var kind = "test.world." + Guid.NewGuid().ToString("N");
        var other = "test.other." + Guid.NewGuid().ToString("N");
        using var late = TestRegistrar.To.Register(WorldLayers.Of(kind), "late", () => new Probe { Name = "late" }, 300);
        var early = TestRegistrar.To.Register(WorldLayers.Of(kind), "early", () => new Probe { Name = "early" }, 100);
        using var elsewhere = TestRegistrar.To.Register(WorldLayers.Of(other), "elsewhere", () => new Probe { Name = "elsewhere" }, 100);
        Assert.Equal(new[] { "early", "late" }, WorldLayers.CreateAll(kind).Select(l => l.Name));
        Assert.Equal(new[] { "elsewhere" }, WorldLayers.CreateAll(other).Select(l => l.Name));
        early.Dispose();
        Assert.Equal(new[] { "late" }, WorldLayers.CreateAll(kind).Select(l => l.Name));
        Assert.DoesNotContain(WorldLayers.Registered(kind), r => r.Name == "early");
    }

    /// <summary>
    /// core.game's map layers stand in the order of their numbers, which their constraints keep (the fog before the first layer
    /// that reads the exploration, the weather after the environment, the occlusion between the terrain and the map objects,
    /// the plots' cover before the streets, the particles before the buildings, the goods after the characters): the order every
    /// map was drawn in before the constraints, pinned.
    /// </summary>
    [Fact]
    public void TheBaseGamesMapLayersStandInTheirOrderAndKeepTheirConstraints()
    {
        using var scope = new RegistrySet("test");
        RendererMod.RegisterLayers(scope.For("core.game"));
        var r = scope.Get(MapLayers.Registry);
        Assert.Equal(new[]
        {
            ("core.game.fogofwar", 50), ("core.game.environment", 100), ("core.game.weather", 110), ("core.game.terrain", 200),
            ("core.game.occlusion", 210), ("core.game.water", 300), ("core.game.objects", 400), ("core.game.plotcover", 440),
            ("core.game.streets", 450), ("core.game.borders", 460), ("core.game.particles", 480), ("core.game.buildings", 500),
            ("core.game.characters", 600), ("core.game.items", 650), ("core.game.buildoverlay", 700),
        }, r.Entries.Select(e => (e.Name, e.Order)));
        Assert.Empty(r.Problems);
        // the numbers alone make the same order: the constraints move nothing
        Assert.Equal(r.Entries.OrderBy(e => e.Order).Select(e => e.Name), r.Entries.Select(e => e.Name));
        Assert.Equal(new[]
        {
            "core.game.fogofwar before core.game.objects", "core.game.weather after core.game.environment",
            "core.game.occlusion after core.game.terrain", "core.game.occlusion before core.game.objects",
            "core.game.plotcover before core.game.streets", "core.game.particles before core.game.buildings",
            "core.game.items after core.game.characters",
        }, r.Entries.SelectMany(e => new[] { e.After is { } a ? $"{e.Name} after {a}" : null, e.Before is { } b ? $"{e.Name} before {b}" : null })
            .OfType<string>());
    }

    /// <summary>
    /// A mod's map layer named after or before a base layer without an order of its own stands right beside it, by registration
    /// and by its class's attribute; one naming a layer nobody registers is reported and stands at its order.
    /// </summary>
    [Fact]
    public void AModsLayerNamedBesideABaseLayerStandsRightThere()
    {
        using var scope = new RegistrySet("test");
        RendererMod.RegisterLayers(scope.For("core.game"));
        scope.Register(MapLayers.Registry, "mymod.grid", () => new Probe { Name = "grid" }, "mymod", after: MapLayers.Terrain);
        new MapLayerAttribute("mymod.haze") { Before = MapLayers.Water }.Register(scope, typeof(Probe), "mymod", () => new Probe { Name = "haze" });
        scope.Register(MapLayers.Registry, "mymod.lost", () => new Probe { Name = "lost" }, "mymod", 900, after: "core.game.nothing");
        var r = scope.Get(MapLayers.Registry);
        var names = r.Entries.Select(e => e.Name).ToList();
        Assert.Equal(new[] { MapLayers.Terrain, "mymod.grid", MapLayers.Occlusion, "mymod.haze", MapLayers.Water }, names.Skip(3).Take(5));
        Assert.Equal("mymod.lost", names[^1]);
        Assert.Equal((200, 300), (r.Find("mymod.grid")!.Order, r.Find("mymod.haze")!.Order));
        Assert.Equal(new[] { "mymod.lost (mymod): after core.game.nothing, which nobody registers: it stands at its order 900" }, r.Problems);
    }

    [Fact]
    public void AContextMakesOneSharedObjectPerType()
    {
        var vfs = new VirtualFileSystem();
        var rc = new RenderContext(vfs, new AssetCache(vfs, new AssetLoaders()), new Sadk.Engine.Registry.Registry(), null);
        int made = 0;
        var a = rc.Shared(() => { made++; return new List<int> { 1 }; });
        var b = rc.Shared(() => { made++; return new List<int> { 2 }; });
        Assert.Same(a, b);
        Assert.Equal(1, made);
    }

    [Fact]
    public void TheFogFollowsTheZoomBeyondTheRenderersReferenceDistance()
    {
        Assert.Equal((10f, 20f), EnvironmentMath.Fog(10, 20, 50, FogMode.Dynamic, 100)!.Value);
        Assert.Equal((20f, 40f), EnvironmentMath.Fog(10, 20, 200, FogMode.Dynamic, 100)!.Value);
        Assert.Equal((10f, 20f), EnvironmentMath.Fog(10, 20, 200, FogMode.Fixed, 100)!.Value);
        // no reference distance: never scaled
        Assert.Equal((10f, 20f), EnvironmentMath.Fog(10, 20, 200, FogMode.Dynamic, 0)!.Value);
        Assert.Null(EnvironmentMath.Fog(10, 20, 200, FogMode.Off, 100));
    }
}
