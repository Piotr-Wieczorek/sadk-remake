using System.IO.Compression;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Rendering;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// The File menu of the open editor (docs/remake/map-editor.md §3, File): New, Open, Save, Save as, Render map, the maps opened
/// last and the question about unsaved changes before a map is left.
/// </summary>
public sealed partial class EditorView
{
    bool saving;
    readonly List<Action> afterSaving = new();

    /// <summary>
    /// The control the editor's screen and dialogs go under; null when the map did not open.
    /// </summary>
    Control? Ui { get; set; }

    // a map read from its package for editing, with what the package keeps beside the map (the editor's file)
    EditorSession OpenPackage(SimulationCatalog catalog, RenderContext rc, string path)
    {
        var loaded = MatchMaps.Load(rc.Vfs, rc.Registry, path);
        var session = EditorSession.Open(catalog, rc.Registry, loaded);
        session.PackagePath = loaded.Ref.Path;
        if (rc.Vfs.Find(loaded.Ref.Path) is { } entry)
        {
            var bytes = rc.Vfs.ReadAllBytes(entry);
            session.SidecarRead = MapPackages.ReadEditorXml(bytes);
            session.Format = MapFormats.OfPackage(bytes);
            OpenMods(session, bytes);
            Objects.NamedPointSidecar.Import(session);
        }
        return session;
    }

    // after the view entered the tree: the parts that follow the map
    void ViewReady()
    {
        if (Context is not { } c) return;
        ReadyTools(c);
        SayKeptSections(c);
        OpenScripts(c);
        ShowPendingImport(c);
    }

    // the dynamic menu entries, before the screen is built (so no rebuild): the maps opened last, Move to's players
    void PutMenus(EditorSession session)
    {
        PutRecent();
        PutMoveTo(session.Edit.Map.Info.StartPositions.Count);
    }

    // ── New ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// File, New: an empty map (<see cref="NewMaps"/>), after asking about unsaved changes; without a size the dialog asks for
    /// the size, the ground, the height and the name. The editor opens on the new map as on a read one (its session put aside and
    /// taken up again), with the mode and the overlays kept.
    /// </summary>
    public void New(NewMapParams p) => AskUnsaved(() =>
    {
        if (p.Width > 0 && p.Height > 0) MakeNew(p);
        else NewDialog();
    });

    void MakeNew(NewMapParams p)
    {
        if (Context is not { } c) return;
        if (c.Mod.Simulation is not { } catalog) return;
        var registry = c.Registry;
        int ground = p.Ground is { Length: > 0 } key && registry.TryGet(BaseKinds.Pattern, key, out var chosen)
            ? chosen.Id
            : NewMaps.Grounds(registry) is { Count: > 0 } grounds ? grounds[0].Id : 0;
        var name = EditorMaps.Sanitize(p.Name ?? Locale.Fetch("!core.mapeditor.file.untitled"));
        if (name.Length == 0) name = "map";
        EditorSession session;
        try { session = NewMaps.Session(catalog, registry, NewMaps.Create(registry, name, p.Width, p.Height, ground, p.Elevation, c.TribeSetup)); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            c.Say(e.Message);
            return;
        }
        mod.Stash(new EditorStash(session, c.ModeId, OverlaysShown.ToList(), null, back, null));
        intents.Emit(Intent.Parse("core.mapeditor.open?resume=true"));
    }

