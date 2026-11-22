using System.Numerics;
using System.Xml.Linq;
using Sadk.Formats.Lobby;
using Sadk.Presentation.Lobby;
using Xunit;

namespace Sadk.Tests.Lobby;

public class LobbyAxesTests
{
    static void Near(Vector3 expected, Vector3 actual, float eps = 1e-4f)
    {
        Assert.True(Vector3.Distance(expected, actual) < eps, $"expected {expected}, got {actual}");
    }

    [Fact]
    public void A_scene_position_lands_at_minus_z_y_minus_x_in_godots_axes()
    {
        var f = LobbySceneFile.Read(XDocument.Parse("""<s><obj name="a" type="t" pos="50.5 4.25 21.75" orientation="0 0 0"/></s>"""));
        var (position, _) = LobbyAxes.Placement(f.Objects[0]);
        Near(new Vector3(-21.75f, 4.25f, -50.5f), position);
    }

    [Fact]
    public void Engine_to_godot_negates_only_z()
    {
        Near(new Vector3(1, 2, -3), LobbyAxes.ToWorld(new Vector3(1, 2, 3)));
        Near(new Vector3(1, 2, -3), LobbyAxes.ToWorld(new LobbyVector3(1, 2, 3)));
    }

    [Theory]
    [InlineData(0, 90, 0)]
    [InlineData(-4.55927f, -84.173f, 2.97835f)]
    [InlineData(30, 200, -75)]
    public void A_rotation_in_godots_axes_is_the_engine_rotation_seen_through_the_z_flip(float x, float y, float z)
    {
        var q = LobbyQuaternion.FromEuler(x, y, z);
        var godot = LobbyAxes.ToWorld(q);
        foreach (var v in new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1), new Vector3(0.3f, -0.5f, 0.8f) })
        {
            var viaEngine = LobbyAxes.ToWorld(LobbyAxes.RotateEngine(q, LobbyAxes.ToWorld(v)));
            Near(viaEngine, Vector3.Transform(v, godot));
        }
    }

    [Fact]
    public void A_quarter_turn_about_y_takes_the_engines_forward_to_the_engines_right()
    {
        var q = LobbyQuaternion.FromEuler(0, 90, 0);
        Near(new Vector3(1, 0, 0), LobbyAxes.RotateEngine(q, new Vector3(0, 0, 1)));
        // in Godot's axes the engine's forward is -z and its right is +x
        Near(new Vector3(1, 0, 0), Vector3.Transform(new Vector3(0, 0, -1), LobbyAxes.ToWorld(q)));
    }

    [Fact]
    public void A_rotation_in_godots_axes_stays_a_unit_quaternion()
    {
        var q = LobbyAxes.ToWorld(LobbyQuaternion.FromEuler(12, 34, 56));
        Assert.Equal(1f, q.Length(), 4);
    }
}

public class LobbyCameraMathTests
{
    [Fact]
    public void The_presets_are_the_exes_three_constants()
    {
        Assert.Equal(3, LobbyCameraMath.Presets.Count);
        Assert.Equal(new Vector3(-24.69f, 2.3523f, -55.851f).X, LobbyCameraMath.Presets[0].Target.X, 4);
        Assert.Equal(2.3523f, LobbyCameraMath.Presets[0].Target.Y, 4);
        Assert.Equal(-55.851f, LobbyCameraMath.Presets[0].Target.Z, 3);
        Assert.Equal(-6.0763054f, LobbyCameraMath.Presets[0].BaseYaw);
        Assert.Equal(-0.14322917f, LobbyCameraMath.Presets[2].Pitch);
        Assert.Equal(8.8378f, LobbyCameraMath.Presets[2].Target.Z, 3);
    }

    [Fact]
    public void The_lens_is_72_degrees_with_planes_at_a_tenth_and_500()
    {
        Assert.Equal(72f, LobbyCameraMath.FovDegrees);
        Assert.Equal(0.1f, LobbyCameraMath.Near);
        Assert.Equal(500f, LobbyCameraMath.Far);
        Assert.Equal(0.1f, LobbyCameraMath.Distance);
    }

