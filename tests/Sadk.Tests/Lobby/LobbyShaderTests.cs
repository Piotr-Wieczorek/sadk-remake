using System.Numerics;
using System.Xml.Linq;
using Sadk.Formats.Lobby;
using Sadk.Presentation.Lobby;
using Xunit;

namespace Sadk.Tests.Lobby;

public class LobbyMaterialVariantTests
{
    static LobbyMaterial Material(string xml) => LobbyMaterials.Read(XDocument.Parse($"<materials>{xml}</materials>")).All[0];

    static LobbyTechnique T(string shader, string technique) => new(shader, technique);

    [Fact]
    public void The_variant_index_is_four_instanced_plus_two_without_per_pixel_light_plus_one_without_shadows()
    {
        Assert.Equal(0, LobbyMaterialVariants.VariantIndex(false, true, true));
        Assert.Equal(1, LobbyMaterialVariants.VariantIndex(false, true, false));
        Assert.Equal(2, LobbyMaterialVariants.VariantIndex(false, false, true));
        Assert.Equal(3, LobbyMaterialVariants.VariantIndex(false, false, false));
        Assert.Equal(7, LobbyMaterialVariants.VariantIndex(true, false, false));
    }

    [Fact]
    public void A_default_lod_serves_the_four_plain_variants_but_not_the_instanced_ones()
    {
        var v = LobbyMaterialVariants.Of(Material("""
            <material name="sky"><lod default="true"><pass name="std,mirror" shader="s.fx" technique="Sky"/></lod></material>
            """));
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(T("s.fx", "Sky"), v.Slot(i, LobbyPassSlot.Std)?.Normal);
            Assert.Equal(T("s.fx", "Sky"), v.Slot(i, LobbyPassSlot.Mirror)?.Normal);
            Assert.Null(v.Slot(i, LobbyPassSlot.Shadow));
        }
        for (int i = 4; i < 8; i++) Assert.Null(v.Slot(i, LobbyPassSlot.Std));
    }

    [Fact]
    public void A_default_lod_overwrites_what_an_earlier_lod_put_into_variants_one_to_three()
    {
        var v = LobbyMaterialVariants.Of(Material("""
            <material name="m">
              <lod shadow="false" pplighting="true"><pass name="std" shader="a.fx" technique="Early"/></lod>
              <lod default="true"><pass name="std" shader="a.fx" technique="Default"/></lod>
              <lod shadow="false" pplighting="false"><pass name="std" shader="a.fx" technique="Late"/></lod>
            </material>
            """));
        Assert.Equal("Default", v.Slot(1, LobbyPassSlot.Std)?.Normal?.Technique);
        Assert.Equal("Late", v.Slot(3, LobbyPassSlot.Std)?.Normal?.Technique);
    }

    [Fact]
    public void Pass_names_are_found_as_case_sensitive_substrings()
    {
        var v = LobbyMaterialVariants.Of(Material("""
            <material name="m"><lod shadow="true" pplighting="true">
              <pass name="xstdx" shader="a.fx" technique="A"/>
              <pass name="Shadow" shader="a.fx" technique="B"/>
              <pass name="mirrorshadow" shader="a.fx" technique="C"/>
            </lod></material>
            """));
        Assert.Equal("A", v.Slot(0, LobbyPassSlot.Std)?.Normal?.Technique);
        Assert.Equal("C", v.Slot(0, LobbyPassSlot.Shadow)?.Normal?.Technique);
        Assert.Equal("C", v.Slot(0, LobbyPassSlot.Mirror)?.Normal?.Technique);
    }

    [Fact]
    public void The_transparent_pair_needs_both_attributes_and_a_fading_object_without_it_is_not_drawn()
    {
        var v = LobbyMaterialVariants.Of(Material("""
            <material name="m"><lod default="true">
              <pass name="std" shader="a.fx" technique="A" transparent_shader="a.fx"/>
              <pass name="mirror" shader="a.fx" technique="B" transparent_shader="b.fx" transparent_technique="B_Opacity" alpha_sorting="TRUE"/>
            </lod></material>
            """));
        Assert.Null(v.Technique(LobbyPassSlot.Std, false, true, true, fading: true));
        Assert.Equal(T("b.fx", "B_Opacity"), v.Technique(LobbyPassSlot.Mirror, false, true, true, fading: true));
        Assert.True(v.Slot(0, LobbyPassSlot.Mirror)!.AlphaSorting);
        Assert.False(v.Slot(0, LobbyPassSlot.Std)!.AlphaSorting);
    }

    [Fact]
    public void A_technique_s_effect_is_the_file_name_without_extension_and_its_shader_lies_below_shaders_lobby()
    {
        Assert.Equal("lobby_shader", T("lobby_shader.fx", "Default").Effect);
        Assert.Equal("lobby_shader", T(@"fx_20\lobby_shader.fx", "Default").Effect);
        Assert.Equal("shaders/lobby/lobby_plants/Plants_plm.gdshader", LobbyMaterialPlan.ShaderPath(T("lobby_plants.fx", "Plants_plm")));
        Assert.Equal("shaders/lobby/lobby_shader/SoftAlpha.1.gdshader", LobbyMaterialPlan.ShaderPath(T("lobby_shader.fx", "SoftAlpha"), 1));
    }
}

