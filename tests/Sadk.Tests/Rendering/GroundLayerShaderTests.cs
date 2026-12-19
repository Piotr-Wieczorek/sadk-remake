namespace Sadk.Tests.Rendering;

/// <summary>
/// The ground layers and what covers them (docs/remake/renderer.md §8.2): the original draws the terrain's blend layers,
/// the streets and the building plots first and without z write (CMapRenderer::Render S 006898f0), the buildings, map
/// objects and characters after them, so a building site's floor, its frame or a settler's feet are never drawn over by a
/// street or a plot. Godot draws the opaque objects first; they mark the stencil (<c>sadk/ground_cover.gdshaderinc</c>) and
/// the blended ground layers skip the marked pixels (<c>sadk/ground_layer.gdshaderinc</c>). The building plots are blended
/// on display values, as the original blends (<c>sadk/gamma_blend.gdshaderinc</c>), and lie on the terrain level drawn
/// under them (<c>terrain/drawn.gdshaderinc</c>, renderer.md §13.1).
/// </summary>
public sealed class GroundLayerShaderTests
{
    // house_shader.fx RenderHouse (z write, no blend, alpha test 127), RenderFrame (no alpha test), house_soldierflag.fx
    static readonly string[] BuildingShaders =
    {
        "shaders/buildings/house.gdshader", "shaders/buildings/house_cut.gdshader", "shaders/buildings/frame.gdshader",
        "shaders/buildings/soldierflag.gdshader",
    };

    // drawn after the ground layers in the original: map objects (opaque and alpha-tested), goods, characters, ships
    static readonly string[] OtherCovers =
    {
        "shaders/objects/doodad.gdshader", "shaders/objects/doodad_cutout.gdshader", "shaders/objects/tree_cutout.gdshader",
        "shaders/objects/wheat_cutout.gdshader", "shaders/objects/stone.gdshader", "shaders/items/item.gdshader",
        "shaders/characters/settler.gdshader", "shaders/characters/animal.gdshader", "shaders/characters/ship.gdshader",
        "shaders/characters/ship_frame.gdshader",
    };

    // StreetSet::Render (streets, door paths, crossings, buoys, sea routes) and HouseDecalRenderer::Render (the plots)
    const string Plot = "shaders/buildings/decal.gdshader";
    static readonly string[] Layers =
    {
        "shaders/streets/street.gdshader", "shaders/streets/buoy.gdshader", Plot,
    };

    // the terrain's blend layers (CLandscape::Render): every *_blend wrapper
    static IEnumerable<string> TerrainBlends() =>
        ShaderSources.SpatialShaders().Where(s => s.StartsWith("shaders/terrain/", StringComparison.Ordinal)
                                                  && s.EndsWith("_blend.gdshader", StringComparison.Ordinal));

    static IEnumerable<object[]> Cross(IEnumerable<string> shaders) =>
        shaders.SelectMany(s => ShaderSources.Renderers.Select(r => new object[] { s, r }));

    public static IEnumerable<object[]> Buildings() => Cross(BuildingShaders);
    public static IEnumerable<object[]> Covers() => Cross(BuildingShaders.Concat(OtherCovers));
    public static IEnumerable<object[]> GroundLayers() => Cross(Layers.Concat(TerrainBlends()));
    public static IEnumerable<object[]> AllSpatial() => Cross(ShaderSources.SpatialShaders());

    static bool Blends(HashSet<string> modes) => modes.Any(m => m.StartsWith("blend_", StringComparison.Ordinal));

    [Fact]
    public void TheTerrainHasBlendLayers() => Assert.NotEmpty(TerrainBlends());

    [Theory]
    [MemberData(nameof(Buildings))]
    public void BuildingsAndSitesAreOpaque(string shader, string renderer)
    {
        var text = ShaderSources.For(shader, renderer);
        var modes = ShaderSources.RenderModes(text);
        Assert.False(Blends(modes), $"{shader} blends");
        Assert.DoesNotContain("depth_draw_never", modes);
        Assert.DoesNotContain("depth_prepass_alpha", modes);
        Assert.DoesNotContain("alpha_to_coverage", modes);
        Assert.DoesNotContain("hint_screen_texture", text);
        // the house's alpha test (ATEST127) is an alpha scissor in the opaque pass, never transparency
        if (text.Contains("ALPHA =", StringComparison.Ordinal))
            Assert.Contains("ALPHA_SCISSOR_THRESHOLD", text);
    }

    [Theory]
    [MemberData(nameof(Covers))]
    public void WhatTheOriginalDrawsAfterTheGroundCoversIt(string shader, string renderer)
    {
        var stencil = Assert.Single(ShaderSources.StencilModes(ShaderSources.For(shader, renderer)));
        Assert.Equal(new[] { "write", "compare_always", "1" }, stencil);
    }

    [Theory]
    [MemberData(nameof(GroundLayers))]
    public void GroundLayersBlendAndLeaveCoveredPixels(string shader, string renderer)
    {
        var text = ShaderSources.For(shader, renderer);
        Assert.True(Blends(ShaderSources.RenderModes(text)), $"{shader} does not blend");
        var stencil = Assert.Single(ShaderSources.StencilModes(text));
        Assert.Equal(new[] { "read", "compare_not_equal", "1" }, stencil);
    }

