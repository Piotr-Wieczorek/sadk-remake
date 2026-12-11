using System.IO.Compression;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.MapEditor;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Edit, Environment and Edit, Water shader (docs/remake/map-editor.md §3.3, §3 Edit): the environment file's remake elements
/// (partial zones, the smooth blend) and what the Original format keeps of them, the environment's steps of the history (undone
/// to the byte, merged while one value is dragged), the zones' API for Mirror and Resize, the environment file Save writes, and
/// the map's water preset through set-up mode.
/// </summary>
public sealed class EnvironmentTests
{
    static EnvData Env(float v) => new()
    {
        Skydome = 2, Heading = 55, Elevation = 50,
        Background = [v, v, 1], Ambient = [v, 0.5f, v], LightColor = [0.9375f, v, 0.781f], ShadowIntensity = 0.9f, Fog = [100, 200],
    };

    static EnvData WithZones()
    {
        var env = Env(0.2f);
        env.Spheres.Add(new EnvSphere(-200, 150, 100, 200, Env(0.6f)));
        var fog = Env(0.1f);
        fog.Sets = EnvFields.Fog | EnvFields.Background;
        env.Spheres.Add(new EnvSphere(300, -50.5f, 40, 90, fog, EnvBlend.Smooth));
        return env;
    }

    static string Text(EnvData e) => e.ToXml().ToString();

    [Fact]
    public void PartialAndSmoothZonesSurviveTheFile()
    {
        var env = WithZones();
        var xml = env.ToXml();
        var zone = xml.Elements("Sphere").Last();
        Assert.Equal("smooth", (string?)zone.Attribute("blend"));
        Assert.Equal(["background", "fog"], zone.Element("Values")!.Attributes().Select(a => a.Name.LocalName));
        var back = EnvData.FromXml(xml);
        Assert.Equal(Text(env), Text(back));
        Assert.Equal(EnvFields.Fog | EnvFields.Background, back.Spheres[1].Env.Sets);
        Assert.Equal(EnvBlend.Smooth, back.Spheres[1].Blend);
        Assert.True(back.HasRemakeParts);
    }

    [Fact]
    public void AFileWithoutTheRemakesPartsIsWrittenAsBefore()
    {
        var env = Env(0.3f);
        env.Spheres.Add(new EnvSphere(1, 2, 3, 4, Env(0.4f)));
        var xml = env.ToXml();
        Assert.False(env.HasRemakeParts);
        Assert.Null(xml.Element("Sphere")!.Attribute("blend"));
        Assert.Equal(5, xml.Element("Sphere")!.Element("Values")!.Attributes().Count());
    }

    [Fact]
    public void TheOriginalFormatFillsAPartialZoneFromTheMap()
    {
        var env = WithZones();
        var original = env.AsOriginal();
        Assert.False(original.HasRemakeParts);
        var zone = original.Spheres[1];
        Assert.Equal(EnvBlend.Linear, zone.Blend);
        Assert.Equal(env.Ambient, zone.Env.Ambient);                    // not named: the map's
        Assert.Equal(env.Spheres[1].Env.Fog, zone.Env.Fog);             // named: the zone's own
        Assert.Equal(EnvDataBin.Write(original), EnvDataBin.Write(env));
        // the package of an Original-format map keeps what the .bin holds
        var kept = Core.MapEditor.OriginalFiles.Environment(EnvironmentState.Xml(env.ToXml()));
        Assert.Equal(EnvironmentState.Xml(original.ToXml()), kept);
    }

    [Fact]
    public void AChangeIsOneStepUndoneToTheByte()
    {
        var history = new EditHistory(null!);
        var state = new EnvironmentState(history, WithZones(), own: true);
        var before = state.FileBytes();
        int changed = 0;
        state.Changed += () => changed++;
        Assert.True(state.Change("fog", e => e.Spheres[0].Env.Fog = [10, 20]));
        Assert.False(state.Change("nothing", _ => { }));
        Assert.Equal(1, changed);
        Assert.NotEqual(before, state.FileBytes());
        history.UndoEntry();
        Assert.Equal(before, state.FileBytes());
        history.RedoEntry();
        Assert.Equal([10f, 20f], state.Env.Spheres[0].Env.Fog);
    }