/// <summary>
/// The zone-0 materials of the converted install against lobby-rendering.md §3.3.
/// </summary>
public class LobbyConvertedMaterialTests
{
    static LobbyMaterials? Load() =>
        TestPaths.Conversion() is { } c && File.Exists(Path.Combine(c, "data/lobby/config/materials.xml"))
            ? LobbyMaterials.Read(XDocument.Load(Path.Combine(c, "data/lobby/config/materials.xml"))) : null;

    static string? Std(LobbyMaterials m, string name, bool pp, bool shadows, bool instanced = false, bool fading = false) =>
        LobbyMaterialVariants.Of(m.Find(name)!).Technique(LobbyPassSlot.Std, instanced, pp, shadows, fading)?.Technique;

    [Fact]
    public void The_terrain_picks_parallax_with_per_pixel_light_and_the_receiving_technique_with_shadows()
    {
        if (Load() is not { } m) return;
        Assert.Equal("Parallax_rs", Std(m, "terrain", true, true));
        Assert.Equal("Default_rs", Std(m, "terrain", false, true));
        Assert.Equal("Parallax", Std(m, "terrain", true, false));
        Assert.Equal("Default", Std(m, "terrain", false, false));
    }

    [Fact]
    public void Tree_bark_loses_its_normal_map_and_wind_without_per_pixel_light_and_the_leaves_keep_theirs()
    {
        if (Load() is not { } m) return;
        Assert.Equal("NormalMapping_rs_anim", Std(m, "normalmap_anim", true, true));
        Assert.Equal("Default_rs", Std(m, "normalmap_anim", false, true));
        Assert.Equal("Hardalpha_anim", Std(m, "hardalpha_anim", false, false));
        Assert.Equal("SoftAlpha", Std(m, "normalmap_anim", true, true, fading: true));
    }

    [Fact]
    public void Grass_draws_instanced_at_full_opacity_and_through_the_opacity_technique_while_fading()
    {
        if (Load() is not { } m) return;
        var plan = LobbyMaterialPlan.Plan(LobbyMaterialVariants.Of(m.Find("plants_plm")!), true, true, new LobbyRenderOptions());
        Assert.Equal(
            [
                new LobbyPlannedPass(new LobbyTechnique("lobby_plants.fx", "Plants_plm_instanced"), LobbyPassMask.Main | LobbyPassMask.Mirror, LobbyFadePart.Opaque),
                new LobbyPlannedPass(new LobbyTechnique("lobby_plants.fx", "Plants_plm_Opacity"), LobbyPassMask.Main | LobbyPassMask.Mirror, LobbyFadePart.Fading),
            ], plan);
    }