    /// <summary>
    /// A plot writes no depth (house_decal.fx: STATES_ZENABLE_NOZWRITE_ABLEND_NOATEST), blends as the original blends, and
    /// its vertices are put on the terrain level drawn under them, with the faithful stitch of the block's sides, and pulled
    /// toward the eye, on every renderer.
    /// </summary>
    [Theory]
    [MemberData(nameof(Renderers))]
    public void APlotLiesOnTheDrawnTerrainAndBlendsAsTheOriginal(string renderer)
    {
        var text = ShaderSources.For(Plot, renderer);
        var modes = ShaderSources.RenderModes(text);
        Assert.Contains("depth_draw_never", modes);
        Assert.Contains(renderer == "compatibility" ? "blend_mix" : "blend_premul_alpha", modes);
        Assert.Contains("sadk_drawn_ground(", text);
        // the stitched sides of the block's texel move the level's odd edge vertices (GroundLevels.FaithfulStitches)
        Assert.Contains("tg_stitched_height(", text);
        Assert.Contains("sadk_pulled_position(", text);
        Assert.Contains("sadk_blend_light(", text);
    }

    public static IEnumerable<object[]> Renderers() => ShaderSources.Renderers.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(AllSpatial))]
    public void OnlyOpaquePassesWriteAndOnlyBlendedPassesRead(string shader, string renderer)
    {
        var text = ShaderSources.For(shader, renderer);
        var modes = ShaderSources.RenderModes(text);
        foreach (var s in ShaderSources.StencilModes(text))
        {
            if (s.Contains("write"))
            {
                // Godot draws a blended pass after the ground layers it could hide, so only the opaque pass may mark
                Assert.False(Blends(modes), $"{shader} ({renderer}) marks the stencil but blends");
                if (text.Contains("ALPHA =", StringComparison.Ordinal)) Assert.Contains("ALPHA_SCISSOR_THRESHOLD", text);
            }
            // Godot reads the stencil only in the transparent pass
            if (s.Contains("read")) Assert.True(Blends(modes), $"{shader} ({renderer}) reads the stencil but is opaque");
        }
    }

    // sadk_blend_light of shaders/sadk/gamma_blend.gdshaderinc (Forward+), per channel in float
    static float Encode(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c < 0.0031308f ? 12.92f * c : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    static float Decode(float c) => c < 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    static (float[] S, float A) Blend(float[] src, float alpha, float[] dst)
    {
        var t = new float[3];
        var g = new float[3];
        float k = 1;
        for (int i = 0; i < 3; i++)
        {
            float b = Encode(dst[i]);
            g[i] = alpha * Encode(src[i]) + (1 - alpha) * b;
            t[i] = Decode(g[i]);
            k = MathF.Min(k, (1 - alpha) * MathF.Pow(g[i] / MathF.Max(b, 1e-4f), 1.2f));
        }
        k = Math.Clamp(k, 0f, 1f);
        for (int i = 0; i < 3; i++) k = MathF.Min(k, t[i] / MathF.Max(dst[i], 1e-6f));
        return (t.Select((v, i) => MathF.Max(v - k * dst[i], 0f)).ToArray(), 1 - k);
    }

    [Fact]
    public void TheEmulatedBlendGivesTheOriginalsResultOverTheCopiedGround()
    {
        var rng = new Random(7);
        float Next() => (float)rng.NextDouble();
        for (int n = 0; n < 20000; n++)
        {
            var src = new[] { Next(), Next(), Next() };
            var dst = new[] { Next(), Next(), Next() };
            float a = n % 10 == 0 ? (n % 20 == 0 ? 0f : 1f) : Next();
            var (s, alpha) = Blend(src, a, dst);
            Assert.InRange(alpha, 0f, 1f);
            for (int i = 0; i < 3; i++)
            {
                Assert.True(s[i] >= 0, "a premultiplied colour below 0");
                // what Godot stores: S + (1 - A) dst; shown encoded it is the original's blend of the encoded values
                float shown = Encode(s[i] + (1 - alpha) * dst[i]);
                float original = a * Encode(src[i]) + (1 - a) * Encode(dst[i]);
                Assert.True(MathF.Abs(shown - original) < 1e-4f, $"channel {i}: {shown} for the original's {original}");
            }
        }
    }

    [Fact]
    public void LinearBlendingShowsMoreGroundThroughADarkPlot()
    {
        // the fault the emulation removes: a plot's border strip (alpha about 0.45) of a dark texel over bright ground,
        // blended in linear light, comes out much lighter than the original's blend of display values
        float src = Decode(40 / 255f), dst = Decode(180 / 255f), a = 0.45f;
        float linear = Encode(a * src + (1 - a) * dst) * 255;
        float original = (a * 40 + (1 - a) * 180);
        Assert.InRange(original, 116f, 118f);
        Assert.True(linear - original > 15, $"linear {linear} vs original {original}");
        var (s, alpha) = Blend(new[] { src, src, src }, a, new[] { dst, dst, dst });
        Assert.InRange(Encode(s[0] + (1 - alpha) * dst) * 255, original - 0.05f, original + 0.05f);
    }
}
