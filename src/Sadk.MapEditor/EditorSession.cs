using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// One map open in the editor, without the screen (docs/remake/map-editor.md §1, §5): the map as it was read, the world it was
/// built into (<see cref="EditorWorlds"/>: no new game, no script, no tick), the world in set-up mode (<see cref="MapEditing"/>),
/// the history of edits and the selection. What the editor saves is the world's map part (<see cref="EditorWorlds.ExportMap"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class EditorSession
{
    EditorSession(LoadedMap loaded, World world)
    {
        Loaded = loaded;
        Opened = loaded.Map;
        World = world;
        Edit = new MapEditing(world);
        // the map's cliff marks by the editor's rule, as its save will make them (map-editor.md §5)
        Edit.RebuildCliffs();
        Edit.CanTurn = format.Sections;
        History = new EditHistory(Edit);
        Selection = new CellSelection(Edit.Map.Width, Edit.Map.Height);
    }

    /// <summary>
    /// Builds the world of a map for editing.
    /// </summary>
    public static EditorSession Open(SimulationCatalog catalog, Sadk.Engine.Registry.Registry registry, LoadedMap map) =>
        new(map, EditorWorlds.Build(catalog, registry, map));

    /// <summary>
    /// The map as it was read (its package's reference, its parsed form, its script).
    /// </summary>
    public LoadedMap Loaded { get; }

    /// <summary>
    /// The parsed map the world was built from; its grids follow the world's in the map view (<c>MapChangeRelay</c>).
    /// </summary>
    public S2mMap Opened { get; }

    public World World { get; }
    public MapEditing Edit { get; }
    public EditHistory History { get; private set; }

    /// <summary>
    /// The cells the tools that work on a selection work on (map-editor.md §4.3, Select).
    /// </summary>
    public CellSelection Selection { get; }

    /// <summary>
    /// The map's format: what Save writes and what the editor offers (map-editor.md §6.4): at first the default
    /// (<see cref="MapFormats.Default"/>), set from the package the map was read from (<see cref="MapFormats.Of"/>) and by File, Set
    /// map format; <see cref="FormatChanged"/> tells the screen. The world's objects keep directions only in a format with sections
    /// (<see cref="MapEditing.CanTurn"/>).
    /// </summary>
    public MapFormat Format
    {
        get => format;
        set
        {
            if (value == format) return;
            format = value;
            Edit.CanTurn = value.Sections;
            FormatChanged?.Invoke();
        }
    }

    MapFormat format = MapFormats.Default;

    /// <summary>
    /// The map's format changed: what is offered as Remake format only is shown again.
    /// </summary>
    public event Action? FormatChanged;
}

