using System.Runtime.CompilerServices;
using Core.Game.Editing;
using Core.MapEditor;
using Core.MapEditor.Generate;
using Core.MapEditor.Import;
using Core.MapEditor.Logic;
using Core.MapEditor.Mirror;
using Core.MapEditor.Objects;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map editor's kinds opened in 0.4 (docs/remake/mods.md §14.5), each with an entry of a mod's (<c>tests/TestMods/EditorKindsMod</c>):
/// the mod registers them through its context and keeps no handle, the editor's code uses each as it uses core.mapeditor's, and
/// unloading the mod takes them away and leaves nothing of it loaded.
/// </summary>
public sealed class EditorKindsModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    static readonly string[] OwnFormats = [MapFormats.RemakeId, MapFormats.OriginalId];

    [Fact]
    public void AModsEntriesAreUsedAsCoreMapeditorsAndGoWithTheMod()
    {
        if (!MatchKit.Available) return;
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        new MapEditorMod().RegisterEntries(scope.For("core.mapeditor"));
        var set = LoadAndUse(scope);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Assert.Equal(OwnFormats, MapFormats.Registry.All().Select(f => f.Id));
        Assert.Equal([MapImporters.DngId], MapImporters.Registry.All().Select(i => i.Id));
        Assert.Equal([BrushForms.SpreadId, BrushForms.ScatterId], BrushForms.Registry.All().Select(f => f.Id));
        Assert.Equal(8, MirrorShortcuts.Registry.All().Count);
        Assert.Equal([MirrorRowKinds.ZonesId], MirrorRowKinds.Registry.All().Select(r => r.Id));
        Assert.Equal([EnvironmentTabs.LightId, EnvironmentTabs.WaterId, EnvironmentTabs.WeatherId, EnvironmentTabs.DayId],
            EnvironmentTabs.Registry.All().Select(t => t.Id));
        Assert.Equal(["number", "integer", "choice", "file", "seed", "toggle"], GeneratorParameterKinds.Registry.All().Select(k => k.Id));
        Assert.Same(GeneratorParameterKind.Toggle, GeneratorParameterKinds.Of(GeneratorParameterKind.Toggle));
        Assert.Equal(["number", "choice", "entries", "flag"], LogicParamKinds.Registry.All().Select(k => k.Id));
        // a brush that names the mod's form keeps it, and paints as the base form while the mod is away
        Assert.Equal(BrushForms.SpreadId, BrushForms.Of("editorkinds.dot").Id);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndUse(RegistrySet scope)
    {
        var dir = kit.Mod("editorkinds", extra: "<Assemblies><Client>bin/EditorKindsMod.dll</Client></Assemblies>");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", "EditorKindsMod", "bin", "EditorKindsMod.dll"), Path.Combine(dir, "bin", "EditorKindsMod.dll"));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), ["editorkinds"]);
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = new AssetLoaders(), Log = kit.Log.Add, LoadClientCode = true, Registries = scope }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        UseFormatAndImporter(scope, kit.Root);
        UseBrushFormAndMirror();
        UseTabAndParameterKinds();
        return set;
    }

    // the mod's types stay in here, so nothing on the test's stack keeps the mod loaded
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void UseFormatAndImporter(RegistrySet scope, string root)
    {
        // the format: after core.mapeditor's in File, Set map format, found by its id whatever the case
        Assert.Equal(OwnFormats.Append("editorkinds.plain"), MapFormats.Registry.All().Select(f => f.Id));
        var format = MapFormats.Find("EditorKinds.Plain")!;
        Assert.Equal("editorkinds", scope.Get(MapFormats.Registry).Find(format.Id)!.Owner);
        Assert.Equal("editorkinds", scope.Get(MapEditorParts.Modes).Find("editorkinds.paint")!.Owner);
        Assert.Equal("editorkinds", scope.Get(MapEditorParts.Dialogs).Find("editorkinds.notes")!.Owner);
        Assert.False(format.Full);

        // the importer: File, Import's entry makes a flat map of the file's size
        var importer = MapImporters.Registry.Get("editorkinds.flat")!;
        Assert.Equal([MapImporters.DngId, "editorkinds.flat"], MapImporters.Registry.All().Select(i => i.Id));
        var file = Path.Combine(root, "flat.txt");
        File.WriteAllText(file, "12 10");
        var imported = importer.Import(new MapImportRequest(MatchKit.Catalog(), MatchKit.Registry, new VirtualFileSystem(), file, "flat"));
        var s = imported.Session;
        Assert.Equal((12, 10), (s.Edit.Map.Width, s.Edit.Map.Height));
        // as an array: the mod's list is a type of its own assembly, which xunit's comparers would keep in their caches
        Assert.Equal(["a flat map of 12 × 10 cells"], imported.Report.ToArray());

        // the map in the mod's format: no directions, the package's manifest names it and opens in it, its writer runs with Save
        s.Format = format;
        Assert.False(s.Edit.CanTurn);
        var bytes = MapPackages.Build("flat", EditorWorlds.ExportMap(s.World, s.Opened), null, null, new Dictionary<string, byte[]>(), null, format);
        var manifest = MapFormats.Manifest(bytes)!;
        Assert.Equal(("editorkinds.plain", "false"), ((string?)manifest.Attribute(MapFormats.Attribute), (string?)manifest.Attribute("originalClients")));
        Assert.Same(format, MapFormats.OfPackage(bytes));
        var said = new List<string>();
        format.Write!(new FormatSave(s, "flat", bytes, null, said.Add))!();
        Assert.Equal([$"editorkinds: flat written, {bytes.Length} bytes"], said);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void UseBrushFormAndMirror()
    {
        // the brush form: after core.mapeditor's in the brush editor, a brush file naming it reads and writes its id, and the
        // Brushes mode asks it whether it has a radius ([TODO] its painting needs an open editor: Godot's)
        Assert.Equal([BrushForms.SpreadId, BrushForms.ScatterId, "editorkinds.dot"], BrushForms.Registry.All().Select(f => f.Id));
        var brush = Brush.FromXml(System.Xml.Linq.XElement.Parse("<Brush id='b' name='B' form='EditorKinds.Dot'/>"), BrushSource.Mod)!;
        Assert.Equal("editorkinds.dot", brush.Form);
        Assert.Equal("editorkinds.dot", (string?)brush.ToXml().Attribute("form"));
        Assert.False(BrushForms.Of(brush.Form).HasRadius);

        // the shortcut: after the presets, chosen by its id as core.mapeditor.mirror.fair {preset} chooses it, and planned
        var shortcut = MirrorShortcuts.Find("editorkinds.threeway")!;
        Assert.Equal("editorkinds.threeway", MirrorShortcuts.Registry.All()[^1].Id);
        var symmetry = shortcut.For(MirrorSymmetry.Of(MirrorPreset.HalfTurn), 64, 64);
        Assert.Equal((3, true, 0), (symmetry.Parts, symmetry.Turned, symmetry.Angle));
        Assert.True(symmetry.IsValid);
        Assert.Equal(3, new MirrorPlan(64, 64, symmetry, null).Parts);

        // the row: off at first, after the zones' row, and its work done with the Apply's report
        var row = MirrorRowKinds.Registry.Get("editorkinds.count")!;
        Assert.Equal([MirrorRowKinds.ZonesId, "editorkinds.count"], MirrorRowKinds.Registry.All().Select(r => r.Id));
        var rows = new MirrorRows();
        Assert.False(rows.IsOn(row));
        rows.Set(row.Id, true);
        Assert.True(rows.IsOn(row));
        var report = new MirrorReport();
        row.Put(new MirrorRowApply(null!, [], (_, x, y) => (x, y), report));
        Assert.Equal(1, report.Done);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void UseTabAndParameterKinds()
    {
        // the tab: after core.mapeditor's four in Edit, Environment ([TODO] its page and its filling need an open editor: Godot's)
        Assert.Equal([EnvironmentTabs.LightId, EnvironmentTabs.WaterId, EnvironmentTabs.WeatherId, EnvironmentTabs.DayId, "editorkinds.notes"],
            EnvironmentTabs.Registry.All().Select(t => t.Id));
        Assert.NotNull(EnvironmentTabs.Registry.Get("editorkinds.notes")!.Fill);

        // the generator parameter kinds: the mod's percentage after core.mapeditor's, its value read as a number by the parameter's id,
        // and the on/off kind's row built by the mod's entry under core.mapeditor's id ([TODO] the rows themselves are Godot controls)
        Assert.Equal(["number", "integer", "choice", "file", "seed", "toggle", "editorkinds.percent"],
            GeneratorParameterKinds.Registry.All().Select(k => k.Id));
        var percent = GeneratorParameterKinds.Registry.Get("editorkinds.percent")!;
        var values = new GeneratorValues([new GeneratorParameter("share", "!editorkinds.share", percent, "40") { Min = 0, Max = 100 }]);
        Assert.Equal(40f, values.Number("share"));
        Assert.NotSame(GeneratorParameterKind.Toggle, GeneratorParameterKinds.Of(GeneratorParameterKind.Toggle));
        Assert.Equal(GeneratorParameterKind.Toggle.Id, GeneratorParameterKinds.Of(GeneratorParameterKind.Toggle).Id);

        // the logic parameter kind: a parameter of it gets the mod's row, a new step its default
        var range = LogicParamKinds.Registry.Get("editorkinds.range")!;
        Assert.Equal("editorkinds.range", LogicParamKinds.Of(new LogicParam("span", "!editorkinds.span", range) { Default = "0 10" }.Kind).Id);
        Assert.Equal(["number", "choice", "entries", "flag", "editorkinds.range"], LogicParamKinds.Registry.All().Select(k => k.Id));

        // the mode and the dialog the mod declares by attribute: registered for the mod after core.mapeditor's, with the attribute's
        // values ([TODO] making them needs an open editor: Godot's)
        var mode = MapEditorParts.Modes.Get("editorkinds.paint")!;
        Assert.Equal(("!editorkinds.paint", 990, Godot.Key.F12, false), (mode.Text, mode.Order, mode.Key, mode.RemakeOnly));
        var dialog = MapEditorParts.Dialogs.Get("editorkinds.notes")!;
        Assert.Equal(("!editorkinds.notes", 990, true), (dialog.Text, dialog.Order, dialog.RemakeOnly));
    }
}