    [Fact]
    public void Bushes_cast_shadows_first_in_the_chain_and_only_with_shadows_on()
    {
        if (Load() is not { } m) return;
        var table = LobbyMaterialVariants.Of(m.Find("default_plm_cs")!);
        var on = LobbyMaterialPlan.Plan(table, true, false, new LobbyRenderOptions(Shadows: true));
        Assert.Equal(new LobbyPlannedPass(new LobbyTechnique("lobby_shader.fx", "Shadow_TextureMask_instanced"), LobbyPassMask.Shadow, LobbyFadePart.All), on[0]);
        Assert.Equal(new LobbyPlannedPass(new LobbyTechnique("lobby_shader.fx", "Default_plm_instanced"), LobbyPassMask.Main | LobbyPassMask.Mirror, LobbyFadePart.All), on[1]);
        var off = LobbyMaterialPlan.Plan(table, true, false, new LobbyRenderOptions(Shadows: false));
        Assert.DoesNotContain(off, p => (p.Passes & LobbyPassMask.Shadow) != 0);
    }

    [Fact]
    public void The_water_is_not_reflected_and_the_terrain_casts_nothing()
    {
        if (Load() is not { } m) return;
        var water = LobbyMaterialPlan.Plan(LobbyMaterialVariants.Of(m.Find("water")!), false, false, new LobbyRenderOptions());
        Assert.Equal([new LobbyPlannedPass(new LobbyTechnique("lobby_water.fx", "Water"), LobbyPassMask.Main, LobbyFadePart.All)], water);
        var terrain = LobbyMaterialPlan.Plan(LobbyMaterialVariants.Of(m.Find("terrain")!), false, false, new LobbyRenderOptions());
        Assert.Equal(LobbyPassMask.Main | LobbyPassMask.Mirror, Assert.Single(terrain).Passes);
    }

    [Fact]
    public void Every_technique_of_the_ported_effects_has_its_shader_file()
    {
        if (Load() is not { } m) return;
        var repo = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repo, "Sadk.sln"))) repo = Path.GetDirectoryName(repo) ?? throw new InvalidOperationException("no Sadk.sln above the tests");
        var root = Path.Combine(repo, "src/Sadk.Presentation/assets");
        string[] ported = ["lobby_shader", "lobby_banner_shader", "lobby_parallax_shader", "lobby_plants", "lobby_terrain_shader", "lobby_sky_shader", "lobby_water"];
        var missing = new List<string>();
        foreach (var material in m.All)
            foreach (var lod in material.Lods)
                foreach (var pass in lod.Passes)
                    foreach (var t in new[] { new LobbyTechnique(pass.Shader, pass.Technique), pass.TransparentShader is { } ts && pass.TransparentTechnique is { } tt ? new LobbyTechnique(ts, tt) : null })
                        if (t is not null && ported.Contains(t.Effect) && !File.Exists(Path.Combine(root, LobbyMaterialPlan.ShaderPath(t))))
                            missing.Add(t.ToString());
        Assert.Empty(missing.Distinct());
    }
}

public class LobbyRenderMathTests
{
    static void Near(float expected, float actual, float eps = 1e-4f) =>
        Assert.True(MathF.Abs(expected - actual) < eps, $"expected {expected}, got {actual}");

    static float At(Vector4 plane, Vector3 p) => Vector4.Dot(plane, new Vector4(p, 1));

    [Fact]
    public void The_light_map_maps_the_box_s_x_and_engine_z_ranges_to_zero_to_one_ignoring_height()
    {
        // zone 0: the terrain at the origin, Godot bounds x, z -125..125
        var box = LobbyLightMapBox.FromGodotBounds(new Vector3(-125, -11, -125), new Vector3(125, 49, 125), new LobbyVector3(0, 0, 0), new LobbyQuaternion(0, 0, 0, 1));
        var (u, v) = box.Planes();
        Near(0, At(u, new Vector3(-125, 30, 0)));
        Near(1, At(u, new Vector3(125, -5, 0)));
        // engine z = -Godot z: Godot z = +125 is engine z = -125, the box's minimum
        Near(0, At(v, new Vector3(0, 0, 125)));
        Near(1, At(v, new Vector3(0, 0, -125)));
        Near(0.5f, At(v, new Vector3(17, 3, 0)));
    }

