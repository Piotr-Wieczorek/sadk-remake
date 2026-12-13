using System.Text.RegularExpressions;
using System.Xml.Linq;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Mods;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The editor's look (docs/remake/map-editor.md §2, the look) and the object list's pictures and width (§4.2): the theme file names
/// only the converted installation's pictures and the engine's fonts, the look and the list's width are settings with the View
/// menu's entries and their texts, the studio fits a subject into its cell, and a kept picture's name follows what it shows.
/// </summary>
public sealed class LookTests
{
    static string Assets(string mod) => Path.Combine(LogicTests.Repo(), "src", "Base", mod, "assets");

    static readonly Regex ExtResource = new(@"^\[ext_resource type=""(?<type>\w+)"" path=""(?<path>[^""]+)""", RegexOptions.Multiline);
    static readonly Regex Region = new(@"^(?:region_rect|region) = Rect2\((?<x>[\d.]+), (?<y>[\d.]+), (?<w>[\d.]+), (?<h>[\d.]+)\)", RegexOptions.Multiline);

    /// <summary>
    /// The theme file ships no picture of the original: its textures are the converted interface atlases by their <c>vfs://</c>
    /// paths (1024 × 1024, so every region lies inside), its fonts the engine's, which the repository has.
    /// </summary>
    [Fact]
    public void TheThemeNamesOnlyConvertedPicturesAndEngineFonts()
    {
        var text = File.ReadAllText(Path.Combine(Assets("core.mapeditor"), EditorLook.File));
        var resources = ExtResource.Matches(text).ToList();
        Assert.NotEmpty(resources);
        foreach (Match m in resources)
        {
            string path = m.Groups["path"].Value, type = m.Groups["type"].Value;
            Assert.StartsWith("vfs://", path);
            if (type == "Texture2D") Assert.Matches(@"^vfs://game/gfx/ui_\w+\.dds$", path);
            else
            {
                Assert.Equal("FontFile", type);
                Assert.StartsWith("vfs://fonts/", path);
                Assert.True(File.Exists(Path.Combine(LogicTests.Repo(), "src", "Sadk.Presentation", "assets", path["vfs://".Length..])), path);
            }
        }
        var regions = Region.Matches(text).ToList();
        Assert.NotEmpty(regions);
        foreach (Match m in regions)
        {
            float x = float.Parse(m.Groups["x"].Value), y = float.Parse(m.Groups["y"].Value);
            float w = float.Parse(m.Groups["w"].Value), h = float.Parse(m.Groups["h"].Value);
            Assert.True(x >= 0 && y >= 0 && w > 0 && h > 0 && x + w <= 1024 && y + h <= 1024, m.Value);
        }
    }

    /// <summary>
    /// Every variation of the editor's regions is declared on the game theme's in core.mapeditor's part of the game's theme (the
    /// plain look) and styled by the editor's theme file (the game's look), on the base type the screen gives it.
    /// </summary>
    [Fact]
    public void EveryVariationHasAPlainBaseAndAGameStyle()
    {
        var plain = File.ReadAllText(Path.Combine(Assets("core.mapeditor"), "ui", "theme.tres"));
        var game = File.ReadAllText(Path.Combine(Assets("core.mapeditor"), EditorLook.File));
        foreach (var (v, type, plainBase) in new[]
                 {
                     (EditorVariations.Bar, "PanelContainer", "Hud"), (EditorVariations.Panel, "PanelContainer", "Hud"),
                     (EditorVariations.Minimap, "PanelContainer", "Hud"), (EditorVariations.IconButton, "Button", "Button"),
                 })
        {
            Assert.Contains($"{v}/base_type = &\"{plainBase}\"", plain);
            Assert.Contains($"{v}/base_type = &\"{type}\"", game);
            Assert.Contains($"{v}/styles/", game);
        }
        Assert.Contains($"{EditorVariations.IconButton}/icons/{EditorVariations.MarkedIcon} = ", game);
    }

