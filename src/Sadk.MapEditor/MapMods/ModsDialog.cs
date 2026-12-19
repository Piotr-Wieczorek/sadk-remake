using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// Edit, Mods of this map (<c>core.mapeditor.mods</c>, docs/remake/map-editor.md §6.1): for each mod the map has or could have whether it is
/// not used, comes with the map (a copy in the package) or is needed from the player, and which versions do. The choices are
/// <see cref="ModsPlan"/>'s; Apply gives them to the map as one undo step, or, when the map then needs other mods loaded, saves and opens
/// it again after asking (<see cref="EditorView.ApplyMods"/>). The remake's own: the original has no mods.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ModsDialog : EditDialog
{
    public const string DialogId = "core.mapeditor.mods";

    readonly VBoxContainer rows = new();
    ModsPlan? plan;

    public ModsDialog(EditorContext c) : base(c, "!core.mapeditor.mods.title") { }

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override Vector2I Size => new(640, 560);

    /// <summary>
    /// The choices the window shows.
    /// </summary>
    public ModsPlan Plan => plan ??= PlanOf(Context);

    /// <summary>
    /// The choices for the open map as it stands.
    /// </summary>
    public static ModsPlan PlanOf(EditorContext c) =>
        new(c.Session.Mods, c.Mod.Maps?.Installed() ?? InstalledMods.None, c.Edit.Open is null ? ModUses.ToNote(c.Edit, c.Mod.Simulation, c.Snapshot, c.Session.Loaded.Content).Rows : []);

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        box.AddChild(Text(Locale.Fetch("!core.mapeditor.mods.about")));
        var add = new Button
        {
            Text = Locale.Fetch("!core.mapeditor.mods.addfile"), TooltipText = Locale.Fetch("!core.mapeditor.mods.addfile.tip"),
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
        };
        add.Pressed += AskFile;
        box.AddChild(add);
        box.AddChild(new HSeparator());
        box.AddChild(rows);
        Context.Session.History.Changed += Again;
        Fill();
        return box;
    }

    protected override void OnClosing() => Context.Session.History.Changed -= Again;

    // Add from file…: a mod's zip picked on the disk comes with the map (ModsPlan.AddFile)
    void AskFile()
    {
        if (Window is not { } w) return;
        var d = new FileDialog
        {
            Title = Locale.Fetch("!core.mapeditor.mods.addfile.pick"), Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile, Filters = ["*.zip"], UseNativeDialog = false,
        };
        d.FileSelected += file =>
        {
            var said = AddFile(Plan, file);
            if (Window is not null) Fill();
            Say(said);
        };
        EditorDialogs.Show(w, d, new Vector2I(720, 480));
    }

    /// <summary>
    /// Add from file… with a file chosen: the mod in the zip comes with the map in <paramref name="plan"/>
    /// (<see cref="ModsPlan.AddFile"/>), which Apply gives to the map. Returns what to say: the mod taken and the mods that came
    /// along, or why the file is no mod's zip.
    /// </summary>
    public static string AddFile(ModsPlan plan, string file)
    {
        try
        {
            var mod = ModsPlan.ReadFile(file, File.ReadAllBytes(file));
            var along = plan.AddFile(mod);
            var said = string.Format(Locale.Fetch("!core.mapeditor.mods.addfile.added"), mod.Manifest.Title, mod.Manifest.Version);
            return along.Count == 0 ? said
                : said + " " + string.Format(Locale.Fetch("!core.mapeditor.mods.along"), mod.Manifest.Title, string.Join(", ", along.Select(id => plan.Row(id).Title)));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or FormatException or UnauthorizedAccessException)
        {
            return string.Format(Locale.Fetch("!core.mapeditor.mods.addfile.bad"), Path.GetFileName(file), e.Message);
        }
    }

    // the map changed under the window (an undo, an object of a mod placed): the choices start again from it
    void Again()
    {
        if (Context.Edit.Open is not null) return;
        plan = null;
        Fill();
    }

    static Label Text(string text, bool small = false)
    {
        var l = new Label
        {
            Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        if (small) l.Modulate = new Color(1, 1, 1, 0.75f);
        return l;
    }

    void Fill()
    {
        foreach (var child in rows.GetChildren())
        {
            rows.RemoveChild(child);
            child.QueueFree();
        }
        var all = Plan.Rows;
        if (all.Count == 0) rows.AddChild(Text(Locale.Fetch("!core.mapeditor.mods.none")));
        foreach (var r in all) AddRow(r);
    }

    void AddRow(ModRow r)
    {
        var head = new HBoxContainer();
        head.AddChild(Text(r.Version is { } v ? $"{r.Title} {v}" : r.Title));
        MapModUse[] uses = [MapModUse.None, MapModUse.Carried, MapModUse.Required];
        var use = DialogRows.Choice(uses.Select(u => "!core.mapeditor.mods.use." + u.ToString().ToLowerInvariant()), Array.IndexOf(uses, r.Use), i =>
        {
            var along = Plan.Choose(r.Id, uses[i]);
            Fill();
            if (along.Count > 0)
                Say(string.Format(Locale.Fetch("!core.mapeditor.mods.along"), r.Title, string.Join(", ", along.Select(id => Plan.Row(id).Title))));
        });
        use.CustomMinimumSize = new Vector2(230, 0);
        use.SetItemDisabled(1, !r.CanCarry);
        use.SetItemDisabled(2, r.Version is null);
        if (!r.MayPassOn && r.Installed is not null) use.TooltipText = Locale.Fetch("!core.mapeditor.mods.notpassedon");
        head.AddChild(use);
        rows.AddChild(head);

        var about = new List<string>();
        if (r.Uses > 0) about.Add(string.Format(Locale.Fetch(r.Offered ? "!core.mapeditor.mods.offered" : "!core.mapeditor.mods.used"), r.Uses));
        if (r.Installed is null) about.Add(Locale.Fetch("!core.mapeditor.mods.notinstalled"));
        else if (!r.MayPassOn) about.Add(Locale.Fetch("!core.mapeditor.mods.notpassedon"));
        if (about.Count > 0) rows.AddChild(Text(string.Join(" ", about), small: true));
        if (r.Use != MapModUse.None && r.Version is { } version) rows.AddChild(Versions(r, version));
        if (r.Copy is { } copy && Plan.OtherInstalled(r.Id))
        {
            var other = new HBoxContainer();
            other.AddChild(Text(string.Format(Locale.Fetch("!core.mapeditor.mods.copyis"), copy.Manifest.Version, r.Installed!.Manifest.Version), small: true));
            var take = new Button { Text = Locale.Fetch("!core.mapeditor.mods.takeinstalled"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, FocusMode = Control.FocusModeEnum.None };
            take.Pressed += () =>
            {
                Plan.TakeInstalled(r.Id);
                Fill();
            };
            other.AddChild(take);
            rows.AddChild(other);
        }
        rows.AddChild(new HSeparator());
    }

    // which versions do: the usual ranges of the version, the map's own when it is another, and for a required mod this one build alone
    HBoxContainer Versions(ModRow r, SemVer version)
    {
        var ranges = ModsPlan.RangesOf(version).ToList();
        int at = ranges.FindIndex(x => x.Text == r.Accepts.Text);
        if (at < 0)
        {
            ranges.Add(r.Accepts);
            at = ranges.Count - 1;
        }
        var texts = ranges.Select(VersionWords.Of).ToList();
        int exact = -1;
        if (r.Use == MapModUse.Required && r.Installed is not null)
        {
            exact = texts.Count;
            texts.Add(string.Format(Locale.Fetch("!core.mapeditor.mods.exact"), version));
            if (r.ContentHash.Length > 0) at = exact;
        }
        var row = new HBoxContainer();
        row.AddChild(Text(Locale.Fetch(r.Use == MapModUse.Carried ? "!core.mapeditor.mods.accepts.carried" : "!core.mapeditor.mods.accepts.required"), small: true));
        var choice = DialogRows.Choice(texts, at, i => Plan.Accept(r.Id, i == exact ? VersionRange.Parse("=" + version) : ranges[i], i == exact));
        choice.CustomMinimumSize = new Vector2(230, 0);
        row.AddChild(choice);
        return row;
    }

    protected override string? Apply(EditScope where) => Context.ModsApplier?.Invoke(Plan, true);
}
