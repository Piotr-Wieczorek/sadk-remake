using System.Xml.Linq;
using Sadk.Formats.Lobby;
using Xunit;

namespace Sadk.Tests.Lobby;

public class LobbyReaderTests
{
    static XDocument Doc(string xml) => XDocument.Parse(xml);

    [Fact]
    public void World_lists_settings_and_scene_files_with_offsets_and_defaults()
    {
        var w = LobbyWorldFile.Read(Doc("""
            <world><world_settings><setting file="a_settings.xml"/></world_settings>
            <world_scenes><scene file="a.xml" scene_id_offset="0"/><scene file="b.xml" scene_id_offset="12"/><scene file="c.xml"/></world_scenes></world>
            """));
        Assert.Equal(["a_settings.xml"], w.SettingsFiles);
        Assert.Equal([new LobbySceneEntry("a.xml", 0), new LobbySceneEntry("b.xml", 12), new LobbySceneEntry("c.xml", 0)], w.Scenes);
        Assert.Equal("world1.xml", LobbyWorldFile.DefaultWorldName);
    }

    [Fact]
    public void Scene_object_position_is_mapped_to_minus_z_y_x()
    {
        var f = LobbySceneFile.Read(Doc("""<scene_file><obj name="T" type="TownHall" pos="50.5 4.25 21.75" orientation="0 0 0"/></scene_file>"""));
        var o = Assert.Single(f.Objects);
        Assert.Equal(new LobbyVector3(-21.75f, 4.25f, 50.5f), o.Position);
        Assert.Equal(new LobbyVector3(50.5f, 4.25f, 21.75f), o.RawPosition);
        Assert.Equal("townhall", o.Class);
        Assert.Equal("T", o.Name);
        Assert.Equal(new LobbyQuaternion(0, 0, 0, 1), o.Rotation);
    }

    [Fact]
    public void Scene_zone_defaults_to_zero_and_takes_the_files_offset()
    {
        var f = LobbySceneFile.Read(Doc("""<r><x name="a" type="t" pos="0 0 0" orientation="0 0 0"/><x name="b" type="t" scene="2" pos="0 0 0" orientation="0 0 0"/></r>"""), 12);
        Assert.Equal([12, 14], f.Objects.Select(o => o.Zone));
    }

    [Fact]
    public void Rotation_follows_the_euler_formula_with_the_files_x_y_z_as_a_b_c()
    {
        var q = LobbyQuaternion.FromEuler(0, 90, 0);
        Assert.Equal(0f, q.X, 5);
        Assert.Equal(MathF.Sqrt(0.5f), q.Y, 5);
        Assert.Equal(0f, q.Z, 5);
        Assert.Equal(MathF.Sqrt(0.5f), q.W, 5);
        // a = c = 45 degrees, b = 0: every component is sin45*cos45 or cos45*cos45 = 0.5
        var m = LobbyQuaternion.FromEuler(90, 0, 90);
        Assert.Equal(0.5f, m.X, 5);
        Assert.Equal(0.5f, m.Y, 5);
        Assert.Equal(0.5f, m.Z, 5);
        Assert.Equal(0.5f, m.W, 5);
    }

    [Fact]
    public void A_fourth_orientation_value_is_ignored()
    {
        var f = LobbySceneFile.Read(Doc("""<r><o name="a" type="t" pos="1 2 3" orientation="0 90 0 77"/></r>"""));
        Assert.Equal(new LobbyVector3(0, 90, 0), f.Objects[0].RawOrientationDegrees);
        Assert.Equal(LobbyQuaternion.FromEuler(0, 90, 0), f.Objects[0].Rotation);
    }

    [Fact]
    public void Sound_entries_are_emitters_with_unmapped_position_hex_id_and_no_offset()
    {
        var f = LobbySceneFile.Read(Doc("""<r><o name="Ambient_Brook" type="SOUND:63c3100c" scene="1" pos="-18.5 3 -32.5" orientation="0 0 0 "/></r>"""), 12);
        Assert.Empty(f.Objects);
        var e = Assert.Single(f.Emitters);
        Assert.Equal("ambient_brook", e.Name);
        Assert.Equal(0x63c3100cu, e.SoundId);
        Assert.Equal(new LobbyVector3(-18.5f, 3, -32.5f), e.Position);
        Assert.Equal(1, e.Zone);
    }