    /// <summary>
    /// The look starts as the game's and the list's width as the screen file's; both are kept in the editor's settings.
    /// </summary>
    [Fact]
    public void TheLookAndTheWidthAreSettings()
    {
        var s = new ModSettings();
        new EditorSettings().Declare(s);
        Assert.Equal(EditorSettings.LookGame, s.Get<string>(EditorSettings.Look));
        Assert.True(EditorLook.IsGame(s));
        Assert.Equal(0, s.Get<int>(EditorSettings.LeftPanelWidth));
        EditorSettings.Put(s, EditorSettings.Look, EditorSettings.LookPlain);
        Assert.False(EditorLook.IsGame(s));
        Assert.True(EditorLook.IsGame(null));
    }

    /// <summary>
    /// View, Look holds one radio entry per look, each emitting <c>core.mapeditor.look</c> and checked by the setting, with its
    /// texts in English and German.
    /// </summary>
    [Fact]
    public void TheViewMenuChoosesTheLook()
    {
        var root = XDocument.Load(Path.Combine(LogicTests.Repo(), "src", "Base", "core.mapeditor", "intents.xml")).Root!;
        string? Set(XElement on, string name) => on.Elements("Set").FirstOrDefault(e => (string?)e.Attribute("name") == name)?.Attribute("value")?.Value;
        var items = root.Descendants("On").Where(o => Set(o, "menu") == "view.look").ToList();
        Assert.Equal(2, items.Count);
        foreach (var look in new[] { EditorSettings.LookGame, EditorSettings.LookPlain })
        {
            var item = Assert.Single(items, o => Set(o, "params") == $"look={look}");
            Assert.Equal("core.mapeditor.look", Set(item, "emit"));
            Assert.Equal($"setting:{EditorSettings.Look}={look}", Set(item, "check"));
        }
        var keys = root.Descendants("On").Where(o => Set(o, "menu") is "view.look" || Set(o, "submenu") == "view.look")
            .Select(o => Set(o, "text")!).ToList();
        Assert.Equal(3, keys.Count);
        foreach (var language in new[] { "en", "de" })
        {
            var table = File.ReadAllLines(Path.Combine(Assets("core.mapeditor"), "game", "language", language, "core.mapeditor.look.txt"))
                .Where(l => l.StartsWith('!')).Select(l => l.Split('\t')[0]).ToHashSet();
            foreach (var key in keys) Assert.Contains(key, table);
        }
    }

    /// <summary>
    /// A subject fitted into its cell fills it along its larger extent as seen through the view and stays inside it, whatever its
    /// size, place and turn.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(60f)]
    public void TheStudioFitsASubjectIntoItsCell(float yawDegrees)
    {
        var view = Basis.FromEuler(new Vector3(-Mathf.DegToRad(35), 0, 0));
        var centre = new Vector3(3, 5000, -40);
        foreach (var box in new[] { new Aabb(new Vector3(-0.2f, 0, -0.3f), new Vector3(0.4f, 3, 0.6f)), new Aabb(new Vector3(10, 2, 7), new Vector3(40, 5, 12)) })
        {
            var t = PictureFraming.Fit(view, box, centre, Mathf.DegToRad(yawDegrees), 0.9f);
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var p = t * box.GetEndpoint(i) - centre;
                x0 = Math.Min(x0, p.Dot(view.X)); x1 = Math.Max(x1, p.Dot(view.X));
                y0 = Math.Min(y0, p.Dot(view.Y)); y1 = Math.Max(y1, p.Dot(view.Y));
            }
            Assert.Equal(0.9f, Math.Max(x1 - x0, y1 - y0), 3);
            Assert.Equal(0, (x0 + x1) / 2, 3);
            Assert.Equal(0, (y0 + y1) / 2, 3);
            // upright: the box's up stays the world's up
            Assert.True(t.Basis.Y.Normalized().IsEqualApprox(Vector3.Up));
        }
    }

    /// <summary>
    /// A kept picture's name is the same for the same description and another for any change of it.
    /// </summary>
    [Fact]
    public void AKeptPicturesNameFollowsWhatItShows()
    {
        var a = ObjectPictures.CacheNameOf("1|64|element:tree01|tree01.glb|tree");
        Assert.Matches("^[0-9a-f]{32}$", a);
        Assert.Equal(a, ObjectPictures.CacheNameOf("1|64|element:tree01|tree01.glb|tree"));
        Assert.NotEqual(a, ObjectPictures.CacheNameOf("1|64|element:tree01|tree02.glb|tree"));
        Assert.NotEqual(a, ObjectPictures.CacheNameOf("1|48|element:tree01|tree01.glb|tree"));
    }
}