/// <summary>
/// A map format the editor saves in (docs/remake/map-editor.md §6.4; <see cref="MapFormats.Registry"/>): its id (what the package's
/// manifest records as <c>mapFormat</c>, <see cref="MapFormats"/>), its name (a text key), its order in File, Set map format, what
/// the dialog says of it (<see cref="About"/>), what it holds of the remake's additions (one flag each; a format without one greys
/// out what needs it and says "Remake format only", and File, Set map format lists what of the map it would lose and takes that
/// off: <see cref="RemakeOnly"/>), whether the original game loads its maps (<see cref="OriginalClients"/>), and what Save writes
/// beside the package (<see cref="Write"/>). core.mapeditor's are <see cref="Remake"/> and <see cref="Original"/>; a mod adds one
/// the same way:
/// <code><![CDATA[
/// ctx.Register(MapFormats.Registry, new MapFormat("mymod.dng", "!mymod.format.dng", 300)
///     { About = "!mymod.format.dng.about", Write = save => MyDngFiles.Saving(save) });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed record MapFormat(string Id, string Text, int Order) : IEditorEntry
{
    /// <summary>
    /// What File, Set map format says of the format (a text key), or null.
    /// </summary>
    public string? About { get; init; }

    /// <summary>
    /// Whether it holds the map's mods, carried and required (§6.1), and the note of what the map uses of mods' content.
    /// </summary>
    public bool Mods { get; init; }

    /// <summary>
    /// Whether it holds C# map scripts (§6.2).
    /// </summary>
    public bool Scripts { get; init; }

    /// <summary>
    /// Whether it holds the map's own textures, sounds and ground looks (§4.4, §4.5) and the package's own assets.
    /// </summary>
    public bool OwnContent { get; init; }

    /// <summary>
    /// Whether it holds the environment's additions (partial zones, water colour, weather, time of day, §3.3); without them the
    /// environment is what the original's <c>.bin</c> holds.
    /// </summary>
    public bool EnvironmentAdditions { get; init; }

    /// <summary>
    /// Whether it holds the map's sections (<see cref="Sadk.Formats.Map.MapSection"/>: the placed buildings, ships and chests, the
    /// objects' directions, the fixed tribes, the named points, a mod's); without them the named points are kept in the editor's
    /// file (<see cref="Objects.NamedPointSidecar"/>).
    /// </summary>
    public bool Sections { get; init; }

    /// <summary>
    /// Whether it holds registry entries only a mod brings (textures, objects: <see cref="MapFormats.InOriginal"/>).
    /// </summary>
    public bool ModEntries { get; init; }

    /// <summary>
    /// Whether the original game loads its maps: the manifest says <c>originalClients="true"</c> and Check map runs the original's
    /// rules (<see cref="OriginalChecks"/>).
    /// </summary>
    public bool OriginalClients { get; init; }

    /// <summary>
    /// Whether it holds every addition of the remake: the parts flagged Remake-only (<see cref="EditorModeType.RemakeOnly"/>,
    /// <see cref="EditorDialogType.RemakeOnly"/>, <see cref="MenuItem.RemakeOnly"/>, <see cref="Objects.ObjectSection.RemakeOnly"/>)
    /// are offered only then.
    /// </summary>
    public bool Full => Mods && Scripts && OwnContent && EnvironmentAdditions && Sections && ModEntries;

    /// <summary>
    /// What Save writes beside the package (the Original format: the original's files, <see cref="OriginalFiles"/>): given the
    /// package just made, the action that writes it, run with the package's own write (<see cref="EditorMaps.Write(string, string, byte[], Action?)"/>);
    /// it may throw to refuse the save (an <see cref="IOException"/>, <see cref="InvalidDataException"/>); null writes nothing.
    /// </summary>
    public Func<FormatSave, Action?>? Write { get; init; }

    /// <summary>
    /// core.mapeditor's Remake format: a remake map package (<c>.sadkmap</c>) that holds everything (§6).
    /// </summary>
    public static MapFormat Remake { get; } = new(MapFormats.RemakeId, "!core.mapeditor.format.remake", 100)
    {
        About = "!core.mapeditor.format.remake.about",
        Mods = true, Scripts = true, OwnContent = true, EnvironmentAdditions = true, Sections = true, ModEntries = true,
    };

    /// <summary>
    /// core.mapeditor's Original format: the package without the remake's additions and the original's files beside it
    /// (<c>.s2m</c> with its companions, <see cref="OriginalFiles"/>), for the original game too.
    /// </summary>
    public static MapFormat Original { get; } = new(MapFormats.OriginalId, "!core.mapeditor.format.original", 200)
    {
        About = "!core.mapeditor.format.original.about", OriginalClients = true, Write = OriginalFiles.Saving,
    };
}

/// <summary>
/// What a format's <see cref="MapFormat.Write"/> is given when the map is saved: the session, the name the map is saved under, the
/// package's bytes as Save made them, the preview Save rendered (null when it failed) and how to tell the map maker something (the
/// status bar; a text key or plain text).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record FormatSave(EditorSession Session, string Name, byte[] Package, Godot.Image? Picture, Action<string> Say);

/// <summary>
/// A step of the editor's history that is not an edit of the world through <see cref="MapEditing"/> (map-editor.md §5): the
/// environment's values and zones, a resize that builds the world anew. It undoes and makes itself again, and updates what it
/// changed; the history keeps it in order with the world's edits (<see cref="EditHistory.Add(IHistoryStep)"/>).
/// </summary>
[ModApi(Since = "0.3")]
public interface IHistoryStep
{
    /// <summary>
    /// What the step is: a text key or a plain name.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The memory the step keeps, in bytes (it counts against <see cref="EditHistory.Limit"/>).
    /// </summary>
    long Bytes { get; }

    /// <summary>
    /// Takes the step back.
    /// </summary>
    void Undo();

    /// <summary>
    /// Makes the step again after <see cref="Undo"/>.
    /// </summary>
    void Redo();
}

/// <summary>
/// What <see cref="EditHistory.UndoEntry"/> took back or <see cref="EditHistory.RedoEntry"/> made again: its name, the world's
/// edit record when it was one, and its other step (an <see cref="IHistoryStep"/> alone, or one that joined the edit).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct HistoryEntry(string Name, EditRecord? Record, IHistoryStep? Step);

