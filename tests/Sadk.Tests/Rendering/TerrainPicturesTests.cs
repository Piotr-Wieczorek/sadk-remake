using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Sadk.Engine.Content;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Rendering;

/// <summary>
/// What keeps a pattern new to the map from making a picture array again in the middle of play (docs/remake/renderer.md
/// §10.6 "Pictures"): the patterns loaded ahead and the arrays' free layers.
/// </summary>
public sealed class TerrainPicturesTests
{
    [Fact]
    public void AnArrayHasAsManyFreeLayersAsAMegabyteHoldsOneToFour()
    {
        Assert.Equal(4, TerrainLayer.PictureSpareLayers(1));
        // 256 x 256 RGBA8 with mipmaps: three fit, 512 x 512: one
        Assert.Equal(3, TerrainLayer.PictureSpareLayers(349_524));
        Assert.Equal(1, TerrainLayer.PictureSpareLayers(1_398_100));
        Assert.Equal(4, TerrainLayer.PictureSpareLayers(TerrainLayer.PictureSpareBytes / 4));
        Assert.Equal(1, TerrainLayer.PictureSpareLayers(TerrainLayer.PictureSpareBytes));
        // 1024 x 1024 RGBA8 with mipmaps: one layer all the same
        Assert.Equal(1, TerrainLayer.PictureSpareLayers(5_592_404));
        Assert.Equal(4, TerrainLayer.PictureSpareLayers(0));
    }

    [Fact]
    public void ThePatternsTheDepositsSowAreLoadedAhead()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var later = MapData.LaterPatterns(registry);
        Assert.NotEmpty(later);
        Assert.Equal(later.Count, later.Distinct().Count());
        foreach (int id in later)
            Assert.True(registry.TryGetById(BaseKinds.Pattern, id, out var e) && e.Definition is PatternDef, $"pattern {id:x8} is not in the registry");
        // every deposit type's underground patterns are among them
        foreach (var e in registry.Entries(BaseKinds.Deposit))
            if (e.Definition is DepositDef d)
                foreach (var r in d.UndergroundPatterns)
                    if (r.Entry?.Id is { } id) Assert.Contains(id, later);
    }
}