    [Fact]
    public void The_table_fog_runs_on_the_depth_buffers_z_so_the_zones_ranges_never_begin()
    {
        Assert.Equal(0.1f, LobbyCameraMath.FogDepth(0)!.Value, 5);
        // z = 0.999 lies about 83 units out with near 0.1 and far 500
        Assert.Equal(83.3f, LobbyCameraMath.FogDepth(0.999f)!.Value, 0);
        Assert.Null(LobbyCameraMath.FogDepth(40));    // zone 0: fog_start 40
        Assert.Null(LobbyCameraMath.FogDepth(10));    // zones 1 to 12: fog_start 10
        Assert.Null(LobbyCameraMath.FogDepth(1.001f));
    }

    [Fact]
    public void At_time_zero_the_yaw_is_the_base_yaw()
    {
        for (int i = 0; i < 3; i++)
            Assert.Equal(LobbyCameraMath.Presets[i].BaseYaw, LobbyCameraMath.Yaw(LobbyCameraMath.Presets[i], 0));
    }

    [Fact]
    public void The_sway_reaches_a_sixth_of_a_radian_at_a_quarter_of_its_period()
    {
        var p = LobbyCameraMath.Presets[1];
        double quarter = Math.PI / 2 * 28;
        Assert.Equal(p.BaseYaw + 1f / 6f, LobbyCameraMath.Yaw(p, quarter), 5);
        Assert.Equal(p.BaseYaw - 1f / 6f, LobbyCameraMath.Yaw(p, 3 * quarter), 5);
    }

    [Fact]
    public void The_sway_repeats_every_two_pi_times_28_seconds()
    {
        var p = LobbyCameraMath.Presets[0];
        double period = 2 * Math.PI * 28;
        Assert.Equal(LobbyCameraMath.Yaw(p, 12.5), LobbyCameraMath.Yaw(p, 12.5 + period), 4);
    }

    [Fact]
    public void The_sway_never_leaves_a_sixth_of_a_radian_around_the_base_yaw()
    {
        var p = LobbyCameraMath.Presets[2];
        for (double t = 0; t < 400; t += 3.7)
            Assert.InRange(LobbyCameraMath.Yaw(p, t) - p.BaseYaw, -1f / 6f - 1e-6f, 1f / 6f + 1e-6f);
    }

    [Fact]
    public void The_eye_is_a_tenth_behind_the_target_on_the_line_of_sight()
    {
        for (int i = 0; i < 3; i++)
        {
            var pose = LobbyCameraMath.Pose(i, 0);
            Assert.Equal(0.1f, Vector3.Distance(pose.Eye, pose.Target), 4);
            Assert.Equal(1f, pose.Forward.Length(), 4);
            var back = Vector3.Normalize(pose.Eye - pose.Target);
            Assert.True(Vector3.Distance(back, -pose.Forward) < 1e-3f);
        }
    }

    [Fact]
    public void The_view_direction_follows_yaw_and_pitch_in_the_engines_axes_and_is_flipped_for_godot()
    {
        // yaw a quarter turn, no pitch: the engine looks along +x; Godot's x is the same
        var pose = LobbyCameraMath.Pose(new Vector3(10, 2, 20), 0f, MathF.PI / 2, 5f);
        Assert.True(Vector3.Distance(new Vector3(1, 0, 0), pose.Forward) < 1e-4f);
        // yaw zero looks along the engine's +z, which is Godot's -z; the eye is 5 behind the target
        pose = LobbyCameraMath.Pose(new Vector3(10, 2, 20), 0f, 0f, 5f);
        Assert.True(Vector3.Distance(new Vector3(0, 0, -1), pose.Forward) < 1e-4f);
        Assert.True(Vector3.Distance(new Vector3(10, 2, -15), pose.Eye) < 1e-4f);
    }

    [Fact]
    public void A_positive_pitch_looks_down()
    {
        var pose = LobbyCameraMath.Pose(new Vector3(0, 0, 0), 0.5f, 0f);
        Assert.True(pose.Forward.Y < 0);
        Assert.Equal(-MathF.Sin(0.5f), pose.Forward.Y, 4);
    }

    [Fact]
    public void An_unknown_preset_is_preset_zero()
    {
        Assert.Equal(LobbyCameraMath.Pose(0, 5), LobbyCameraMath.Pose(7, 5));
        Assert.Equal(LobbyCameraMath.Pose(0, 5), LobbyCameraMath.Pose(-1, 5));
    }
}

