using Sadk.Engine;
using Sadk.Engine.Assets;

namespace Core.MapEditor;

/// <summary>
/// Where the editor keeps the maps it saves (docs/remake/assets.md §3: <c>&lt;user data&gt;/maps/</c>, written by the editor) and
/// how the game sees them: a layer of the file system (<see cref="MapsLayer"/>) that core.mapeditor mounts while it is loaded, so
/// the free game, the lobby, the map lists and the editor's own Open find a saved map as <c>maps/&lt;name&gt;.sadkmap</c> like the
/// converted ones. A saved map of a shipped map's name stands above the shipped one (the converted package itself is never
/// changed); deleting the file brings the shipped map back.
/// </summary>
[ModApi(Since = "0.3")]
public static class EditorMaps
{
    /// <summary>
    /// The layer's name in the file system.
    /// </summary>
    public const string LayerName = "core.mapeditor:maps";

    /// <summary>
    /// The package type of the maps the editor makes (<c>map.xml</c> <c>type</c>): a free-game map, as the map lists offer it.
    /// </summary>
    public const string FreeType = "free";

    /// <summary>
    /// The folder of the saved maps, <c>&lt;user data&gt;/maps</c>.
    /// </summary>
    public static string Folder => Path.Combine(UserData.Root, "maps");

    /// <summary>
    /// The logical path of a map package of that name (<c>maps/&lt;name&gt;.sadkmap</c>).
    /// </summary>
    public static string LogicalPath(string name) => $"maps/{name}{AssetKinds.Map.Extensions[0]}";

    /// <summary>
    /// The file of a saved map of that name in <see cref="Folder"/>.
    /// </summary>
    public static string FileOf(string name) => Path.Combine(Folder, name + AssetKinds.Map.Extensions[0]);

    /// <summary>
    /// A map's name as a file name: <c>GameFile_Save</c> S 005aa260 replaces each of <c>* / : &lt; &gt; ? \</c> by <c>_</c>.
    /// [original-bug] S 005aa260: <c>"</c> and <c>|</c> are left, which Windows refuses in a file name (save-format.md §3.1); the
    /// remake replaces them too, and every control character, trims the spaces and dots Windows drops at a name's end, and puts a
    /// <c>_</c> before a name that is one of Windows' device names (<see cref="DeviceNames"/>), which a file of that name, with any
    /// extension, would open instead of being written.
    /// </summary>
    public static string Sanitize(string name)
    {
        var chars = name.Trim().Select(c => c is '*' or '/' or ':' or '<' or '>' or '?' or '\\' or '"' or '|' || char.IsControl(c) ? '_' : c).ToArray();
        var clean = new string(chars).TrimEnd('.', ' ');
        int dot = clean.IndexOf('.');
        return DeviceNames.Contains((dot < 0 ? clean : clean[..dot]).TrimEnd(' ')) ? "_" + clean : clean;
    }

    /// <summary>
    /// The names Windows reserves for devices: CON, PRN, AUX, NUL, COM1 to COM9 and LPT1 to LPT9, in any case, with or without an
    /// extension. [known] Microsoft's file naming conventions; the original's sanitizer (S 005aa260) does not guard them.
    /// </summary>
    public static readonly IReadOnlySet<string> DeviceNames = new HashSet<string>(
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).Select(i => "COM" + i), .. Enumerable.Range(1, 9).Select(i => "LPT" + i)],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Mounts the saved maps as a layer of the file system, or mounts it again so that it lists the folder as it is now (a layer
    /// indexes its files when it is made). Nothing when the folder does not exist yet and no layer stands.
    /// </summary>
    public static void Mount(VirtualFileSystem vfs)
    {
        if (vfs.Layers.FirstOrDefault(l => l.Name == LayerName) is { } old) vfs.Unmount(old);
        if (Directory.Exists(Folder)) vfs.Mount(new MapsLayer(LayerName, Folder));
        mounted = Signature();
    }

    /// <summary>
    /// Mounts the layer again when the folder's maps changed since it was mounted (added, removed, replaced by hand: File,
    /// Open user maps folder), so the map lists show them without a restart; nothing when they did not.
    /// </summary>
    public static bool Refresh(VirtualFileSystem vfs)
    {
        if (Signature() == mounted) return false;
        Mount(vfs);
        return true;
    }

    static string? mounted;

    // the folder's maps as they stand: every package's name, size and time, in name order
    static string Signature()
    {
        if (!Directory.Exists(Folder)) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var f in Directory.EnumerateFiles(Folder, "*" + AssetKinds.Map.Extensions[0], SearchOption.TopDirectoryOnly)
                     .OrderBy(f => f, StringComparer.Ordinal))
        {
            var info = new FileInfo(f);
            sb.Append(info.Name).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// Takes the layer of the saved maps out of the file system.
    /// </summary>
    public static void Unmount(VirtualFileSystem vfs)
    {
        if (vfs.Layers.FirstOrDefault(l => l.Name == LayerName) is { } old) vfs.Unmount(old);
    }

    /// <summary>
    /// Writes a package into <see cref="Folder"/> under its name: first beside it as <c>.tmp</c> (which no layer lists), then moved
    /// over the old file, so a failed write leaves the old map whole. Returns the file's path.
    /// </summary>
    /// <param name="name">the map's name</param>
    /// <param name="package">the package's bytes</param>
    /// <param name="alsoWrite">what is written beside the package (the Original format's files), after the package is staged and
    /// before it is moved: when it fails the old package stays and the staged one is removed, so a save is one operation</param>
    public static string Write(string name, byte[] package, Action? alsoWrite = null) => Write(Folder, name, package, alsoWrite);

    /// <summary>
    /// <see cref="Write(string, byte[], Action?)"/> into another folder.
    /// </summary>
    public static string Write(string folder, string name, byte[] package, Action? alsoWrite = null)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name + AssetKinds.Map.Extensions[0]);
        var temp = file + ".tmp";
        try
        {
            File.WriteAllBytes(temp, package);
            alsoWrite?.Invoke();
            File.Move(temp, file, overwrite: true);
        }
        catch
        {
            if (File.Exists(temp)) File.Delete(temp);
            throw;
        }
        return file;
    }

    /// <summary>
    /// The saved maps' folder as a layer: its <c>*.sadkmap</c> files under <c>maps/</c>.
    /// </summary>
    public sealed class MapsLayer : VfsLayer
    {
        readonly string root;

        public MapsLayer(string name, string root) : base(name)
        {
            this.root = Path.GetFullPath(root);
            foreach (var f in Directory.EnumerateFiles(this.root, "*" + AssetKinds.Map.Extensions[0], SearchOption.TopDirectoryOnly)
                         .OrderBy(f => f, StringComparer.Ordinal))
            {
                var info = new FileInfo(f);
                Add("maps/" + info.Name, info.Length, info.LastWriteTimeUtc);
            }
        }

        public override Stream Open(VfsEntry entry) => File.OpenRead(Path.Combine(root, Path.GetFileName(entry.Path)));

        public override byte[] ReadAllBytes(VfsEntry entry) => File.ReadAllBytes(Path.Combine(root, Path.GetFileName(entry.Path)));
    }
}
