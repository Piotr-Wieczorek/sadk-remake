using System.Xml.Linq;
using Core.MapEditor;
using Core.MapEditor.Dialogs;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// What the Edit and Generate dialogs share (docs/remake/map-editor.md §3): Where (the whole map or a copy of the selection, the
/// detailed grid's vertices by their nearest cell) and the presets of a kind (the mods' and the user's files, the user's copy
/// covering a mod's preset until it is deleted).
/// </summary>
public sealed class DialogTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-presets-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    [Fact]
    public void TheWholeMapHoldsEveryCellAndVertex()
    {
        var s = EditScope.WholeMap(8, 6);
        Assert.False(s.IsSelection);
        Assert.Equal(48, s.CellCount);
        Assert.Equal(48, s.Cells().Count());
        Assert.Equal((4 * 8 + 1) * (4 * 6 + 1), s.Vertices().Count());
        Assert.False(s.Contains(new FinePos(4 * 8 + 1, 0)));
    }

    /// <summary>
    /// A selection's scope is a copy: changing the selection afterwards changes nothing in it. Its vertices are those whose
    /// nearest cell is selected, so every selected cell's sample vertex is in it and the vertices of the selection's cells, taken
    /// together, are each counted once.
    /// </summary>
    [Fact]
    public void ASelectionsScopeIsACopyAndItsVerticesFollowTheirCells()
    {
        var selection = new CellSelection(16, 12);
        var picked = new[] { new MapPos(3, 4), new MapPos(4, 4), new MapPos(5, 5), new MapPos(10, 9) };
        selection.Set(picked, true);
        var s = EditScope.Of(selection);
        selection.Clear();
        Assert.True(s.IsSelection);
        Assert.Equal(picked, s.Cells());
        Assert.All(picked, c => Assert.True(s.Contains(c.SampleVertex)));
        var vertices = s.Vertices().ToList();
        Assert.Equal(vertices.Count, vertices.Distinct().Count());
        Assert.All(vertices, v => Assert.Contains(HexGrid.NearestCell(v, 16, 12), picked));
        // every vertex of the map whose nearest cell is selected is in it
        int expected = 0;
        for (int y = 0; y <= 4 * 12; y++)
            for (int x = 0; x <= 4 * 16; x++)
                if (picked.Contains(HexGrid.NearestCell(new FinePos(x, y), 16, 12))) expected++;
        Assert.Equal(expected, vertices.Count);
    }

    [Fact]
    public void AnEmptySelectionIsTheWholeMap()
    {
        var s = EditScope.Of(new CellSelection(5, 5));
        Assert.False(s.IsSelection);
        Assert.Equal(25, s.CellCount);
    }

    /// <summary>
    /// A mod's presets of a kind (<c>mapeditor/presets/&lt;kind&gt;/</c>), the user's saved beside them; the user's copy of a
    /// mod's preset covers it, and deleting the copy brings the mod's back; a mod's own preset cannot be deleted.
    /// </summary>
    [Fact]
    public void PresetsOfAKindComeFromTheModsAndTheUser()
    {
        var mod = Path.Combine(folder, "mod");
        Directory.CreateDirectory(Path.Combine(mod, "mapeditor", "presets", "swap"));
        File.WriteAllText(Path.Combine(mod, "mapeditor", "presets", "swap", "base.xml"),
            """<Presets><Preset id="mymod.dng" name="!mymod.dng"><Swap from="a" to="b"/></Preset><Preset id="mymod.two" name="Two"/></Presets>""");
        File.WriteAllText(Path.Combine(mod, "mapeditor", "presets", "swap", "single.xml"), """<Preset name="Single"><Swap from="c" to="d"/></Preset>""");
        Directory.CreateDirectory(Path.Combine(mod, "mapeditor", "presets", "logic"));
        File.WriteAllText(Path.Combine(mod, "mapeditor", "presets", "logic", "other.xml"), """<Preset id="mymod.rule" name="Rule"/>""");
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("mymod", mod));
        var user = Path.Combine(folder, "user");
        var store = EditorPresets.Load(vfs, "swap", user, _ => { });
        Assert.Equal(["mymod.dng", "mymod.two", "single"], store.All.Select(p => p.Id));
        Assert.Equal("b", (string?)store.Get("mymod.dng")!.Body.Element("Swap")!.Attribute("to"));
        Assert.False(store.Delete(store.Get("mymod.two")!));

        // the user's copy of a mod's preset, and a new one
        store.Save("!mymod.dng", new XElement("Body", new XElement("Swap", new XAttribute("from", "a"), new XAttribute("to", "z"))), "mymod.dng");
        var mine = store.Save("My swaps", new XElement("Body", new XAttribute("note", "x"), new XElement("Swap")));
        Assert.Equal("user.my_swaps", mine.Id);
        Assert.Equal("x", (string?)mine.Body.Attribute("note"));

        var again = EditorPresets.Load(vfs, "swap", user, _ => { });
        Assert.Equal(["mymod.dng", "mymod.two", "single", "user.my_swaps"], again.All.Select(p => p.Id));
        var copy = again.Get("mymod.dng")!;
        Assert.Equal((PresetSource.User, "z"), (copy.Source, (string?)copy.Body.Element("Swap")!.Attribute("to")));
        Assert.True(again.Delete(copy));
        Assert.Equal((PresetSource.Mod, "b"), (again.Get("mymod.dng")!.Source, (string?)again.Get("mymod.dng")!.Body.Element("Swap")!.Attribute("to")));
        Assert.True(again.Delete(again.Get("user.my_swaps")!));
        Assert.Null(again.Get("user.my_swaps"));
        Assert.Equal(["mymod.dng", "mymod.two", "single"], EditorPresets.Load(vfs, "swap", user, _ => { }).All.Select(p => p.Id));
    }

    [Fact]
    public void APresetKindIsAFolderName()
    {
        Assert.Throws<ArgumentException>(() => new EditorPresets("../x", folder));
        Assert.Throws<ArgumentException>(() => new EditorPresets("", folder));
        Assert.Equal("generator.noise", new EditorPresets("generator.noise", folder).Kind);
    }
}