public class LobbyObjectRulesTests
{
    static LobbyObjectClasses Classes(string body) => LobbyObjectClasses.Read(XDocument.Parse($"<objs>{body}</objs>"));

    static LobbyObjectClass One(string gfxclass, string attributes) =>
        Classes($"""<lobbyobj name="x" gfxclass="{gfxclass}" controllerclass="std"><gfxparm {attributes}/></lobbyobj>""").Find("x")!;

    [Fact]
    public void A_class_names_its_file_and_mesh()
    {
        Assert.Equal(("taverne03.kex", "inside"), LobbyObjectRules.Model(One("std", """file="taverne03.kex" mesh="inside" """)));
    }

    [Fact]
    public void A_class_without_a_mesh_takes_the_whole_file()
    {
        Assert.Equal(("ground.kex", null), LobbyObjectRules.Model(One("std", """file="ground.kex" """)));
    }

    [Fact]
    public void A_class_without_a_file_has_no_model()
    {
        Assert.Null(LobbyObjectRules.Model(One("avatar", "")));
    }

    [Fact]
    public void Only_visible_static_meshes_with_a_file_are_drawn()
    {
        Assert.True(LobbyObjectRules.IsDrawn(One("std", """file="a.kex" """)));
        Assert.True(LobbyObjectRules.IsDrawn(One("skydome", """file="sky.kex" mesh="Sphere01" """)));
        Assert.False(LobbyObjectRules.IsDrawn(One("std", """file="a.kex" visible="false" """)));
        Assert.False(LobbyObjectRules.IsDrawn(One("avatar", """file="a.kex" """)));
        Assert.False(LobbyObjectRules.IsDrawn(One("std", "")));
    }

    [Theory]
    [InlineData("building_major", LobbyRenderCategory.BuildingMajor)]
    [InlineData("building_minor", LobbyRenderCategory.BuildingMinor)]
    [InlineData("vegetation_major", LobbyRenderCategory.VegetationMajor)]
    [InlineData("vegetation_minor", LobbyRenderCategory.VegetationMinor)]
    [InlineData("terrain", LobbyRenderCategory.Terrain)]
    [InlineData("character", LobbyRenderCategory.Character)]
    [InlineData("something_else", LobbyRenderCategory.Default)]
    public void The_lod_class_picks_the_render_mask_category(string lodClass, LobbyRenderCategory expected)
    {
        Assert.Equal(expected, LobbyObjectRules.Category(One("std", $"""file="a.kex" lod_class="{lodClass}" """)));
    }

    [Fact]
    public void A_class_without_a_lod_class_is_in_the_default_category_and_the_bits_are_the_exes()
    {
        Assert.Equal(LobbyRenderCategory.Default, LobbyObjectRules.Category(One("std", """file="a.kex" """)));
        Assert.Equal(8, (int)LobbyRenderCategory.BuildingMajor);
        Assert.Equal(0x10, (int)LobbyRenderCategory.BuildingMinor);
        Assert.Equal(0x20, (int)LobbyRenderCategory.VegetationMajor);
        Assert.Equal(0x40, (int)LobbyRenderCategory.VegetationMinor);
        Assert.Equal(2, (int)LobbyRenderCategory.Terrain);
        Assert.Equal(4, (int)LobbyRenderCategory.Character);
    }

    [Fact]
    public void Object_details_turn_the_minor_categories_off_from_the_bottom()
    {
        var low = LobbyObjectRules.CategoriesAtDetails(0);
        var medium = LobbyObjectRules.CategoriesAtDetails(1);
        var high = LobbyObjectRules.CategoriesAtDetails(2);
        Assert.False(low.HasFlag(LobbyRenderCategory.VegetationMinor));
        Assert.False(low.HasFlag(LobbyRenderCategory.BuildingMinor));
        Assert.True(low.HasFlag(LobbyRenderCategory.VegetationMajor | LobbyRenderCategory.BuildingMajor | LobbyRenderCategory.Terrain));
        Assert.True(medium.HasFlag(LobbyRenderCategory.VegetationMinor));
        Assert.False(medium.HasFlag(LobbyRenderCategory.BuildingMinor));
        Assert.Equal(LobbyRenderCategory.All, high);
        Assert.Equal(low, LobbyObjectRules.CategoriesAtDetails(-3));
        Assert.Equal(high, LobbyObjectRules.CategoriesAtDetails(9));
    }

