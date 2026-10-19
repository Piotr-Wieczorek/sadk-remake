using Godot;
using Sadk.Presentation.Rendering;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The shadow mask of <c>Scene::ApplyShadowQuality</c> S 0067f420 and its bits as <c>CMapRenderer::RenderWithExternalEffect</c>
/// S 006884a0 reads them: which map parts cast at each level of the shadow slider (<c>round(setting × 6)</c>, S 0067f6b0).
/// </summary>
public sealed class ShadowCastersTests
{
    [Fact]
    public void EachLevelCastsTheOriginalsParts()
    {
        // levels 0, 1: none; 2: the buildings (8); 3, 4: the buildings and the map objects (0xC); 5, 6: everything (0x3FF)
        var expected = new (int Level, bool Landscape, bool Buoys, bool Objects, bool Buildings, bool Borders)[]
        {
            (0, false, false, false, false, false), (1, false, false, false, false, false), (2, false, false, false, true, false),
            (3, false, false, true, true, false), (4, false, false, true, true, false), (5, true, true, true, true, true),
            (6, true, true, true, true, true),
        };
        foreach (var e in expected)
        {
            int l = e.Level;
            Assert.Equal(e, (l, ShadowCasters.Casts(l, ShadowCasters.Landscape), ShadowCasters.Casts(l, ShadowCasters.Buoys),
                ShadowCasters.Casts(l, ShadowCasters.Objects), ShadowCasters.Casts(l, ShadowCasters.Buildings),
                ShadowCasters.Casts(l, ShadowCasters.Borders)));
        }
        Assert.Equal(GeometryInstance3D.ShadowCastingSetting.Off, ShadowCasters.CastSetting(2, ShadowCasters.Objects));
        Assert.Equal(GeometryInstance3D.ShadowCastingSetting.On, ShadowCasters.CastSetting(2, ShadowCasters.Buildings));
    }
}
