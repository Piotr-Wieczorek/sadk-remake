using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The name-keyed registry of overridable entries (<see cref="NamedRegistry{T}"/>): the latest registration of a name wins,
/// and disposing one gives back exactly what it covered, in whatever order the registrations go.
/// </summary>
public sealed class NamedRegistryTests
{
    [Fact]
    public void AnOverrideGivesTheEntryBackInAnyOrder()
    {
        var r = new NamedRegistry<string>();
        var base_ = r.Register("settler", "base");
        var modA = r.Register("settler", "a");
        var modB = r.Register("settler", "b");
        using var other = r.Register("ox", "ox");
        Assert.True(r.TryGet("settler", out var v) && v == "b");
        modA.Dispose();                                     // a covered registration goes: the top stays
        Assert.True(r.TryGet("settler", out v) && v == "b");
        modB.Dispose();
        Assert.True(r.TryGet("settler", out v) && v == "base");
        modB.Dispose();                                     // twice does nothing
        Assert.Equal(new[] { ("ox", "ox"), ("settler", "base") }, r.Entries);
        base_.Dispose();
        Assert.False(r.Contains("settler"));
        Assert.Equal(new[] { "ox" }, r.Names);
    }

    [Fact]
    public void AWorldLayerRegisteredUnderATakenNameReplacesItUntilDisposed()
    {
        var kind = "test.world." + Guid.NewGuid().ToString("N");
        using var terrain = WorldLayers.Register(kind, "terrain", 200, () => new Probe { Name = "base terrain" });
        using var water = WorldLayers.Register(kind, "water", 300, () => new Probe { Name = "water" });
        var replaced = WorldLayers.Register(kind, "terrain", 250, () => new Probe { Name = "mod terrain" });
        Assert.Equal(new[] { "mod terrain", "water" }, WorldLayers.CreateAll(kind).Select(l => l.Name));
        replaced.Dispose();
        Assert.Equal(new[] { "base terrain", "water" }, WorldLayers.CreateAll(kind).Select(l => l.Name));
        Assert.Contains(WorldLayers.Registered, l => l == (kind, "terrain", 200));
    }

    [Fact]
    public void ARichTipProviderReplacedByAModIsBackWhenTheModGoes()
    {
        var kind = "test.tip." + Guid.NewGuid().ToString("N");
        var made = new List<string>();
        using var base_ = Core.Game.Rendering.Panels.UiTips.RegisterProvider(kind, (_, _) => { made.Add("base"); return null; });
        var mod = Core.Game.Rendering.Panels.UiTips.RegisterProvider(kind, (_, _) => { made.Add("mod"); return null; });
        Core.Game.Rendering.Panels.UiTips.Make(kind, null!, null);
        mod.Dispose();
        Core.Game.Rendering.Panels.UiTips.Make(kind, null!, null);
        Assert.Equal(new[] { "mod", "base" }, made);
        base_.Dispose();
        Assert.False(Core.Game.Rendering.Panels.UiTips.HasProvider(kind));
    }

    sealed class Probe : IWorldLayer
    {
        public required string Name { get; init; }
        public void Show(WorldRenderer renderer) { }
        public void Clear() { }
    }
}