    [Fact]
    public void A_fade_runs_from_the_start_to_the_end_and_becomes_a_visibility_range_with_a_margin()
    {
        var c = One("std", """file="g.kex" fadeout_start="65" fadeout_end="75" """);
        var fade = LobbyObjectRules.Fade(c);
        Assert.Equal(new LobbyFade(65, 75), fade);
        Assert.Equal(new LobbyVisibilityRange(0, 75, 10), LobbyObjectRules.VisibilityRange(fade!.Value));
    }

    [Fact]
    public void A_class_without_an_end_has_no_fade_and_one_without_a_start_cuts_at_its_end()
    {
        Assert.Null(LobbyObjectRules.Fade(One("std", """file="g.kex" """)));
        Assert.Null(LobbyObjectRules.Fade(One("std", """file="g.kex" fadeout_start="5" """)));
        var cut = LobbyObjectRules.Fade(One("std", """file="g.kex" fadeout_end="40" """));
        Assert.Equal(new LobbyFade(40, 40), cut);
        Assert.Equal(0f, LobbyObjectRules.VisibilityRange(cut!.Value).Margin);
    }

    [Fact]
    public void Ranked_objects_draw_after_the_opaque_ones_in_rank_order_through_negative_priorities()
    {
        var ranks = new LobbyRanks(Classes("""
            <lobbyobj name="dome" gfxclass="skydome"><gfxparm file="s.kex"/></lobbyobj>
            <lobbyobj name="high" gfxclass="skydome"><gfxparm file="s.kex" rank="16777216"/></lobbyobj>
            <lobbyobj name="low" gfxclass="skydome"><gfxparm file="s.kex" rank="16777217"/></lobbyobj>
            <lobbyobj name="water" gfxclass="std"><gfxparm file="w.kex" rank="16777218"/></lobbyobj>
            """).All);
        Assert.Equal(0, ranks.Priority(-1));
        Assert.Equal(-3, ranks.Priority(16777216));
        Assert.Equal(-2, ranks.Priority(16777217));
        Assert.Equal(-1, ranks.Priority(16777218));
        Assert.Equal(0, ranks.Priority(5));
    }
}

public class LobbyConvertedWorldTests
{
    [Fact]
    public void Every_drawn_object_of_the_converted_world_has_a_class_and_a_converted_model_by_bare_name()
    {
        if (TestPaths.Conversion() is not { } c || !Directory.Exists(Path.Combine(c, "data/lobby/scene"))) return;
        var data = LobbyData.LoadFromDirectory(Path.Combine(c, "data"));
        var models = Directory.EnumerateFiles(Path.Combine(c, "data/lobby"), "*.glb", SearchOption.AllDirectories)
            .Select(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant()).ToHashSet();
        foreach (var o in data.Objects)
        {
            var cls = data.ObjectClasses.Find(o.Class);
            Assert.True(cls is not null, $"{o.Name}: class {o.Class}");
            if (!LobbyObjectRules.IsDrawn(cls!) || LobbyObjectRules.Model(cls!) is not { } m) continue;
            Assert.True(models.Contains(Path.GetFileNameWithoutExtension(m.File).ToLowerInvariant()), $"{cls!.Name}: model {m.File}");
        }
    }

    [Fact]
    public void The_converted_instanced_classes_are_the_vegetation_the_object_details_option_removes()
    {
        if (TestPaths.Conversion() is not { } c || !Directory.Exists(Path.Combine(c, "data/lobby/scene"))) return;
        var data = LobbyData.LoadFromDirectory(Path.Combine(c, "data"));
        var grass = data.ObjectClasses.Find("grass1")!;
        Assert.True(grass.Instancing);
        Assert.Equal(new LobbyFade(65, 75), LobbyObjectRules.Fade(grass));
        Assert.Equal(LobbyRenderCategory.VegetationMinor, LobbyObjectRules.Category(grass));
        Assert.False(LobbyObjectRules.CategoriesAtDetails(0).HasFlag(LobbyObjectRules.Category(grass)));
    }
}
