namespace Core.MapEditor;

/// <summary>
/// What the File menu keeps of a session (docs/remake/map-editor.md §3, File): the name the map is saved under and whether it
/// has a file yet.
/// </summary>
public sealed partial class EditorSession
{
    string? name;

    /// <summary>
    /// The map's name: the package's and the map file's base name (<c>maps/&lt;name&gt;.sadkmap</c>,
    /// <c>world/&lt;name&gt;.s2m</c>), which the map info carries too (map-format.md §7 X2). The opened map's name until the map is
    /// saved under another. Files and folders are named after it, so what no file name has is taken out of the one a map brings.
    /// </summary>
    public string Name
    {
        get => name ?? (EditorMaps.Sanitize(Opened.Info.Name) is { Length: > 0 } own ? own : Path.GetFileNameWithoutExtension(Loaded.Ref.Path));
        set => name = value;
    }

    /// <summary>
    /// Whether the map has no package of its own yet (File, New): Save asks for a name first.
    /// </summary>
    public bool IsNew { get; set; }

    /// <summary>
    /// The logical path of the package the map was last read from or written to (<c>maps/&lt;name&gt;.sadkmap</c>), null for a new
    /// map.
    /// </summary>
    public string? PackagePath { get; set; }

    /// <summary>
    /// The map's identity (the map info's UUID, map-format.md §7 X18) given when it was saved under another name than the one
    /// it was read under: every later save writes it instead of the read map's. Null while the map keeps its identity.
    /// </summary>
    internal byte[]? Identity { get; set; }

    /// <summary>
    /// The editor's file read with the map (<c>editor.xml</c> of the package; null when it had none), whose parts are handed to
    /// the registered sidecar parts when the editor opens (<see cref="MapEditorParts.Sidecar"/>).
    /// </summary>
    public System.Xml.Linq.XElement? SidecarRead { get; set; }

    /// <summary>
    /// Every event the world announced since it was built, in order: what a new view of the session (the editor taken up again
    /// after a test play) hands its feeds, since the world runs no tick and re-announces nothing by itself.
    /// </summary>
    internal List<Sadk.Engine.Simulation.SimEvent> Journal { get; } = new();

    /// <summary>
    /// The journal as a new view's feeds take it: without the map's changes (the view reads the grids as they are) and without
    /// the entities that are gone, so the feeds see the world's entities as they stand now, each announced as it was.
    /// </summary>
    internal Sadk.Engine.Simulation.SimEvent[] Replay()
    {
        var last = new Dictionary<Sadk.Engine.Simulation.EntityId, bool>();
        foreach (var e in Journal)
            switch (e)
            {
                case Sadk.Engine.Simulation.EntityAdded a: last[a.Id] = true; break;
                case Sadk.Engine.Simulation.EntityRemoved r: last[r.Id] = false; break;
            }
        return Journal.Where(e => e switch
        {
            Sadk.Engine.Simulation.MapChanged => false,
            Sadk.Engine.Simulation.EntityAdded a => last[a.Id],
            Sadk.Engine.Simulation.EntityRemoved r => last[r.Id],
            _ => true,
        }).ToArray();
    }
}