    [Fact]
    public void Zone_settings_normalise_the_light_direction_and_force_alpha_one()
    {
        var s = Assert.Single(LobbyZoneSettings.Read(Doc("""
            <scene_settings><setting scene="0" light_map="L.dds" light_map_object="Terrain" fog_start="40" fog_end="160"
              fog_color="1.0 0.99 0.81" light_dir="3 0 4" shadow_light_intensity="0.4" ambient="0.45 0.37 0.5" diffuse="1 1 1"/></scene_settings>
            """)));
        Assert.Equal(new LobbyVector3(0.6f, 0, 0.8f), s.LightDirection);
        Assert.Equal(1f, s.FogColor.A);
        Assert.Equal(1f, s.Ambient.A);
        Assert.Equal(0.99f, s.FogColor.G);
        Assert.Equal((40f, 160f, 0.4f), (s.FogStart, s.FogEnd, s.ShadowLightIntensity));
        Assert.Equal("Terrain", s.LightMapObject);
    }

    [Fact]
    public void Zone_settings_outside_the_32_entries_are_dropped_and_the_last_entry_of_a_zone_wins()
    {
        var list = LobbyZoneSettings.Read(Doc("""<s><setting scene="40"/><setting scene="1" fog_end="5"/><setting scene="1" fog_end="9"/></s>"""));
        Assert.Equal(2, list.Count);
        var table = LobbyZoneSettings.Table(list);
        Assert.Equal(32, table.Length);
        Assert.Equal(9f, table[1]!.FogEnd);
        Assert.Null(table[0]);
    }

    [Fact]
    public void Object_classes_read_spaced_attributes_in_order_with_typed_accessors_and_any_case_lookup()
    {
        var c = LobbyObjectClasses.Read(Doc("""
            <lobbyobj_config>
              <lobbyobj name	= "Grass1" gfxclass = "STD" controllerclass = "std">
                <gfxparm file = "Grass1.kex" mesh = "m" fadeout_start = "65" fadeout_end = "75" instancing = "true" lod_class = "Vegetation_Minor"
                   collision_mesh = "none" visible = "false" selectionValue = "101" scene = "3" />
                <controllerparm />
              </lobbyobj>
              <lobbyobj name="Plain" gfxclass="std" controllerclass="std"><gfxparm file="p.kex"/></lobbyobj>
            </lobbyobj_config>
            """));
        var g = c.Find("GRASS1")!;
        Assert.Equal("grass1", g.Name);
        Assert.Equal("std", g.GfxClass);
        Assert.Equal("file", g.GfxParameters[0].Key);
        Assert.Equal("Grass1.kex", g.File);
        Assert.Equal("m", g.Mesh);
        Assert.Equal(65f, g.FadeoutStart);
        Assert.Equal(75f, g.FadeoutEnd);
        Assert.True(g.Instancing);
        Assert.False(g.Visible);
        Assert.Equal("vegetation_minor", g.LodClass);
        Assert.Equal("none", g.CollisionMesh);
        Assert.Equal(101, g.SelectionValue);
        Assert.Equal(3, g.TargetScene);
        var p = c.Find("plain")!;
        Assert.True(p.Visible);
        Assert.False(p.Instancing);
        Assert.Null(p.CollisionMesh);
        Assert.Null(p.FadeoutStart);
        Assert.Equal(-1, p.Rank);
        Assert.Equal(1f, p.NodeHierarchyScale);
        Assert.Null(c.Find("missing"));
    }

    [Fact]
    public void Materials_split_pass_names_on_commas_and_keep_optional_attributes()
    {
        var m = LobbyMaterials.Read(Doc("""
            <materials><material name="Tree">
              <lod shadow="true" pplighting="false" instanced="true">
                <pass name="std,mirror" shader="s.fx" technique="T" alpha_sorting="false" transparent_shader="t.fx" transparent_technique="TT"/>
                <pass name="shadow" shader="s.fx" technique="Shadow"/>
              </lod>
              <lod default="true"><pass name="std" shader="s.fx" technique="D"/></lod>
            </material></materials>
            """));
        var mat = m.Find("tree")!;
        Assert.Equal(2, mat.Lods.Count);
        var lod = mat.Lods[0];
        Assert.True(lod.Shadow);
        Assert.False(lod.PerPixelLighting);
        Assert.True(lod.Instanced);
        Assert.False(lod.IsDefault);
        Assert.Equal(["std", "mirror"], lod.Passes[0].Names);
        Assert.True(lod.Passes[0].Serves("MIRROR"));
        Assert.False(lod.Passes[0].AlphaSorting!.Value);
        Assert.Equal("t.fx", lod.Passes[0].TransparentShader);
        Assert.Null(lod.Passes[1].AlphaSorting);
        Assert.Null(lod.Passes[1].TransparentShader);
        Assert.True(mat.Lods[1].IsDefault);
        Assert.Null(mat.Lods[1].Shadow);
    }

