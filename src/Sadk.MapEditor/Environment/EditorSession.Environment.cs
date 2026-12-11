using Sadk.Formats.Settings;

namespace Core.MapEditor;

public sealed partial class EditorSession
{
    readonly SortedDictionary<string, byte[]?> replaced = new(StringComparer.Ordinal);

    /// <summary>
    /// The files of the map's package the editor writes in place of those it was opened with (the package path, its bytes; null:
    /// the file goes): what the editor keeps beside the world, such as the environment (<see cref="EnvironmentState"/>). Save
    /// and test play put them over the files carried over (<see cref="WithReplacedFiles"/>).
    /// </summary>
    public IReadOnlyDictionary<string, byte[]?> ReplacedFiles => replaced;

    /// <summary>
    /// Puts a package file's bytes in place of the opened one (null: the file goes), or with <paramref name="keep"/> lets the
    /// opened one stand again.
    /// </summary>
    public void ReplaceFile(string path, byte[]? bytes, bool keep = false)
    {
        if (keep) replaced.Remove(path);
        else replaced[path] = bytes;
    }

    /// <summary>
    /// The files carried over (<see cref="MapPackages.Companions"/>) with <see cref="ReplacedFiles"/> put over them.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]> WithReplacedFiles(IReadOnlyDictionary<string, byte[]> companions)
    {
        if (replaced.Count == 0) return companions;
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (path, bytes) in companions) files[path] = bytes;
        foreach (var (path, bytes) in replaced)
            if (bytes is null) files.Remove(path);
            else files[path] = bytes;
        return files;
    }

    /// <summary>
    /// The map's environment as the editor edits it (docs/remake/map-editor.md §3.3), once the editor has shown the map
    /// (<see cref="StartEnvironment"/>); it lasts as long as the session, test play included.
    /// </summary>
    public EnvironmentState? Environment { get; private set; }

    /// <summary>
    /// The map's environment, made the first time from what the map was opened with: its own file's (<paramref name="own"/>) or
    /// the game's default. Its changes keep <see cref="ReplacedFiles"/>' environment file up to date.
    /// </summary>
    public EnvironmentState StartEnvironment(EnvData opened, bool own)
    {
        if (Environment is { } e) return e;
        var state = new EnvironmentState(History, opened, own);
        state.Changed += () => ReplaceFile(EnvironmentState.FilePath, state.FileBytes(), keep: !state.Own);
        return Environment = state;
    }

    /// <summary>
    /// The environment of the session a resize replaces, carried onto this one (map-editor.md §3.5, the zones' row): the files
    /// edited there (<see cref="ReplacedFiles"/>), and the environment with every zone's centre moved by
    /// <paramref name="centre"/> and its radii multiplied by <paramref name="radiusScale"/> when the map has its own (the game's
    /// default is not the map's and stays). Called once the history is this session's (<see cref="EnvironmentState"/> keeps its
    /// steps there); undoing the resize shows the other session again, with its environment as it was.
    /// </summary>
    internal void CarryEnvironment(EditorSession before, Func<(float X, float Z), (float X, float Z)>? centre, float radiusScale)
    {
        foreach (var (path, bytes) in before.ReplacedFiles) replaced[path] = bytes;
        if (before.Environment is not { } env || Environment is not null) return;
        var moved = env.Env.Clone();
        if (env.Own && centre is not null)
            foreach (var z in moved.Spheres)
            {
                (z.CentreX, z.CentreZ) = centre((z.CentreX, z.CentreZ));
                z.Inner *= radiusScale;
                z.Outer *= radiusScale;
            }
        var state = StartEnvironment(moved, env.Own);
        if (state.Own) ReplaceFile(EnvironmentState.FilePath, state.FileBytes());
    }
}