    [Fact]
    public void The_light_map_follows_the_object_s_place_and_turn()
    {
        // turned 90 degrees about y and moved: the object's local x runs along the engine's -z (Hamilton product)
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var box = new LobbyLightMapBox(new Vector3(0, 0, 0), new Vector3(10, 1, 20), new LobbyVector3(5, 0, 7), new LobbyQuaternion(q.X, q.Y, q.Z, q.W));
        var (u, v) = box.Planes();
        foreach (var local in new[] { new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(3, 0, 12) })
        {
            var engine = Vector3.Transform(local, q) + new Vector3(5, 0, 7);
            var godot = LobbyAxes.ToWorld(engine);
            Near(local.X / 10, At(u, godot));
            Near(local.Z / 20, At(v, godot));
        }
        Assert.Contains(box.WorldCorners(), c => Vector3.Distance(c, LobbyAxes.ToWorld(new Vector3(5, 0, 7))) < 1e-4f);
    }

    [Fact]
    public void Tangents_point_along_increasing_u_and_are_orthogonal_to_the_normal()
    {
        Vector3[] p = [new(0, 0, 0), new(2, 0, 0), new(0, 0, 2), new(2, 0, 2)];
        Vector3[] n = [Vector3.UnitY, Vector3.UnitY, Vector3.UnitY, Vector3.UnitY];
        Vector2[] uv = [new(0, 0), new(1, 0), new(0, 1), new(1, 1)];
        var t = LobbyTangents.Compute(p, n, uv, [0u, 2u, 1u, 1u, 2u, 3u]);
        foreach (var x in t) Assert.True(Vector3.Distance(Vector3.UnitX, x) < 1e-5f, x.ToString());
        // a tilted normal: the tangent loses its normal part
        var tilted = Vector3.Normalize(new Vector3(1, 1, 0));
        var t2 = LobbyTangents.Compute(p, [tilted, tilted, tilted, tilted], uv, [0u, 1u, 2u]);
        Near(0, Vector3.Dot(t2[0], tilted));
        Near(1, t2[0].Length());
        Assert.Equal(Vector3.Zero, t2[3]);
    }

    [Fact]
    public void The_zone_hands_the_shaders_its_gamma_space_values_and_the_inverted_shadow_intensity()
    {
        var s = LobbyZoneSettings.Read(XDocument.Parse("""
            <scene_settings><setting scene="0" light_map="lm.dds" light_map_object="Terrain" fog_start="40" fog_end="160"
              fog_color="1.0 0.99 0.81" light_dir="0.5 -1.0 0.25" shadow_light_intensity="0.40" ambient="0.45 0.37 0.50" diffuse="1.0 1.0 1.0"/></scene_settings>
            """))[0];
        var z = LobbyZoneLight.From(s, null);
        Near(0.6f, z.ShadowIntensity);
        Assert.Equal(new Vector3(0.45f, 0.37f, 0.5f), z.Ambient);
        Assert.Equal(new Vector2(40, 160), z.FogRange);
        var d = Vector3.Normalize(new Vector3(0.5f, -1, 0.25f));
        Assert.True(Vector3.Distance(new Vector3(d.X, d.Y, -d.Z), z.LightDirection) < 1e-5f);
        Assert.Equal(Vector4.Zero, z.LightMapU);
        var neutral = LobbyZoneLight.From(null, null);
        Assert.Equal(1, neutral.ShadowIntensity);
        Assert.Equal(Vector3.One, neutral.Ambient);
    }

    [Fact]
    public void The_options_come_from_the_game_s_render_settings()
    {
        var s = new Sadk.Presentation.Rendering.RenderSettings();
        Assert.Equal(new LobbyRenderOptions(true, true, true, false), LobbyRenderOptions.From(s));
        s.Shadows = false;
        s.PixelLight = false;
        s.Reflections = Sadk.Presentation.Rendering.ReflectionMode.Off;
        Assert.Equal(new LobbyRenderOptions(false, false, false, false), LobbyRenderOptions.From(s));
        s.Reflections = Sadk.Presentation.Rendering.ReflectionMode.ScreenSpace;
        Assert.True(LobbyRenderOptions.From(s).Mirror);
    }
}