    void NewDialog()
    {
        if (Ui is null || Context is not { } c) return;
        var d = new ConfirmationDialog { Title = Locale.Fetch("!core.mapeditor.file.newtitle"), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        var grid = new GridContainer { Columns = 2 };
        d.AddChild(grid);
        var name = new LineEdit { Text = Locale.Fetch("!core.mapeditor.file.untitled"), SelectAllOnFocus = true };
        // the sizes in steps of the renderer's blocks; the bounds are the dialog's (a map's size has no limit in the format)
        SpinBox Size(int value) => new() { MinValue = 16, MaxValue = 1024, Step = MapGeometry.BlockCells, Value = value };
        var width = Size(128);
        var height = Size(128);
        var ground = new OptionButton { AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        var grounds = NewMaps.Grounds(c.Registry);
        foreach (var g in grounds) ground.AddItem(g.Definition is PatternDef pd && pd.Name.Length > 0 ? $"{pd.Name} ({g.Key})" : g.Key);
        var elevation = new SpinBox { MinValue = -20000, MaxValue = 20000, Step = 10, Value = 0 };
        void Row(string label, Control control)
        {
            grid.AddChild(new Label { Text = Locale.Fetch(label) });
            control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            grid.AddChild(control);
        }
        Row("!core.mapeditor.file.name", name);
        Row("!core.mapeditor.file.width", width);
        Row("!core.mapeditor.file.height", height);
        Row("!core.mapeditor.file.ground", ground);
        Row("!core.mapeditor.file.elevation", elevation);
        d.Confirmed += () => MakeNew(new NewMapParams((int)width.Value, (int)height.Value,
            ground.Selected >= 0 && ground.Selected < grounds.Count ? grounds[ground.Selected].Key : null, name.Text, (int)elevation.Value));
        EditorDialogs.Show(Ui, d, new Vector2I(460, 0));
    }

    // ── Open ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// File, Open: the map package at once (its logical path or name), or the list of every map package (the converted
    /// installation's, the mods', the saved ones), after asking about unsaved changes.
    /// </summary>
    public void OpenMap(string? map) => AskUnsaved(() =>
    {
        if (map is { Length: > 0 }) Reopen(map);
        else OpenDialog();
    });

    /// <summary>
    /// File, one of the maps opened last (0 the latest).
    /// </summary>
    public void OpenRecent(int index)
    {
        if (Context is not { } c) return;
        var recent = EditorSettings.RecentMaps(c.Mod.Settings);
        if (index >= 0 && index < recent.Count) OpenMap(recent[index]);
    }

    // the editor again on another map, in the same mode and with the same way back
    void Reopen(string map)
    {
        var q = $"core.mapeditor.open?map={Uri.EscapeDataString(map)}";
        if (Context?.ModeId is { } mode) q += $"&mode={Uri.EscapeDataString(mode)}";
        if (back is not null) q += $"&back={Uri.EscapeDataString(back)}";
        intents.Emit(Intent.Parse(q));
    }

    // every map package of the file system by name, with its title where the package gives one
    void OpenDialog()
    {
        if (Ui is null || Context is not { } c) return;
        var vfs = c.Render.Vfs;
        var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var f in Core.Game.Rendering.FreeGame.FreeGameMaps.List(vfs, Locale.Language, Locale.Current?.BaseLanguage ?? "", Locale.Fetch))
                titles[f.Path] = f.Title;
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { GD.PushWarning($"core.mapeditor: map titles: {e.Message}"); }
        var maps = vfs.Enumerate(AssetKinds.Map).Where(e => e.Layer.Name != TestPlayMaps.LayerName).Select(e => (e.Path, e.Layer.Name))
            .OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var d = new ConfirmationDialog { Title = Locale.Fetch("!core.mapeditor.file.opentitle"), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        var box = new VBoxContainer();
        d.AddChild(box);
        var filter = new LineEdit { PlaceholderText = Locale.Fetch("!core.mapeditor.file.filter") };
        var list = new ItemList { CustomMinimumSize = new Vector2(0, 360), SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        box.AddChild(filter);
        box.AddChild(list);
        string saved = Locale.Fetch("!core.mapeditor.file.saved");
        void Fill()
        {
            list.Clear();
            foreach (var (path, layer) in maps)
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var text = titles.TryGetValue(path, out var t) && t != name ? $"{name} — {t}" : name;
                if (layer == EditorMaps.LayerName) text += $" ({saved})";
                if (filter.Text.Length > 0 && !text.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)) continue;
                int i = list.AddItem(text);
                list.SetItemMetadata(i, path);
                list.SetItemTooltip(i, path);
                if (string.Equals(path, c.Session.PackagePath, StringComparison.OrdinalIgnoreCase)) list.Select(i);
            }
        }
        filter.TextChanged += _ => Fill();
        Fill();
        void Take()
        {
            var at = list.GetSelectedItems();
            if (at.Length == 0) return;
            d.Hide();
            Reopen(list.GetItemMetadata(at[0]).AsString());
        }
        list.ItemActivated += _ => Take();
        d.Confirmed += Take;
        EditorDialogs.Show(Ui, d, new Vector2I(560, 480));
        filter.GrabFocus();
    }

    // ── Save, Save as ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// File, Save (Ctrl + S): the map under its name; a new map asks for one first (Save as). <paramref name="after"/> runs when
    /// the map is written (Exit after the unsaved changes' Save).
    /// </summary>
    public void Save(Action? after)
    {
        if (Context is not { } c) return;
        if (c.Session.IsNew) SaveAs(null, after);
        else Write(c.Session.Name, after);
    }

    /// <summary>
    /// File, Save as (Ctrl + Shift + S): the map under a new name (asked for when none is given; an existing map of that name is
    /// replaced after asking). A map saved under another name is another map: it gets its own identity (map-format.md §7 X18,
    /// a new UUID).
    /// </summary>
    public void SaveAs(string? name, Action? after = null)
    {
        if (Context is not { } c || Ui is null) return;
        if (name is null)
        {
            EditorDialogs.AskText(Ui, "!core.mapeditor.file.saveastitle", "!core.mapeditor.file.name", c.Session.Name, text =>
            {
                var clean = EditorMaps.Sanitize(text);
                if (clean.Length == 0) return;
                if (File.Exists(EditorMaps.FileOf(clean)) && clean != c.Session.Name)
                    EditorDialogs.Confirm(Ui, string.Format(Locale.Fetch("!core.mapeditor.file.replace"), clean), () => Write(clean, after));
                else Write(clean, after);
            });
            return;
        }
        name = EditorMaps.Sanitize(name);
        if (name.Length == 0)
        {
            c.Say("!core.mapeditor.file.noname");
            return;
        }
        Write(name, after);
    }

    // the save (map-editor.md §6, version 1): the original editor's recomputation before a save inside an undoable edit
    // (MapEditing.RefreshForSave), the world's map part, the preview drawn, the package written into the saved maps' folder
    void Write(string name, Action? after)
    {
        if (Context is not { } c || saving) return;
        var s = c.Session;
        if (s.Edit.Open is not null)
        {
            c.Say("!core.mapeditor.file.editopen");
            return;
        }
        saving = true;
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.saving"), name));
        c.BeginEdit("!core.mapeditor.file.refresh");
        s.Edit.RefreshForSave();
        c.EndEdit();
        // a map saved under another name than the one it was read or last saved under is another map; the session takes the new
        // identity only once the save has written (Finish)
        var identity = !s.IsNew && name != s.Name ? NewMaps.NewGuid() : s.Identity;
        var editor = MapPackages.EditorXml(c);
        MapPicture.Render(this, c, MapPicture.PreviewSide, MapPicture.PreviewSide, false, image =>
        {
            try { Finish(c, name, identity, image?.SavePngToBuffer(), editor, after, image); }
            finally
            {
                saving = false;
                var waiting = afterSaving.ToList();
                afterSaving.Clear();
                foreach (var a in waiting) a();
            }
        });
    }

    void Finish(EditorContext c, string name, byte[]? identity, byte[]? preview, XElement? editor, Action? after, Image? picture = null)
    {
        var s = c.Session;
        try
        {
            var bytes = PackageBytes(c, name, preview, editor, identity);
            // the Original format: the original's files beside the package (map-editor.md §6.4, EditorView.Format.cs), made before
            // anything is written and written with the package as one operation
            var original = s.Format == MapFormat.Original ? PrepareOriginal(c, name, bytes, picture) : null;
            var file = EditorMaps.Write(name, bytes, original);
            AllowOwnCode(s, EditorMaps.LogicalPath(name), bytes);
            EditorMaps.Mount(c.Render.Vfs);
            s.Identity = identity;
            s.Name = name;
            s.PackagePath = EditorMaps.LogicalPath(name);
            s.IsNew = false;
            s.History.MarkSaved();
            EditorSettings.Remember(c.Mod.Settings, s.PackagePath);
            PutRecent();
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.savedto"), name, bytes.Length / 1024));
            GD.Print($"core.mapeditor: saved {s.PackagePath} ({bytes.Length} bytes) to {file}");
            ScriptsSaved(c);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.savefailed"), name, e.Message));
            GD.PrintErr($"core.mapeditor: saving {name} failed: {e.Message}");
            return;
        }
        after?.Invoke();
    }

    /// <summary>
    /// The package of the map as it stands, under a name (Save, test play): the world's map part with the session's identity,
    /// what the package it was read from carries beside the map, the editor's file and the preview.
    /// </summary>
    internal static byte[] PackageBytes(EditorContext c, string name, byte[]? preview, XElement? editor, byte[]? identity = null)
    {
        var s = c.Session;
        var map = EditorWorlds.ExportMap(s.World, s.Opened);
        if ((identity ?? s.Identity) is { } id)
        {
            map.Info.Guid = id;
            map.Info.GuidValid = true;
        }
        IReadOnlyDictionary<string, byte[]> companions = new Dictionary<string, byte[]>();
        XElement? previous = null;
        if (s.PackagePath is { } path && c.Render.Vfs.Find(path) is { } entry)
        {
            var old = c.Render.Vfs.ReadAllBytes(entry);
            companions = MapPackages.Companions(old, Path.GetFileNameWithoutExtension(path), name);
            using var zip = new ZipArchive(new MemoryStream(old), ZipArchiveMode.Read);
            if (zip.GetEntry("map.xml") is { } manifest)
            {
                using var stream = manifest.Open();
                previous = XDocument.Load(stream).Root;
            }
        }
        companions = s.WithScripts(s.WithReplacedFiles(companions));
        // the map's mods are the session's (Edit, Mods of this map), not those of the file it was read from
        var files = companions.Where(f => !f.Key.StartsWith(Sadk.Engine.Mods.MapBrings.ModsFolder, StringComparison.OrdinalIgnoreCase))
            .Concat(s.Mods.Files).ToDictionary(f => f.Key, f => f.Value);
        var content = ModUses.ToNote(s.Edit, c.Mod.Simulation, map, s.Loaded.Content);
        return MapPackages.Build(name, map, preview, editor, files, previous, s.Format, s.Mods.RequiredXml(), content);
    }

    // ── Unsaved changes ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Runs <paramref name="then"/> at once when the map has no unsaved changes; else asks: Save (then it), Don't save (it at
    /// once) or Cancel (nothing). While a save is being written (its preview takes a few frames), it asks when the save is done.
    /// </summary>
    void AskUnsaved(Action then)
    {
        if (saving)
        {
            afterSaving.Add(() => AskUnsaved(then));
            return;
        }
        Context?.Session.ReadScriptFolder();
        if (Context is not { } c || Ui is null || !c.Session.History.Unsaved)
        {
            then();
            return;
        }
        EditorDialogs.Unsaved(Ui, c.Session.Name, () => Save(then), then);
    }

    // ── The maps opened last ─────────────────────────────────────────────────────────────────────────────────────────

    const string RecentPrefix = "core.mapeditor.file.recent.";

    // File's entries of the maps opened last, between Render map and Exit editor
    void PutRecent()
    {
        if (modContext?.Settings is not { } settings) return;
        var recent = EditorSettings.RecentMaps(settings);
        mod.ReplaceMenuItems(RecentPrefix, recent.Select((path, i) => new MenuItem(RecentPrefix + i, "file", RecentText(path, i),
            "core.mapeditor.recent", $"index={i}", 750 + i, Separator: i == 0)).ToList());
    }

    static string RecentText(string path, int index) => $"{index + 1}  {Path.GetFileNameWithoutExtension(path)}";

    // ── Render map (§3.1) ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// File, Render map (§3.1): the whole map from above at a resolution, into a PNG file, with or without the overlays shown;
    /// without a file the dialog asks (its values remembered in the editor's settings).
    /// </summary>
    public void RenderMap(RenderParams p)
    {
        if (Context is not { } c) return;
        var settings = c.Mod.Settings;
        int width = p.Width > 0 ? p.Width : EditorSettings.Number(settings, EditorSettings.RenderWidth, 2048);
        int height = p.Height > 0 ? p.Height : EditorSettings.Number(settings, EditorSettings.RenderHeight, 2048);
        if (p.File is not { Length: > 0 } file)
        {
            RenderDialog(c, width, height, p.Overlays);
            return;
        }
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.rendering"), width, height));
        MapPicture.Render(this, c, width, height, p.Overlays, image =>
        {
            if (image is null)
            {
                c.Say("!core.mapeditor.file.renderfailed");
                return;
            }
            try
            {
                if (Path.GetDirectoryName(Path.GetFullPath(file)) is { } dir) Directory.CreateDirectory(dir);
                var error = image.SavePng(file);
                if (error != Error.Ok) throw new IOException(error.ToString());
                EditorSettings.Put(settings, EditorSettings.RenderFile, file);
                EditorSettings.Put(settings, EditorSettings.RenderWidth, width);
                EditorSettings.Put(settings, EditorSettings.RenderHeight, height);
                c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.rendered"), file, image.GetWidth(), image.GetHeight()));
                GD.Print($"core.mapeditor: rendered {file} ({image.GetWidth()} × {image.GetHeight()})");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.savefailed"), file, e.Message));
            }
        });
    }

    void RenderDialog(EditorContext c, int width, int height, bool overlays)
    {
        if (Ui is null) return;
        var last = EditorSettings.Text(c.Mod.Settings, EditorSettings.RenderFile);
        var folder = last.Length > 0 && Path.GetDirectoryName(last) is { Length: > 0 } dir ? dir : Path.Combine(Sadk.Engine.UserData.Root, "renders");
        var d = new ConfirmationDialog { Title = Locale.Fetch("!core.mapeditor.file.rendertitle"), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        var grid = new GridContainer { Columns = 2 };
        d.AddChild(grid);
        // the map's aspect: the box of the corner cells, as the picture is drawn
        var g = c.Geometry;
        var a = g.CellCenter(new MapPos(0, 0));
        var b = g.CellCenter(new MapPos(c.Map.Width - 1, c.Map.Height - 1));
        float aspect = MathF.Abs(b.X - a.X) / MathF.Max(MathF.Abs(b.Z - a.Z), 0.001f);
        var w = new SpinBox { MinValue = 16, MaxValue = MapPicture.MaxSide, Value = width };
        var h = new SpinBox { MinValue = 16, MaxValue = MapPicture.MaxSide, Value = height };
        var linked = new CheckBox { Text = Locale.Fetch("!core.mapeditor.file.linked"), ButtonPressed = true };
        bool busy = false;
        w.ValueChanged += v => { if (linked.ButtonPressed && !busy) { busy = true; h.Value = Math.Round(v / aspect); busy = false; } };
        h.ValueChanged += v => { if (linked.ButtonPressed && !busy) { busy = true; w.Value = Math.Round(v * aspect); busy = false; } };
        h.Value = Math.Round(width / aspect);
        var file = new LineEdit { Text = Path.Combine(folder, c.Session.Name + ".png") };
        var browse = new Button { Text = "…" };
        var fileRow = new HBoxContainer();
        file.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fileRow.AddChild(file);
        fileRow.AddChild(browse);
        browse.Pressed += () =>
        {
            var fd = new FileDialog
            {
                Access = FileDialog.AccessEnum.Filesystem, FileMode = FileDialog.FileModeEnum.SaveFile, Filters = ["*.png"],
                CurrentPath = file.Text, UseNativeDialog = false,
            };
            fd.FileSelected += f => file.Text = f;
            EditorDialogs.Show(Ui, fd, new Vector2I(720, 480));
        };
        var withOverlays = new CheckBox { Text = Locale.Fetch("!core.mapeditor.file.withoverlays"), ButtonPressed = overlays };
        void Row(string label, Control control)
        {
            grid.AddChild(new Label { Text = Locale.Fetch(label) });
            control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            grid.AddChild(control);
        }
        Row("!core.mapeditor.file.width", w);
        Row("!core.mapeditor.file.height", h);
        Row("", linked);
        Row("!core.mapeditor.file.file", fileRow);
        Row("", withOverlays);
        d.Confirmed += () => RenderMap(new RenderParams((int)w.Value, (int)h.Value, file.Text, withOverlays.ButtonPressed));
        EditorDialogs.Show(Ui, d, new Vector2I(560, 0));
    }
}