/// <summary>
/// The editor's history (map-editor.md §5): the edits made, to undo, and the ones undone, to redo: the world's edits
/// (<see cref="EditRecord"/>) and the other steps (<see cref="IHistoryStep"/>) in one order. It has no fixed number of steps:
/// it is bounded by the memory its entries take (<see cref="Limit"/>), the oldest going first, and it lasts until the editor
/// closes; saving does not clear it (<see cref="MarkSaved"/> only remembers where the saved map stands).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditHistory
{
    MapEditing edit;
    readonly List<(HistoryEntry Entry, long Serial)> done = new();
    readonly List<(HistoryEntry Entry, long Serial)> undone = new();
    readonly List<IHistoryStep> joining = new();
    long serial, saved;

    public EditHistory(MapEditing edit) => this.edit = edit;

    /// <summary>
    /// The world in set-up mode whose edits the history undoes and makes again: the session's at first; a step that builds the
    /// world anew (a resize, map-editor.md §3.5, §5) hands the history to the other world with <see cref="Rebind"/> when it is
    /// undone or made again, so the edits before it undo on the world they were made on.
    /// </summary>
    public MapEditing Editing => edit;

    /// <summary>
    /// The history's edits go to another world from now on (<see cref="Editing"/>).
    /// </summary>
    public void Rebind(MapEditing to) => edit = to;

    /// <summary>
    /// The most memory the kept entries may take, in bytes (a setting of the editor; 512 MiB at first).
    /// </summary>
    public long Limit { get; set; } = 512L << 20;

    /// <summary>
    /// The memory the kept entries take, in bytes.
    /// </summary>
    public long Bytes { get; private set; }

    public bool CanUndo => done.Count > 0;
    public bool CanRedo => undone.Count > 0;

    /// <summary>
    /// The entry that Undo takes back, or null.
    /// </summary>
    public HistoryEntry? Newest => done.Count > 0 ? done[^1].Entry : null;

    /// <summary>
    /// The name of the entry that Undo takes back, or null.
    /// </summary>
    public string? UndoName => done.Count > 0 ? done[^1].Entry.Name : null;

    /// <summary>
    /// The name of the entry that Redo makes again, or null.
    /// </summary>
    public string? RedoName => undone.Count > 0 ? undone[^1].Entry.Name : null;

    /// <summary>
    /// Whether the map differs from the one last saved (or opened).
    /// </summary>
    public bool Unsaved => (done.Count > 0 ? done[^1].Serial : 0) != saved;

    /// <summary>
    /// The history changed: an entry added, undone or redone, the map saved.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Keeps a closed edit (nothing for an edit that changed nothing); the entries undone before it can no longer be redone. The
    /// oldest entries go while the kept ones take more than <see cref="Limit"/>, the newest always stays.
    /// </summary>
    public void Add(EditRecord record)
    {
        IHistoryStep? joined = joining.Count switch { 0 => null, 1 => joining[0], _ => new Steps(joining.ToArray()) };
        joining.Clear();
        if (record.IsEmpty && joined is null) return;
        Keep(new HistoryEntry(record.Name, record.IsEmpty ? null : record, joined));
    }

    /// <summary>
    /// Keeps a step that is not an edit of the world, already made, as <see cref="Add(EditRecord)"/> keeps an edit. A step made
    /// while an edit of the world is open (<see cref="MapEditing.Open"/>: a Mirror's zones, a tool's change of the environment
    /// beside its world edit) joins that edit's entry when it is kept, so one Undo takes both back.
    /// </summary>
    public void Add(IHistoryStep step)
    {
        if (edit?.Open is not null) joining.Add(step);
        else Keep(new HistoryEntry(step.Name, null, step));
    }

    // the steps that joined one edit, undone in the reverse order
    sealed class Steps(IHistoryStep[] steps) : IHistoryStep
    {
        public IHistoryStep[] Inner => steps;
        public string Name => steps[0].Name;
        public long Bytes => steps.Sum(s => s.Bytes);
        public void Undo()
        {
            for (int i = steps.Length - 1; i >= 0; i--) steps[i].Undo();
        }
        public void Redo()
        {
            foreach (var s in steps) s.Redo();
        }
    }

    static long BytesOf(HistoryEntry e) => (e.Record?.Bytes ?? 0) + (e.Step?.Bytes ?? 0);

    /// <summary>
    /// The steps the history keeps, to undo and to redo, a joined edit's one by one (the editor's world drops,
    /// <see cref="EditorWorldDrops"/>).
    /// </summary>
    internal IEnumerable<IHistoryStep> KeptSteps() => done.Concat(undone).SelectMany(e => Flat(e.Entry.Step));

    /// <summary>
    /// Told the steps that left the history (the undone ones a new entry gave up, the oldest over <see cref="Limit"/>): the
    /// editor lets go of the worlds they held (<see cref="EditorWorldDrops"/>).
    /// </summary>
    internal Action<IReadOnlyList<IHistoryStep>>? Discarded { get; set; }

    static IEnumerable<IHistoryStep> Flat(IHistoryStep? step) => step switch
    {
        null => [],
        Steps joined => joined.Inner,
        _ => [step],
    };

    void Keep(HistoryEntry entry)
    {
        List<IHistoryStep>? left = null;
        foreach (var (e, _) in undone)
        {
            Bytes -= BytesOf(e);
            (left ??= new()).AddRange(Flat(e.Step));
        }
        undone.Clear();
        done.Add((entry, ++serial));
        Bytes += BytesOf(entry);
        while (Bytes > Limit && done.Count > 1)
        {
            Bytes -= BytesOf(done[0].Entry);
            (left ??= new()).AddRange(Flat(done[0].Entry.Step));
            done.RemoveAt(0);
        }
        if (left is { Count: > 0 }) Discarded?.Invoke(left);
        Changed?.Invoke();
    }

    /// <summary>
    /// Undoes the last entry kept; null when there is none.
    /// </summary>
    public HistoryEntry? UndoEntry()
    {
        if (done.Count == 0) return null;
        var last = done[^1];
        done.RemoveAt(done.Count - 1);
        // a joined step was made inside the edit: taken back first, made again last
        last.Entry.Step?.Undo();
        if (last.Entry.Record is { } r) edit.Undo(r);
        undone.Add(last);
        Changed?.Invoke();
        return last.Entry;
    }

    /// <summary>
    /// Makes the last undone entry again; null when there is none.
    /// </summary>
    public HistoryEntry? RedoEntry()
    {
        if (undone.Count == 0) return null;
        var next = undone[^1];
        undone.RemoveAt(undone.Count - 1);
        if (next.Entry.Record is { } r) edit.Redo(r);
        next.Entry.Step?.Redo();
        done.Add(next);
        Changed?.Invoke();
        return next.Entry;
    }

    /// <summary>
    /// Undoes the last entry kept (<see cref="UndoEntry"/>) and returns its record when it was an edit of the world; null when
    /// there is none or it was another step.
    /// </summary>
    public EditRecord? Undo() => UndoEntry()?.Record;

    /// <summary>
    /// Makes the last undone entry again (<see cref="RedoEntry"/>) and returns its record when it was an edit of the world; null
    /// when there is none or it was another step.
    /// </summary>
    public EditRecord? Redo() => RedoEntry()?.Record;

    /// <summary>
    /// Something the history does not keep changed the map (its script files, written in another program): it is unsaved until
    /// <see cref="MarkSaved"/>.
    /// </summary>
    public void Touch()
    {
        saved = -1;
        Changed?.Invoke();
    }

    /// <summary>
    /// The map was saved as it stands now.
    /// </summary>
    public void MarkSaved()
    {
        saved = done.Count > 0 ? done[^1].Serial : 0;
        Changed?.Invoke();
    }
}

