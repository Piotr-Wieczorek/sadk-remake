using Sadk.Engine;
using Sadk.Engine.Mods;
using Core.Game.Editing;
using Core.MapEditor.Modes;
using Core.MapEditor.Objects;
using Godot;

namespace Core.MapEditor;

public sealed partial class MapEditorMod
{
    // the parts drawn on the map for every open editor (the selection's outline, the named points), made when it opens
    readonly Dictionary<EditorContext, IDisposable[]> objectMarks = new();

    /// <summary>
    /// The object list, the brushes and the modes that place and take away (docs/remake/map-editor.md §4.2, §4.3): the object
    /// list's sections, the left panel's Objects and Brushes tabs, the brush editor, the modes Add, Remove, Brushes, Fill and Select, the undo of
    /// spawn points, the named points of an Original-format map kept beside it, and the marks every open editor draws (the selection, the named
    /// points).
    /// </summary>
    partial void LoadObjects(Registrar to, List<IDisposable> registrations)
    {
        RegisterMapContent(to);
        foreach (var f in BrushForms.Own) to.Register(BrushForms.Registry, f);
        to.Register(MapEditorParts.Tabs, new EditorTab(ObjectsTab.TabId, "!core.mapeditor.tab.objects", 100, c => new ObjectsTab(c)));
        to.Register(MapEditorParts.Tabs, new EditorTab(BrushesTab.TabId, "!core.mapeditor.tab.brushes", 200, c => new BrushesTab(c)));
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(Brushes.BrushEditor.DialogId, "!core.mapeditor.brusheditor", 350,
            c => new Brushes.BrushEditor(c)));
        to.Register(MapEditorParts.Modes, new EditorModeType(AddMode.Id, "!core.mapeditor.mode.add", 100, c => new AddMode(c))
        {
            Key = Key.A, Icon = "mapeditor/icons/add.svg",
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(RemoveMode.Id, "!core.mapeditor.mode.remove", 200, c => new RemoveMode(c))
        {
            Key = Key.R, Icon = "mapeditor/icons/remove.svg",
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(BrushesMode.Id, "!core.mapeditor.mode.brushes", 500, c => new BrushesMode(c))
        {
            Key = Key.B, Icon = "mapeditor/icons/brushes.svg", Keep = BrushesMode.Keep,
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(FillMode.Id, "!core.mapeditor.mode.fill", 700, c => new FillMode(c))
        {
            Key = Key.F, Icon = "mapeditor/icons/fill.svg",
            Keep = c => c.Memory.Keep("fill.checktexture", () => FillMode.CheckTexture, v => FillMode.CheckTexture = v),
        });
        to.Register(MapEditorParts.Modes, new EditorModeType(SelectMode.Id, "!core.mapeditor.mode.select", 800, c => new SelectMode(c))
        {
            Key = Key.M, Icon = "mapeditor/icons/select.svg",
        });
        EditObjectKinds.Register(to, new SpawnPointEditKind());
        to.Register(MapEditorParts.Hooks, "core.mapeditor.objects", new EditorHook(OpenObjects, CloseObjects));
        registrations.Add(new Unsubscribe(() =>
        {
            foreach (var marks in objectMarks.Values)
                foreach (var m in marks) m.Dispose();
            objectMarks.Clear();
        }));
    }

    /// <summary>
    /// What core.mapeditor knows of a map's content (docs/remake/map-editor.md §4.2, §6): its sections of the object list, the kinds
    /// of the map's content (<see cref="MapContentKinds"/>), the kinds of the list's pictures, the statistics' sources and groups
    /// (<see cref="MapStatistics"/>), the swap kinds (<see cref="Logic.Swaps.Kinds"/>), and the parts beside the map (the named points of an Original map, the drawn cliffs,
    /// <see cref="Shaping.CliffMarks"/>). Its entry point registers them with the rest; a tool or a test that copies, mirrors,
    /// resizes, surveys or counts a map without the editor's mod set registers them for an owner of its choice.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static void RegisterMapContent(Registrar to)
    {
        foreach (var f in MapFormats.Own) to.Register(MapFormats.Registry, f);
        foreach (var k in MapContentKinds.Own) to.Register(MapContentKinds.Registry, k);
        // the parts beside the map in the order the editor's file has them
        to.Register(MapEditorParts.Sidecar, NamedPointSidecar.Part());
        to.Register(MapEditorParts.Sidecar, new SidecarPart(Shaping.CliffMarks.SidecarId, c => c.Cliffs.ToXml(),
            (c, part) => c.Cliffs.FromXml(part)) { Move = (from, plan, into) => Resize.MapResize.MoveCliffs(from.Cliffs, plan, into.Cliffs) });
        foreach (var s in CoreSections()) to.Register(ObjectParts.Sections, s);
        foreach (var s in new ObjectSection[] { new BuildingSection(), new ShipSection(), new ChestSection() }) to.Register(ObjectParts.Sections, s);
        foreach (var k in ObjectPictures.Own) to.Register(ObjectPictures.Kinds, k);
        foreach (var source in MapStatistics.OwnSources) to.Register(MapStatistics.Sources, source);
        foreach (var group in MapStatistics.OwnGroups) to.Register(MapStatistics.Groups, group);
        foreach (var kind in Logic.Swaps.Own) to.Register(Logic.Swaps.Kinds, kind);
    }

    /// <summary>
    /// core.mapeditor's sections of the object list (map-editor.md §4.2), in the draft's order.
    /// </summary>
    static IEnumerable<ObjectSection> CoreSections() =>
    [
        new DepositSection(), new ResourceSection(), new TextureSection(), new DoodadSection(blocking: false),
        new DoodadSection(blocking: true), new SpawnSection(animals: true), new AnimalSection(), new AmbientSection(),
        new SpawnSection(animals: false), new NamedPointSection(),
    ];

    /// <summary>
    /// <c>core.mapeditor.objects.choose {section, entry}</c>: the object list chooses an entry of a section (its id: a registry
    /// key), as a click on it does; an unknown one chooses nothing.
    /// </summary>
    [Sadk.Engine.Intents.Handler("core.mapeditor.objects.choose")]
    void ChooseObject(ObjectPick pick)
    {
        if (View?.Context is not { } c) return;
        var section = ObjectParts.Sections.Get(pick.Section);
        c.Objects.Choose(section, section?.Find(c, pick.Entry));
    }

    /// <summary>
    /// <c>core.mapeditor.brushes.choose {id}</c>: the brush list chooses a brush, as a click on it does.
    /// </summary>
    [Sadk.Engine.Intents.Handler("core.mapeditor.brushes.choose")]
    void ChooseBrush(EntryId brush)
    {
        if (View?.Context is { } c) c.Pick.Brush = c.Brushes.Get(c.Brushes.Follow(brush.Id))?.Id;
    }

    void OpenObjects(EditorContext c) => objectMarks[c] = [new SelectionOutline(c), new NamedPointMarks(c)];

    void CloseObjects(EditorContext c)
    {
        if (!objectMarks.Remove(c, out var marks)) return;
        foreach (var m in marks) m.Dispose();
    }

    /// <summary>
    /// The parameters of <c>core.mapeditor.objects.choose</c>: a section's id and an entry's id in it.
    /// </summary>
    public sealed record ObjectPick(string Section, string Entry = "");

    sealed class Unsubscribe(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
