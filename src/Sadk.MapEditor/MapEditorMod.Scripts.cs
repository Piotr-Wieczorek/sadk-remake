using Sadk.Engine.Mods;
using Sadk.Engine.Intents;

namespace Core.MapEditor;

/// <summary>
/// The C# script of a map (docs/remake/map-editor.md §6.2): Edit, Scripts (<see cref="ScriptsDialog"/>), Check map's rule of it
/// (<see cref="ScriptChecks"/>) and the dialog's changes as intents, for script flows and mods.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadScripts(Registrar to, List<IDisposable> registrations)
    {
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(ScriptsDialog.DialogId, "!core.mapeditor.scripts.title", 120, c => new ScriptsDialog(c)) { RemakeOnly = true });
        ScriptChecks.Register(to);
    }

    /// <summary>
    /// <c>core.mapeditor.scripts.new {name?}</c>: a new script file in the map's script folder, the first from the template.
    /// </summary>
    [Handler("core.mapeditor.scripts.new")]
    void NewScript(ScriptParams p)
    {
        if (View?.Context is { } c) EditorView.NewScript(c, p.Name);
    }

    /// <summary>
    /// <c>core.mapeditor.scripts.add {file, name?}</c>: a C# file from this computer into the map's script, over one of the same name.
    /// </summary>
    [Handler("core.mapeditor.scripts.add")]
    void AddScript(ScriptFileParams p)
    {
        if (View?.Context is { } c) EditorView.AddScript(c, p.File, p.Name);
    }

    /// <summary>
    /// <c>core.mapeditor.scripts.remove {name}</c>: takes a file out of the map's script.
    /// </summary>
    [Handler("core.mapeditor.scripts.remove")]
    void RemoveScript(ScriptParams p)
    {
        if (View?.Context is { } c && ScriptFiles.NameOf(p.Name ?? "") is { } file) EditorView.RemoveScript(c, file);
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.scripts.new</c> and <c>core.mapeditor.scripts.remove</c>: the file's name, with or without <c>.cs</c>.
/// </summary>
public sealed record ScriptParams(string? Name = null);

/// <summary>
/// The parameters of <c>core.mapeditor.scripts.add</c>: the file on this computer, and its name in the map when it is to be another.
/// </summary>
public sealed record ScriptFileParams(string File, string? Name = null);