/// <summary>
/// A set of cells (map-editor.md §4.3, Select): what Select made and what the tools that work on a selection work on. Empty means
/// no selection (the tools then work on the whole map).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class CellSelection
{
    readonly bool[] cells;

    public CellSelection(int width, int height)
    {
        Width = width;
        Height = height;
        cells = new bool[width * height];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// How many cells are selected.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// The rectangle around the selected cells (empty: none).
    /// </summary>
    public GridRect Bounds { get; private set; } = GridRect.Empty;

    public bool IsEmpty => Count == 0;

    /// <summary>
    /// The selection changed.
    /// </summary>
    public event Action? Changed;

    public bool Contains(MapPos c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height && cells[c.Y * Width + c.X];

    /// <summary>
    /// Adds the cells (<paramref name="on"/>) or takes them away; cells outside the map are skipped.
    /// </summary>
    public void Set(IEnumerable<MapPos> which, bool on)
    {
        bool changed = false;
        foreach (var c in which)
        {
            if (c.X < 0 || c.Y < 0 || c.X >= Width || c.Y >= Height) continue;
            ref bool at = ref cells[c.Y * Width + c.X];
            if (at == on) continue;
            at = on;
            Count += on ? 1 : -1;
            changed = true;
        }
        if (!changed) return;
        Measure();
        Changed?.Invoke();
    }

    /// <summary>
    /// Selects nothing.
    /// </summary>
    public void Clear()
    {
        if (Count == 0) return;
        Array.Clear(cells);
        Count = 0;
        Bounds = GridRect.Empty;
        Changed?.Invoke();
    }

    /// <summary>
    /// The selected cells, row by row.
    /// </summary>
    public IEnumerable<MapPos> Cells()
    {
        var b = Bounds;
        if (b.IsEmpty) yield break;
        for (int y = b.Y0; y <= b.Y1; y++)
            for (int x = b.X0; x <= b.X1; x++)
                if (cells[y * Width + x]) yield return new MapPos(x, y);
    }

    void Measure()
    {
        var b = GridRect.Empty;
        if (Count > 0)
            for (int i = 0; i < cells.Length; i++)
                if (cells[i]) b = b.Include(i % Width, i / Width);
        Bounds = b;
    }
}