    [Fact]
    public void ChangesOfOneValueInARowAreOneStep()
    {
        var history = new EditHistory(null!);
        long now = 0;
        var state = new EnvironmentState(history, Env(0.2f), own: true) { Clock = () => now };
        var before = state.FileBytes();
        for (int h = 56; h < 66; h++)
        {
            now += 100;
            state.Change("heading", e => e.Heading = h, "map heading");
        }
        state.Change("elevation", e => e.Elevation = 10, "map elevation");
        now += EnvironmentState.MergeWindow + 1;
        state.Change("elevation", e => e.Elevation = 11, "map elevation");
        Assert.Equal(65, state.Env.Heading);
        history.UndoEntry();
        Assert.Equal(10, state.Env.Elevation);                          // too late: a step of its own
        history.UndoEntry();
        Assert.Equal(50, state.Env.Elevation);
        Assert.Equal(65, state.Env.Heading);
        history.UndoEntry();                                            // the ten heading changes at once
        Assert.Equal(before, state.FileBytes());
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void AnUndoEndsTheMerging()
    {
        var history = new EditHistory(null!);
        var state = new EnvironmentState(history, Env(0.2f), own: true) { Clock = () => 0 };
        state.Change("heading", e => e.Heading = 1, "map heading");
        history.UndoEntry();
        state.Change("heading", e => e.Heading = 2, "map heading");
        history.UndoEntry();
        Assert.Equal(55, state.Env.Heading);
    }

    [Fact]
    public void TheDefaultBecomesTheMapsOwnWithItsFirstChange()
    {
        var history = new EditHistory(null!);
        var state = new EnvironmentState(history, Env(0.2f), own: false);
        Assert.False(state.Own);
        state.Change("fog", e => e.Fog = [1, 2]);
        Assert.True(state.Own);
        history.UndoEntry();
        Assert.False(state.Own);
    }

    [Fact]
    public void TheZonesMoveScaleAndCopyAsOneStep()
    {
        var history = new EditHistory(null!);
        var state = new EnvironmentState(history, WithZones(), own: true);
        var before = state.FileBytes();
        Assert.True(state.MoveAndScaleZones("resize", p => (p.X * 2, p.Z + 10), 2));
        Assert.Equal((-400f, 160f, 200f, 400f), (state.Env.Spheres[0].CentreX, state.Env.Spheres[0].CentreZ, state.Env.Spheres[0].Inner, state.Env.Spheres[0].Outer));
        Assert.Equal(EnvFields.Fog | EnvFields.Background, state.Env.Spheres[1].Env.Sets);   // the rest of a zone stays
        Assert.True(state.TransformZones("mirror", z =>
        {
            var copy = z.Clone();
            copy.CentreX = -z.CentreX;
            return [z, copy];
        }));
        Assert.Equal(4, state.Env.Spheres.Count);
        Assert.Equal(400f, state.Env.Spheres[1].CentreX);
        history.UndoEntry();
        history.UndoEntry();
        Assert.Equal(before, state.FileBytes());
    }

    [Fact]
    public void ZoneSpaceConvertsVerticesBothWays()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var g = new Core.Game.Rendering.MapGeometry(s.Opened, (1.2f, 0.01f, 1.04f));
        var (x, z) = ZoneSpace.FromVertex(g, 40, 17);
        var (vx, vy) = ZoneSpace.ToVertex(g, x, z);
        Assert.Equal(40f, vx, 3);
        Assert.Equal(17f, vy, 3);
    }

    [Fact]
    public void SaveWritesTheEditedEnvironment()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var state = s.StartEnvironment(Env(0.2f), own: false);
        var companions = new Dictionary<string, byte[]> { ["script/x.lua"] = [1] };
        Assert.Same(companions, s.WithReplacedFiles(companions));          // nothing edited: the opened files stand
        state.Change("zone", e => e.Spheres.Add(new EnvSphere(1, 2, 3, 4, Env(0.5f))));
        var files = s.WithReplacedFiles(companions);
        Assert.Equal(state.FileBytes(), files[EnvironmentState.FilePath]);
        Assert.Equal([1], files["script/x.lua"]);
        var package = MapPackages.Build("envtest", EditorWorlds.ExportMap(s.World, s.Opened), null, null, files, null);
        using var zip = new ZipArchive(new MemoryStream(package));
        using var read = zip.GetEntry(EnvironmentState.FilePath)!.Open();
        Assert.Single(EnvData.FromXml(XDocument.Load(read).Root!).Spheres);
        s.History.UndoEntry();                                             // back to the default: no file of its own
        Assert.False(s.WithReplacedFiles(companions).ContainsKey(EnvironmentState.FilePath));
    }

    [Fact]
    public void TheWaterPresetIsOneUndoStepAndSaved()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        int before = s.Edit.WaterPreset;
        int other = before == 2 ? 1 : 2;
        s.Edit.Begin("water");
        Assert.True(s.Edit.SetWaterPreset(other));
        Assert.False(s.Edit.SetWaterPreset(other));
        s.History.Add(s.Edit.End());
        Assert.Equal(other, EditorWorlds.ExportMap(s.World, s.Opened).Info.WaterPreset);
        s.History.UndoEntry();
        Assert.Equal(before, s.Edit.WaterPreset);
        Assert.Equal(before, EditorWorlds.ExportMap(s.World, s.Opened).Info.WaterPreset);
        s.History.RedoEntry();
        Assert.Equal(other, s.Edit.WaterPreset);
    }
}