    [Fact]
    public void Loader_reads_every_file_through_the_lookup_and_reports_missing_ones()
    {
        var files = new Dictionary<string, string>
        {
            ["lobby/scene/world1.xml"] = """<world><world_settings><setting file="s.xml"/></world_settings><world_scenes><scene file="a.xml" scene_id_offset="12"/><scene file="gone.xml"/></world_scenes></world>""",
            ["lobby/scene/s.xml"] = """<s><setting scene="12" fog_end="7"/></s>""",
            ["lobby/scene/a.xml"] = """<r><o name="n" type="K" pos="1 2 3" orientation="0 0 0"/><o name="e" type="sound:1f" pos="0 0 0" orientation="0 0 0"/></r>""",
            ["lobby/config/lobbyobj.xml"] = """<c><lobbyobj name="k" gfxclass="std" controllerclass="std"/></c>""",
        };
        var d = LobbyData.Load(p => files.TryGetValue(p, out var x) ? XDocument.Parse(x) : null);
        Assert.Equal(12, Assert.Single(d.Objects).Zone);
        Assert.Equal(0x1fu, Assert.Single(d.Emitters).SoundId);
        Assert.Equal(7f, d.Zones[12]!.FogEnd);
        Assert.NotNull(d.ObjectClasses.Find("K"));
        Assert.Contains("lobby/scene/gone.xml", d.MissingFiles);
        Assert.Contains("lobby/config/materials.xml", d.MissingFiles);
    }
}

public class LobbyConvertedDataTests
{
    static LobbyData? Load() =>
        TestPaths.Conversion() is { } c && Directory.Exists(Path.Combine(c, "data/lobby/scene"))
            ? LobbyData.LoadFromDirectory(Path.Combine(c, "data")) : null;

    [Fact]
    public void The_converted_world_names_nine_scene_entries_and_loads_without_missing_files()
    {
        if (Load() is not { } d) return;
        Assert.Equal(9, d.World.Scenes.Count);
        Assert.Equal(["scene1_settings.xml"], d.World.SettingsFiles);
        Assert.Empty(d.MissingFiles);
    }

    [Fact]
    public void Scene1_holds_2026_objects_in_zone_0_with_the_known_grass_counts()
    {
        if (Load() is not { } d) return;
        var s1 = d.Scenes[d.World.Scenes.ToList().FindIndex(s => s.File == "scene1.xml")];
        Assert.Equal(2026, s1.Objects.Count);
        Assert.All(s1.Objects, o => Assert.Equal(0, o.Zone));
        Assert.Equal(573, s1.Objects.Count(o => o.Class == "grass2"));
        Assert.Equal(549, s1.Objects.Count(o => o.Class == "grass1"));
    }

    [Fact]
    public void The_town_hall_stands_at_the_mapped_position()
    {
        if (Load() is not { } d) return;
        var t = d.Objects.First(o => o.Name == "townhall" && o.Class == "townhall");
        Assert.Equal(new LobbyVector3(-21.7764f, 4.4792f, 50.7544f), t.Position);
    }

    [Fact]
    public void Ambient_sounds_give_seven_emitters_and_no_objects()
    {
        if (Load() is not { } d) return;
        var i = d.World.Scenes.ToList().FindIndex(s => s.File == "scene_ambient_sounds.xml");
        Assert.Equal(7, d.Scenes[i].Emitters.Count);
        Assert.Empty(d.Scenes[i].Objects);
        Assert.Contains(d.Scenes[i].Emitters, e => e.SoundId == 0x63c3100c && e.Zone == 0);
    }

    [Fact]
    public void Every_object_class_of_the_world_exists_in_lobbyobj()
    {
        if (Load() is not { } d) return;
        var unknown = d.Objects.Select(o => o.Class).Distinct().Where(c => d.ObjectClasses.Find(c) is null).ToList();
        Assert.Empty(unknown);
        Assert.Equal(110, d.ObjectClasses.All.Count);
    }

    [Fact]
    public void The_materials_file_holds_its_48_materials()
    {
        if (Load() is not { } d) return;
        Assert.Equal(48, d.Materials.All.Count);
        Assert.NotNull(d.Materials.Find("terrain"));
    }

    [Fact]
    public void Zone_0_settings_name_the_terrain_light_map_and_fog_40_to_160()
    {
        if (Load() is not { } d) return;
        var z = d.Zones[0]!;
        Assert.Equal("terrain_light01.dds", z.LightMap);
        Assert.Equal("Terrain", z.LightMapObject);
        Assert.Equal((40f, 160f), (z.FogStart, z.FogEnd));
        Assert.NotNull(d.Zones[12]);
        Assert.Null(d.Zones[5]);
    }
}
