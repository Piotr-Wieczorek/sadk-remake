using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The C# script of the open map (docs/remake/map-editor.md §6.2): its files in a folder of the map's own, compiled for their author, and
/// what follows from a map being opened, saved and test played.
/// </summary>
public sealed partial class EditorView
{
    // the map was opened: a folder whose files were made from the map's own goes on being the scripts' place
    static void OpenScripts(EditorContext c)
    {
        var s = c.Session;
        if (s.ScriptFolder is not null || s.IsNew || s.Format != MapFormat.Remake) return;
        var folder = ScriptFiles.FolderOf(s.Name);
        try
        {
            if (ScriptFiles.Read(folder) is not { } there) return;
            bool same = ScriptFiles.Same(there, s.Scripts);
            if (!same && !ScriptFiles.ComesFrom(folder, s.Scripts)) return;
            s.UseScriptFolder(folder, keep: true);
            if (!same) c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.newer"), folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"core.mapeditor: the script folder {folder} does not read: {e.Message}"); }
    }

    // the map was saved: the folder goes with its name
    static void ScriptsSaved(EditorContext c)
    {
        if (c.Session.ScriptsSavedAs(c.Session.Name) is null || ScriptFolder(c) is not { } folder) return;
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.moved"), folder));
    }

    // a test play of a script that does not compile would end on the loading screen: the errors are shown here
    bool ScriptsCompile(EditorContext c)
    {
        if (c.Session.Format != MapFormat.Remake || CompileScripts(c) is not { } found || found.All(d => d.Severity != DiagnosticSeverity.Error)) return true;
        OpenDialog(ScriptsDialog.DialogId);
        c.Say("!core.mapeditor.scripts.notest");
        return false;
    }

    /// <summary>
    /// The errors and warnings of the open map's script; null when it has none or there is no compiler.
    /// </summary>
    internal static IReadOnlyList<Diagnostic>? CompileScripts(EditorContext c)
    {
        var files = c.Session.ReadScriptFolder();
        return files.Count == 0 || c.Mod.MatchScripts?.Code is not { } build ? null : build.Check(c.Session.Name, files);
    }

    /// <summary>
    /// Makes sure the scripts have their folder, with the project beside them; the folder, or null with the reason said.
    /// </summary>
    internal static string? ScriptFolder(EditorContext c)
    {
        var s = c.Session;
        if (s.Format != MapFormat.Remake)
        {
            c.Say("!core.mapeditor.remakeonly");
            return null;
        }
        if (s.IsNew)
        {
            c.Say("!core.mapeditor.scripts.savefirst");
            return null;
        }
        var folder = s.ScriptFolder ?? ScriptFiles.FolderOf(s.Name);
        if (s.ScriptFolder is null) s.UseScriptFolder(folder, keep: false);
        Directory.CreateDirectory(folder);
        c.Mod.MatchScripts?.Code?.WriteProject(folder, s.Name);
        return folder;
    }

    /// <summary>
    /// A new script file: the first is the template (<see cref="ScriptFiles.Template"/>), a further one an empty class. Says what it did.
    /// </summary>
    internal static void NewScript(EditorContext c, string? name)
    {
        var s = c.Session;
        bool first = s.ReadScriptFolder().Count == 0;
        if (ScriptFiles.NameOf(name is { Length: > 0 } ? name : first ? "Start" : "Helper") is not { } file)
        {
            c.Say("!core.mapeditor.scripts.noname");
            return;
        }
        if (s.Scripts.Any(f => string.Equals(f.Name, file, StringComparison.OrdinalIgnoreCase)))
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.exists"), file));
            return;
        }
        if (ScriptFolder(c) is not { } folder) return;
        var points = s.World.System<Core.Game.Map.MapPoints>().All.Select(p => p.Name).ToList();
        var text = first ? ScriptFiles.Template(s.Name, points) : ScriptFiles.Empty(Path.GetFileNameWithoutExtension(file));
        s.PutScript(new MapScriptFile(file, System.Text.Encoding.UTF8.GetBytes(text)));
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.made"), ScriptFiles.PathIn(folder, file)));
    }

    /// <summary>
    /// Adds a file from anywhere under its own name, or another; one of that name is written over.
    /// </summary>
    internal static void AddScript(EditorContext c, string source, string? name)
    {
        if (ScriptFiles.NameOf(name is { Length: > 0 } ? name : Path.GetFileName(source)) is not { } file) return;
        byte[] code;
        try { code = File.ReadAllBytes(source); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            c.Say(e.Message);
            return;
        }
        if (ScriptFolder(c) is null) return;
        c.Session.PutScript(new MapScriptFile(file, code));
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.added"), file));
    }

    internal static void RemoveScript(EditorContext c, string name)
    {
        if (c.Session.ReadScriptFolder().All(f => f.Name != name)) return;
        c.Session.RemoveScript(name);
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.scripts.removed"), name));
    }
}
