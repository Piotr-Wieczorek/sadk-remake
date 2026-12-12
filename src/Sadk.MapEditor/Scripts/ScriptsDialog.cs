using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// Edit, Scripts (<c>core.mapeditor.scripts</c>, docs/remake/map-editor.md §6.2): the map's C# files, new ones and others added, each
/// opened with the program the system has for it, the project for an editor that completes the API, and what the compiler says. The files
/// are edited in a folder of the map's own (<see cref="ScriptFiles.FolderOf"/>); a save and a test play take them from there. The
/// remake's own: the original's editor has no scripts.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ScriptsDialog : EditDialog
{
    public const string DialogId = "core.mapeditor.scripts";

    readonly VBoxContainer rows = new(), found = new();
    Label? about;
    // the files the compiler's lines are about
    IReadOnlyList<MapScriptFile>? compiled;

    public ScriptsDialog(EditorContext c) : base(c, "!core.mapeditor.scripts.title") { }

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override Vector2I Size => new(680, 560);

    protected override string ApplyText => "!core.mapeditor.scripts.check";

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        box.AddChild(about = Line(""));
        box.AddChild(new HSeparator());
        box.AddChild(rows);
        var buttons = new HFlowContainer();
        buttons.AddChild(Button("!core.mapeditor.scripts.new", AskNew));
        buttons.AddChild(Button("!core.mapeditor.scripts.add", AskFile));
        buttons.AddChild(Button("!core.mapeditor.scripts.project", () => Open(folder => Path.Combine(folder, Context.Session.Name + ".csproj"))));
        buttons.AddChild(Button("!core.mapeditor.scripts.folder", () =>
        {
            if (EditorView.ScriptFolder(Context) is { } folder && OS.ShellShowInFileManager(folder, true) != Error.Ok) Say(folder);
            Fill();
        }));
        box.AddChild(buttons);
        box.AddChild(new HSeparator());
        box.AddChild(found);
        Context.Session.History.Changed += Fill;
        Fill();
        if (Context.Session.Scripts.Count > 0) Check();
        return box;
    }

    protected override void OnClosing() => Context.Session.History.Changed -= Fill;

    // no button takes the keyboard from the editor's keys
    static Button Button(string text, Action pressed)
    {
        var b = new Button { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, FocusMode = Control.FocusModeEnum.None };
        b.Pressed += pressed;
        return b;
    }

    static Label Line(string text) => new()
    {
        Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
    };

    static void Clear(Node of)
    {
        foreach (var child in of.GetChildren())
        {
            of.RemoveChild(child);
            child.QueueFree();
        }
    }

    void Fill()
    {
        var s = Context.Session;
        var other = ScriptFiles.FolderOf(s.Name);
        about!.Text = s.ScriptFolder is { } folder ? string.Format(Locale.Fetch("!core.mapeditor.scripts.infolder"), folder) : Locale.Fetch("!core.mapeditor.scripts.about");
        Clear(rows);
        if (!ReferenceEquals(compiled, s.Scripts)) Clear(found);
        foreach (var f in s.Scripts)
        {
            var row = new HBoxContainer();
            row.AddChild(Line(f.Name[ScriptFiles.PackageFolder.Length..]));
            row.AddChild(Button("!core.mapeditor.scripts.edit", () => Open(folder => ScriptFiles.PathIn(folder, f.Name))));
            row.AddChild(Button("!core.mapeditor.scripts.remove", () => EditorView.RemoveScript(Context, f.Name)));
            rows.AddChild(row);
        }
        if (s.Scripts.Count == 0) rows.AddChild(Line(Locale.Fetch("!core.mapeditor.scripts.none")));
        // files of this map's name that are not its own: the player says which count
        if (s.ScriptFolder is null && !s.IsNew && ScriptFiles.Read(other) is { Count: > 0 } there && !ScriptFiles.Same(there, s.Scripts))
        {
            rows.AddChild(Line(string.Format(Locale.Fetch("!core.mapeditor.scripts.other"), other)));
            rows.AddChild(Button("!core.mapeditor.scripts.takefolder", () =>
            {
                s.UseScriptFolder(other, keep: true);
                Fill();
            }));
        }
    }

    // opens a file of the folder with the system's program for it
    void Open(Func<string, string> file)
    {
        void Go()
        {
            if (EditorView.ScriptFolder(Context) is not { } folder) return;
            Fill();
            var path = file(folder);
            if (OS.ShellOpen(path) != Error.Ok) Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.noprogram"), path));
            else Say(path);
        }
        // the map's files would go over others in the folder
        var s = Context.Session;
        if (s.ScriptFolder is null && !s.IsNew && ScriptFiles.Read(ScriptFiles.FolderOf(s.Name)) is { Count: > 0 } there && !ScriptFiles.Same(there, s.Scripts) && Window is { } w)
            EditorDialogs.Confirm(w, Locale.Fetch("!core.mapeditor.scripts.overwrite"), Go);
        else Go();
    }

    void AskNew()
    {
        if (Window is not { } w) return;
        EditorDialogs.AskText(w, "!core.mapeditor.scripts.new", "!core.mapeditor.scripts.name", Context.Session.Scripts.Count == 0 ? "Start" : "", name =>
        {
            EditorView.NewScript(Context, name);
            Fill();
        });
    }

    void AskFile()
    {
        if (Window is not { } w) return;
        var d = new FileDialog { Access = FileDialog.AccessEnum.Filesystem, FileMode = FileDialog.FileModeEnum.OpenFile, Filters = ["*.cs"], UseNativeDialog = false };
        d.FileSelected += file =>
        {
            EditorView.AddScript(Context, file, null);
            Fill();
        };
        EditorDialogs.Show(w, d, new Vector2I(720, 480));
    }

    /// <summary>
    /// Compiles the files and lists what the compiler says.
    /// </summary>
    public void Check()
    {
        Clear(found);
        var problems = EditorView.CompileScripts(Context) ?? [];
        compiled = Context.Session.Scripts;
        Fill();
        foreach (var d in problems.OrderBy(d => d.Severity == DiagnosticSeverity.Error ? 0 : 1))
        {
            var line = Line(Sadk.Engine.Mods.MapScriptBuild.Line(d));
            line.Modulate = d.Severity == DiagnosticSeverity.Error ? new Color(1f, 0.55f, 0.5f) : new Color(1f, 0.9f, 0.6f);
            found.AddChild(line);
        }
        int errors = problems.Count(d => d.Severity == DiagnosticSeverity.Error);
        Say(Context.Session.Scripts.Count == 0 ? Locale.Fetch("!core.mapeditor.scripts.none")
            : problems.Count == 0 ? Locale.Fetch("!core.mapeditor.scripts.good") : string.Format(Locale.Fetch("!core.mapeditor.scripts.found"), errors, problems.Count - errors));
    }

    protected override string? Apply(EditScope where)
    {
        Check();
        return null;
    }
}
