using Sadk.Engine.Assets;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The engine's world renderer parts that are plain C#: the layer registry per world kind, the per-context cache, the fog's
/// reference distance.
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
