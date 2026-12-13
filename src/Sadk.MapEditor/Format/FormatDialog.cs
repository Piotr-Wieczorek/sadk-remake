using Core.Game.Editing;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// File, Set map format (<c>core.mapeditor.format</c>, docs/remake/map-editor.md §3 File, §6.4): Remake or Original, what Save
/// writes. Setting a map to Original lists what it has that only the Remake format holds (<see cref="RemakeOnly"/>): each texture
/// or object only a mod brings with a base replacement to choose (a texture must get one; an object may be removed), and the
/// package's parts the original files do not carry and what the map's sections hold (<see cref="MapSectionParts"/>: the objects
/// only the Remake format has, the fixed tribes, the parts of mods that are not loaded), each saying what becomes of it. Apply
/// makes the replacements, takes the sections' content off the map and changes the format in one undo step (Undo sets the format back too). The remake's own: the original's editor has one format.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class FormatDialog(EditorContext c) : EditDialog(c, "!core.mapeditor.format.title")
{
    public const string DialogId = "core.mapeditor.format";

    OptionButton? choice;
    VBoxContainer? survey;
    readonly List<(RemakeOnlyUse Use, OptionButton Choice, List<RegistryEntry?> Options)> rows = new();

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override string ApplyText => "!core.mapeditor.format.set";
    protected override Vector2I Size => new(560, 520);

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        choice = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        choice.AddItem(Locale.Fetch("!core.mapeditor.format.remake"), (int)MapFormat.Remake);
        choice.AddItem(Locale.Fetch("!core.mapeditor.format.original"), (int)MapFormat.Original);
        choice.Select(Context.Session.Format == MapFormat.Original ? 1 : 0);
        choice.ItemSelected += _ => Fill();
        box.AddChild(DialogRows.Grid(("!core.mapeditor.format.choice", choice)));
        survey = new VBoxContainer();
        box.AddChild(survey);
        Fill();
        return box;
    }

    MapFormat Chosen => choice?.Selected == 1 ? MapFormat.Original : MapFormat.Remake;

    // the explanation of the chosen format, and for Original what the map has that only the Remake format holds
    void Fill()
    {
        if (survey is null) return;
        foreach (var child in survey.GetChildren()) child.QueueFree();
        rows.Clear();
        Label Text(string text) => new()
        {
            Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        survey.AddChild(Text(Locale.Fetch(Chosen == MapFormat.Original ? "!core.mapeditor.format.original.about" : "!core.mapeditor.format.remake.about")));
        if (Chosen != MapFormat.Original) return;
        var found = Survey(Context);
        if (found.IsEmpty)
        {
            survey.AddChild(Text(Locale.Fetch("!core.mapeditor.format.nothing")));
            return;
        }
        survey.AddChild(new HSeparator());
        survey.AddChild(Text(Locale.Fetch("!core.mapeditor.format.found")));
        var grid = new GridContainer { Columns = 2 };
        survey.AddChild(grid);
        foreach (var use in found.Uses)
        {
            grid.AddChild(Text(string.Format(Locale.Fetch("!core.mapeditor.format.use"), KindName(use.Kind),
                MapDataLayers.Name(Context.Registry, use.Kind, use.Entry.Id), use.Entry.Owner, use.Count)));
            var options = new List<RegistryEntry?>();
            var pick = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            if (!use.NeedsReplacement)
            {
                pick.AddItem(Locale.Fetch("!core.mapeditor.format.remove"));
                options.Add(null);
            }
            foreach (var e in RemakeOnly.Replacements(Context.Registry, use, Context.Mod.Simulation))
            {
                pick.AddItem(MapDataLayers.Name(Context.Registry, use.Kind, e.Id));
                options.Add(e);
            }
            int first = options.IndexOf(DefaultReplacement(Context, use));
            if (first >= 0) pick.Select(first);
            grid.AddChild(pick);
            rows.Add((use, pick, options));
        }
        foreach (var use in found.Sections)
            survey.AddChild(Text("· " + string.Format(Locale.Fetch(use.Text), use.Count, Locale.Localize(use.Name), use.Owner)));
        foreach (var (key, argument) in found.Notes)
            survey.AddChild(Text("· " + string.Format(Locale.Fetch(key), argument)));
    }

    static string KindName(string kind) => Locale.Fetch($"!core.mapeditor.format.kind.{kind}");

    protected override string? Apply(EditScope where)
    {
        var swaps = new Dictionary<RegistryEntry, RegistryEntry?>();
        foreach (var (use, pick, options) in rows)
            if (pick.Selected >= 0 && pick.Selected < options.Count) swaps[use.Entry] = options[pick.Selected];
        var said = Set(Context, Chosen, swaps);
        Fill();
        return said;
    }

    /// <summary>
    /// The survey of the open map (<see cref="RemakeOnly.Survey"/>).
    /// </summary>
    public static RemakeOnly Survey(EditorContext c)
    {
        var s = c.Session;
        byte[]? package = s.PackagePath is { } path && c.Render.Vfs.Find(path) is { } entry ? c.Render.Vfs.ReadAllBytes(entry) : null;
        var found = RemakeOnly.Survey(s.Edit, c.Mod.Simulation, package, c.Snapshot, s.Mods);
        foreach (var script in s.ReadScriptFolder()) found.Notes.Add(("!core.mapeditor.scripts.remakeonly", script.Name["script/".Length..]));
        // the open environment's remake parts (map-editor.md §3.3)
        found.Notes.AddRange(EnvironmentFormat.Notes(s.Environment?.Env));
        if (s.Edit.Open is null) found.Sections.AddRange(MapSectionParts.Survey(c));
        return found;
    }

    /// <summary>
    /// A use's replacement until the user chooses one: for a texture the first base texture with the same ground flags (blocked,
    /// building, mining, ship ground; else the first base texture), for an object nothing (removed).
    /// </summary>
    public static RegistryEntry? DefaultReplacement(EditorContext c, RemakeOnlyUse use)
    {
        if (!use.NeedsReplacement) return null;
        var options = RemakeOnly.Replacements(c.Registry, use, c.Mod.Simulation).ToList();
        if (use.Entry.Definition is Sadk.Engine.Content.PatternDef p)
            foreach (var e in options)
                if (e.Definition is Sadk.Engine.Content.PatternDef o && o.Blocked == p.Blocked && o.ForBuilding == p.ForBuilding
                    && o.ForMining == p.ForMining && o.ForShip == p.ForShip) return e;
        return options.FirstOrDefault();
    }

    /// <summary>
    /// Sets the map's format; to Original with the replacements (each use of <paramref name="swaps"/>' keys replaced by its value
    /// or removed; a use missing from it gets <see cref="DefaultReplacement"/>) and without what only the map's sections hold
    /// (<see cref="MapSectionParts.Drop"/>). All of it and the change of format are one undo step. Returns what to say.
    /// </summary>
    public static string Set(EditorContext c, MapFormat format, IReadOnlyDictionary<RegistryEntry, RegistryEntry?>? swaps = null)
    {
        var s = c.Session;
        if (format == s.Format) return Locale.Fetch("!core.mapeditor.format.same");
        if (s.Edit.Open is not null) return Locale.Fetch("!core.mapeditor.file.editopen");
        var all = new Dictionary<RegistryEntry, RegistryEntry?>();
        if (format == MapFormat.Original)
            foreach (var use in Survey(c).Uses)
                all[use.Entry] = swaps is not null && swaps.TryGetValue(use.Entry, out var to) ? to : DefaultReplacement(c, use);
        c.BeginEdit("!core.mapeditor.format.title");
        int changed;
        try
        {
            changed = RemakeOnly.Replace(s.Edit, all);
            if (format == MapFormat.Original) changed += MapSectionParts.Drop(c);
            // the environment as the .bin holds it, in the same step (map-editor.md §3.3)
            if (format == MapFormat.Original && EnvironmentFormat.ToOriginal(s)) changed++;
            var change = new FormatChange(s, s.Format, format);
            s.Edit.Note(change);
            change.Redo(s.World);
            // the original loads no mods (map-editor.md §6.4): they leave the map, and Undo brings them back
            if (format == MapFormat.Original) s.SetMods(MapMods.None);
        }
        catch
        {
            s.Edit.Undo(s.Edit.End());
            throw;
        }
        c.EndEdit();
        return string.Format(Locale.Fetch("!core.mapeditor.format.done"), Locale.Fetch($"!core.mapeditor.format.{MapFormats.Name(format)}"), changed);
    }

    /// <summary>
    /// The change of a session's format as a step of an edit, so Undo and Redo set it back and again.
    /// </summary>
    sealed class FormatChange(EditorSession session, MapFormat before, MapFormat after) : IEditChange
    {
        public void Undo(Sadk.Engine.Simulation.World world) => session.Format = before;
        public void Redo(Sadk.Engine.Simulation.World world) => session.Format = after;
    }
}
