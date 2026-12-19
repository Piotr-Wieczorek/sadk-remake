using System.Xml.Linq;
using Core.Game.Rendering.Weather;
using Core.MapEditor;
using Core.MapEditor.Dialogs;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The environment's additions and the map's formats (docs/remake/map-editor.md §3.3, §6.4): Set map format lists each addition
/// and takes them off the open environment in its own undo step; the environment presets in the original's <c>.bin</c> form
/// (DnG-AdK-Mapedit's, shipped as data) read as the original reads a map's environment; the weather table names shaders and
/// sounds that are there.
/// </summary>
public sealed class EnvironmentFormatTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-envformat-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static EnvData Env(float v) => new()
    {
        Skydome = 3, Heading = 40, Elevation = 45,
        Background = [v, v, 1], Ambient = [v, 0.5f, v], LightColor = [0.9f, v, 0.8f], ShadowIntensity = 0.7f, Fog = [120, 220],
    };

    static EnvData WithAdditions()
    {
        var env = Env(0.3f);
        env.Extras.Weather = new EnvWeather("snow", 0.6f);
        env.Extras.Exposure = 1.1f;
        env.Extras.Day = new EnvDay { Length = 20, Start = 9 };
        env.Extras.Day.Hours.Add(new EnvHour { Hour = 18, Values = Env(0.7f) });
        env.Extras.Spells = new EnvSpells();
        env.Extras.Spells.Fixed.Add(new EnvSpell(4, 2, new EnvWeather("rain", 1)));
        var zone = Env(0.5f);
        zone.Extras.Water = new EnvWater(0.1f, 0.7f, 0.2f, 1);
        env.Spheres.Add(new EnvSphere(-40, 20, 10, 30, zone));
        return env;
    }

    [Fact]
    public void SetMapFormatListsEachAddition()
    {
        var notes = EnvironmentFormat.Notes(WithAdditions()).Select(n => n.Key[(n.Key.LastIndexOf('.') + 1)..]).ToList();
        Assert.Equal(["water", "weather", "spells", "day", "sky"], notes);
        Assert.Empty(EnvironmentFormat.Notes(Env(0.3f)));
        Assert.Empty(EnvironmentFormat.Notes(null));
        var partial = Env(0.3f);
        var fog = Env(0.6f);
        fog.Sets = EnvFields.Fog;
        partial.Spheres.Add(new EnvSphere(0, 0, 5, 9, fog, EnvBlend.Smooth));
        Assert.Equal([("!core.mapeditor.format.note.env.partial", "1"), ("!core.mapeditor.format.note.env.smooth", "1")], EnvironmentFormat.Notes(partial));
    }

    /// <summary>
    /// The change to the Original format takes the additions off the open environment in the step of the change (one Undo brings
    /// them back to the byte); with nothing to take off it adds nothing.
    /// </summary>
    [Fact]
    public void TheOriginalFormatTakesTheAdditionsOffInTheSameStep()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var state = s.StartEnvironment(WithAdditions(), own: true);
        var before = state.FileBytes();
        var newest = s.History.Newest;
        s.Edit.Begin("format");
        Assert.True(EnvironmentFormat.ToOriginal(s));
        s.History.Add(s.Edit.End());
        Assert.NotEqual(newest, s.History.Newest);
        Assert.Equal("format", s.History.UndoName);
        Assert.False(state.Env.HasRemakeParts);
        Assert.Empty(EnvironmentFormat.Notes(state.Env));
        Assert.Equal(EnvDataBin.Write(WithAdditions()), EnvDataBin.Write(state.Env));
        Assert.False(EnvironmentFormat.ToOriginal(s));
        s.History.UndoEntry();
        Assert.Equal(before, state.FileBytes());
    }

    /// <summary>
    /// DnG-AdK-Mapedit's environment presets, shipped in core.mapeditor as the <c>.bin</c> files they are, are presets of the
    /// environment dialog: named by their files, their values as the original reads a map's sidecar.
    /// </summary>
    [Fact]
    public void TheBinPresetsAreReadAsTheOriginalReadsAMap()
    {
        var source = Path.Combine(LogicTests.Repo(), "src", "Base", "core.mapeditor", "assets");
        var bins = Directory.GetFiles(Path.Combine(source, "mapeditor", "presets", "environment"), "*.bin");
        Assert.Equal(25, bins.Length);
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("core.mapeditor", source));
        using (TestRegistrar.To.Register(EditorPresets.Readers, EditorPresets.ReaderName(EnvironmentPresets.Kind, ".bin"), EnvironmentPresets.FromBin))
        {
            var store = EditorPresets.Load(vfs, EnvironmentPresets.Kind, Path.Combine(folder, "user"), Assert.Fail);
            foreach (var bin in bins)
            {
                var name = Path.GetFileNameWithoutExtension(bin);
                var preset = store.Get(name);
                Assert.NotNull(preset);
                Assert.Equal(name, preset!.Name);
                var expected = EnvData.ParseBin(File.ReadAllBytes(bin))!;
                var read = EnvData.FromXml(preset.Body);
                Assert.Equal(EnvDataBin.Write(expected), EnvDataBin.Write(read));
                Assert.Empty(read.Spheres);
            }
            // the hours' presets beside them are XML
            Assert.NotNull(store.Get("core.mapeditor.evening"));
        }
        // without the reader the .bin files are not presets
        Assert.Null(EditorPresets.Load(vfs, EnvironmentPresets.Kind, Path.Combine(folder, "user"), _ => { }).Get("Autumn"));
    }

    [Fact]
    public void TooShortBytesAreNoPreset() => Assert.Null(EnvironmentPresets.FromBin(new byte[10]));

    /// <summary>
    /// A preset goes into what the dialog has chosen (<see cref="EnvironmentPresets.Take"/>): into a zone its colours, shadow
    /// intensity and fog, which the zone then names all, without a sky dome or sun, its weather along in the Remake format only and
    /// never its day (DnG-AdK-Mapedit's "Overwrite current zone"); into an hour its light; else into the map's own values with the
    /// sky dome and the sun. A zone kept as a preset is the map's values with the zone's in their place.
    /// </summary>
    [Fact]
    public void APresetGoesIntoWhatIsChosen()
    {
        var preset = Env(0.9f);
        preset.Skydome = 1;
        preset.Heading = 270;
        preset.Elevation = 35;
        preset.Extras.Weather = new EnvWeather("rain", 0.4f);
        preset.Extras.Day = new EnvDay { Length = 30, Start = 6 };
        var zone = Env(0.2f);
        zone.Sets = EnvFields.Background;
        var map = WithAdditions();
        int k = map.Spheres.Count;
        map.Spheres.Add(new EnvSphere(10, 20, 5, 15, zone));

        var env = map.Clone();
        Assert.True(EnvironmentPresets.Take(env, preset, zone: k));
        var z = env.Spheres[k].Env;
        Assert.Equal(EnvFields.All, z.Sets);
        Assert.Equal(preset.Background, z.Background);
        Assert.Equal(preset.Ambient, z.Ambient);
        Assert.Equal(preset.LightColor, z.LightColor);
        Assert.Equal(preset.ShadowIntensity, z.ShadowIntensity);
        Assert.Equal(preset.Fog, z.Fog);
        Assert.Equal("rain", z.Extras.Weather?.Kind);
        Assert.Null(z.Extras.Day);
        // the map's own values stay
        Assert.Equal((map.Skydome, map.Heading, map.Elevation), (env.Skydome, env.Heading, env.Elevation));
        Assert.Equal(map.Background, env.Background);
        Assert.Equal(map.Extras.Weather, env.Extras.Weather);
        Assert.Equal(20, env.Extras.Day!.Length);
        Assert.False(EnvironmentPresets.Take(env, preset, zone: k + 1));

        var original = map.Clone();
        Assert.True(EnvironmentPresets.Take(original, preset, zone: k, remake: false));
        Assert.Equal(preset.LightColor, original.Spheres[k].Env.LightColor);
        Assert.Null(original.Spheres[k].Env.Extras.Weather);

        Assert.True(EnvironmentPresets.Take(env, preset, hour: 0));
        var hour = env.Extras.Day!.Hours[0].Values;
        Assert.Equal((1, 270, 35), (hour.Skydome, hour.Heading, hour.Elevation));
        Assert.Equal(preset.Background, hour.Background);
        Assert.False(EnvironmentPresets.Take(env, preset, hour: 1));

        Assert.True(EnvironmentPresets.Take(env, preset));
        Assert.Equal((1, 270, 35), (env.Skydome, env.Heading, env.Elevation));
        Assert.Equal(preset.Background, env.Background);
        Assert.Equal(preset.Extras.Weather, env.Extras.Weather);
        Assert.Equal(30, env.Extras.Day!.Length);

        var kept = EnvironmentPresets.OfZone(map, k);
        Assert.Empty(kept.Spheres);
        Assert.Null(kept.Extras.Day);
        Assert.Null(kept.Extras.Spells);
        Assert.Equal(zone.Background, kept.Background);
        Assert.Equal(map.Ambient, kept.Ambient);
        Assert.Equal(map.Skydome, kept.Skydome);
        Assert.Equal(map.Extras.Weather, kept.Extras.Weather);
    }

    /// <summary>
    /// core.game's weather table: every kind names a shader that is there, a count, a box; the sounds it names are the base game's.
    /// </summary>
    [Fact]
    public void TheWeatherTableIsComplete()
    {
        var assets = Path.Combine(LogicTests.Repo(), "src", "Base", "core.game", "assets");
        var problems = new List<string>();
        var kinds = WeatherKinds.Read(XDocument.Load(Path.Combine(assets, WeatherKinds.TablePath)), problems);
        Assert.Empty(problems);
        Assert.Equal(["rain", "snow", "dust", "fog"], kinds.All.Select(k => k.Id));
        foreach (var k in kinds.All)
        {
            Assert.True(File.Exists(Path.Combine(assets, k.Shader)), k.Shader);
            Assert.True(k.Count > 0 && k.Box.X > 0 && k.Box.Y > 0, k.Id);
        }
        Assert.Equal("core.game.weather.rain", kinds.Get("rain")!.Sound);
        // rain's own sound (the base game has none): a presentation sound of core.game, its file beside it, no registry entry
        var sounds = Sadk.Presentation.Audio.SoundLibrary.ReadDocument(XDocument.Load(Path.Combine(assets, Sadk.Presentation.Audio.AudioService.SoundsDocument)));
        var rain = Assert.Single(sounds, s => s.Key == "core.game.weather.rain");
        Assert.True(rain.Looping);
        Assert.False(rain.Is3D);
        Assert.Equal(Sadk.Engine.Content.SoundType.Ambient, rain.Type);
        Assert.True(File.Exists(Path.Combine(assets, rain.Files.Single())));
        if (MatchKit.Available)
        {
            Assert.False(MatchKit.Registry.TryGet(Sadk.Engine.Content.BaseKinds.Sound, "core.game.weather.rain", out _));
            var library = Sadk.Presentation.Audio.SoundLibrary.FromRegistry(MatchKit.Registry, r => r, sounds);
            Assert.Equal(rain.Id, library.FindIdByKey("core.game.weather.rain"));
        }
        Assert.Equal("ambient_ice", kinds.Get("snow")!.Sound);
    }
}
