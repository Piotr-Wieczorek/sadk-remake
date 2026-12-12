using Sadk.Engine.Simulation;

namespace Core.MapEditor;

public sealed partial class EditorSession
{
    // one for all sizes of the map: a resize (and its Undo) puts another world's session in this one's place (Follow)
    sealed class ScriptState
    {
        // null while they are the opened package's
        public IReadOnlyList<MapScriptFile>? Files;
        public string? Folder;
    }

    ScriptState scripts = new();

    /// <summary>
    /// The map's C# script files by their paths in the package (docs/remake/map-editor.md §6.2), as the next save writes them; while there
    /// is a <see cref="ScriptFolder"/>, as it was last read.
    /// </summary>
    public IReadOnlyList<MapScriptFile> Scripts => scripts.Files ?? Loaded.CodeFiles;

    /// <summary>
    /// The folder another program edits the files in, or null while they are only in the package. It is what counts then: a save, a
    /// test play and a check take the files from it (<see cref="ReadScriptFolder"/>).
    /// </summary>
    public string? ScriptFolder => scripts.Folder;

    /// <summary>
    /// The files as they are now: the folder's when there is one. Files that differ from the ones before make the map unsaved, and count as
    /// the author's own.
    /// </summary>
    public IReadOnlyList<MapScriptFile> ReadScriptFolder()
    {
        if (ScriptFolder is not { } folder || ScriptFiles.Read(folder) is not { } now || ScriptFiles.Same(now, Scripts)) return Scripts;
        Take(now);
        History.Touch();
        return Scripts;
    }

    // what the author wrote here is code of the map they are not asked about (map-editor.md §6.3)
    void Take(IReadOnlyList<MapScriptFile> files)
    {
        foreach (var f in files)
            if (!Scripts.Any(old => old.Name == f.Name && old.Code.AsSpan().SequenceEqual(f.Code))) CodeTrust.Add(f);
        scripts.Files = files;
    }

    /// <summary>
    /// The files are edited in this folder from now on: its own when <paramref name="keep"/>, else it gets the map's.
    /// </summary>
    public void UseScriptFolder(string folder, bool keep)
    {
        if (!keep)
        {
            ScriptFiles.WriteAll(folder, Scripts);
            // untouched files are the package's
            if (scripts.Files is null) ScriptFiles.NoteSaved(folder, Scripts);
        }
        scripts.Folder = folder;
        ReadScriptFolder();
    }

    /// <summary>
    /// The map was saved with the files under a name: the folder of that name is theirs.
    /// </summary>
    /// <returns>the folder when it is another than before</returns>
    internal string? ScriptsSavedAs(string map)
    {
        if (ScriptFolder is not { } folder) return null;
        var own = ScriptFiles.FolderOf(map);
        if (own != folder) ScriptFiles.WriteAll(own, Scripts);
        ScriptFiles.NoteSaved(own, Scripts);
        scripts.Folder = own;
        return own != folder ? own : null;
    }

    /// <summary>
    /// Adds a file or writes over one of its name; one undo step.
    /// </summary>
    public void PutScript(MapScriptFile file) => Change(file.Name, file);

    /// <summary>
    /// Takes a file away; one undo step.
    /// </summary>
    public void RemoveScript(string name) => Change(name, null);

    void Change(string name, MapScriptFile? to)
    {
        var step = new ScriptStep(this, name, to);
        step.Redo();
        History.Add(step);
    }

    // sets one file in the folder and the list, and gives back what was there
    MapScriptFile? Set(string name, MapScriptFile? file)
    {
        var files = ReadScriptFolder().ToList();
        var old = files.Find(f => f.Name == name);
        files.RemoveAll(f => f.Name == name);
        if (file is not null) files.Add(file);
        if (ScriptFolder is { } folder)
        {
            if (file is not null) ScriptFiles.Write(folder, file);
            else File.Delete(ScriptFiles.PathIn(folder, name));
        }
        Take(files.OrderBy(f => f.Name, StringComparer.Ordinal).ToList());
        return old;
    }

    // each turn keeps the file as it stands at that moment, so what another program wrote in it in between comes back with a Redo
    sealed class ScriptStep(EditorSession session, string name, MapScriptFile? other) : IHistoryStep
    {
        public string Name => "!core.mapeditor.scripts.title";
        public long Bytes => other?.Code.Length ?? 0;
        public void Undo() => other = session.Set(name, other);
        public void Redo() => other = session.Set(name, other);
    }

    /// <summary>
    /// A package's files with the map's script files in place of those it had (map-editor.md §6.2); the Original format has none.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]> WithScripts(IReadOnlyDictionary<string, byte[]> companions)
    {
        var now = ReadScriptFolder();
        var files = companions.Where(f => !ScriptFiles.IsCode(f.Key)).ToDictionary(f => f.Key, f => f.Value);
        if (Format == MapFormat.Remake)
            foreach (var f in now) files[f.Name] = f.Code;
        return files;
    }
}
