using Core.Game.Editing;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// File, Set map format (<c>core.mapeditor.format</c>, docs/remake/map-editor.md §3 File, §6.4): one of the registered formats
/// (<see cref="MapFormats.Registry"/>: Remake, Original, a mod's), what Save writes. Setting a map to a format that lacks some of the
/// remake's additions lists what of the map it lacks (<see cref="RemakeOnly"/>): each texture or object only a mod brings with a
/// base replacement to choose (a texture must get one; an object may be removed), and the package's parts the format does not
/// carry and what the map's sections hold (<see cref="MapSectionParts"/>: the objects only the Remake format has, the fixed tribes,
/// the parts of mods that are not loaded), each saying what becomes of it. Apply makes the replacements, takes what the format has
/// no place for off the map and changes the format in one undo step (Undo sets the format back too). The remake's own: the
/// original's editor has one format.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class FormatDialog(EditorContext c) : EditDialog(c, "!core.mapeditor.format.title")
{
    public const string DialogId = "core.mapeditor.format";

    OptionButton? choice;
    VBoxContainer? survey;
    IReadOnlyList<MapFormat> formats = [];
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
        formats = MapFormats.Registry.All();
        foreach (var f in formats) choice.AddItem(Locale.Fetch(f.Text));
        choice.Select(Math.Max(0, formats.ToList().FindIndex(f => f.Id == Context.Session.Format.Id)));
        choice.ItemSelected += _ => Fill();
        box.AddChild(DialogRows.Grid(("!core.mapeditor.format.choice", choice)));
        survey = new VBoxContainer();
        box.AddChild(survey);
        Fill();
        return box;
    }

    MapFormat Chosen => choice is { } c && c.Selected >= 0 && c.Selected < formats.Count ? formats[c.Selected] : Context.Session.Format;

    // the explanation of the chosen format, and for one that lacks some of the remake's additions what of the map it lacks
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
        var chosen = Chosen;
        if (chosen.About is { } about) survey.AddChild(Text(Locale.Fetch(about)));
        if (chosen.Full) return;
        var found = Survey(Context, chosen);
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
    /// The survey of the open map (<see cref="RemakeOnly.Survey"/>): what of it a format lacks (null: a format without any of the
    /// remake's additions), its C# scripts, the open environment's additions and its sections included.
    /// </summary>
    public static RemakeOnly Survey(EditorContext c, MapFormat? into = null)
    {
        var s = c.Session;
        byte[]? package = s.PackagePath is { } path && c.Render.Vfs.Find(path) is { } entry ? c.Render.Vfs.ReadAllBytes(entry) : null;
        var found = RemakeOnly.Survey(s.Edit, c.Mod.Simulation, package, c.Snapshot, s.Mods, into);
        if (into?.Scripts != true)
            foreach (var script in s.ReadScriptFolder()) found.Notes.Add(("!core.mapeditor.scripts.remakeonly", script.Name["script/".Length..]));
        // the open environment's remake parts (map-editor.md §3.3)
        if (into?.EnvironmentAdditions != true) found.Notes.AddRange(EnvironmentFormat.Notes(s.Environment?.Env));
        if (into?.Sections != true && s.Edit.Open is null) found.Sections.AddRange(MapSectionParts.Survey(c));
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
    /// Sets the map's format; to one without mods' entries with the replacements (each use of <paramref name="swaps"/>' keys
    /// replaced by its value or removed; a use missing from it gets <see cref="DefaultReplacement"/>), to one without sections
    /// without what only the map's sections hold (<see cref="MapSectionParts.Drop"/>), to one without the environment's additions
    /// with the environment as the <c>.bin</c> holds it, to one without mods without the map's mods. All of it and the change of
    /// format are one undo step. Returns what to say.
    /// </summary>
    public static string Set(EditorContext c, MapFormat format, IReadOnlyDictionary<RegistryEntry, RegistryEntry?>? swaps = null)
    {
        var s = c.Session;
        if (format == s.Format) return Locale.Fetch("!core.mapeditor.format.same");
        if (s.Edit.Open is not null) return Locale.Fetch("!core.mapeditor.file.editopen");
        var all = new Dictionary<RegistryEntry, RegistryEntry?>();
        if (!format.ModEntries)
            foreach (var use in Survey(c, format).Uses)
                all[use.Entry] = swaps is not null && swaps.TryGetValue(use.Entry, out var to) ? to : DefaultReplacement(c, use);
        c.BeginEdit("!core.mapeditor.format.title");
        int changed;
        try
        {
            changed = RemakeOnly.Replace(s.Edit, all);
            if (!format.Sections) changed += MapSectionParts.Drop(c);
            // the environment as the .bin holds it, in the same step (map-editor.md §3.3)
            if (!format.EnvironmentAdditions && EnvironmentFormat.ToOriginal(s)) changed++;
            var change = new FormatChange(s, s.Format, format);
            s.Edit.Note(change);
            change.Redo(s.World);
            // a format without mods (the original loads none, map-editor.md §6.4): they leave the map, and Undo brings them back
            if (!format.Mods) s.SetMods(MapMods.None);
        }
        catch
        {
            s.Edit.Undo(s.Edit.End());
            throw;
        }
        c.EndEdit();
        return string.Format(Locale.Fetch("!core.mapeditor.format.done"), Locale.Fetch(format.Text), changed);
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
