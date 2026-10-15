namespace Sadk.Engine.Assets;

/// Packed assets (docs/remake/assets.md §5.6): a zip in the file system, such as a map package
/// (`maps/<name>.sadkmap`), is a file system of its own when opened. A folder with the same logical path as the
/// package, in any layer (`maps/MP_2P_steinfjord.sadkmap/` in a mod's `assets/`), is laid over its contents: a file
/// there shadows the package's file of the same inner path, a new one adds to it. Overlays stack in layer order on
/// top of the package, so a later mod wins. The package file itself is never changed.
public static class PackedAssets
{
    /// The package's contents with every overlay folder of the file system on top.
    public static VirtualFileSystem Open(VirtualFileSystem vfs, VfsEntry package)
    {
        var view = new VirtualFileSystem();
        view.Mount(new ZipLayer($"{package.Layer.Name}:{package.Path}", vfs.ReadAllBytes(package)));
        foreach (var overlay in Overlays(vfs, package.Path)) view.Mount(overlay);
        return view;
    }

    /// The folders that lay over a packed asset, one per layer that has one, bottom to top.
    public static IEnumerable<VfsLayer> Overlays(VirtualFileSystem vfs, string packagePath)
    {
        var prefix = LogicalPath.Key(packagePath) + "/";
        foreach (var layer in vfs.Layers)
            if (layer.Entries.Any(e => e.Key.StartsWith(prefix, StringComparison.Ordinal)))
                yield return new FolderLayer($"{layer.Name}:{packagePath}/", layer.Entries, prefix);
    }
}

/// A map package (assets.md §7) opened through the file system: its manifest and its contents with overlays. The
/// map's `assets/` folder becomes a layer of the game's file system while the map is loaded (§5.1 layer 5).
public sealed class MapPackage : IDisposable
{
    public required VfsEntry Entry { get; init; }
    public required VirtualFileSystem Files { get; init; }
    public required System.Xml.Linq.XDocument Manifest { get; init; }

    public string Name => (string?)Manifest.Root?.Attribute("name") ?? "";

    /// The layer a match mounts on top of the game's file system: the package's `assets/` folder, overlays included.
    public VfsLayer AssetsLayer() => new FolderLayer($"map:{Name}", Files.EnumerateFiles(), "assets");

    public static MapPackage Open(VirtualFileSystem vfs, VfsEntry entry)
    {
        var files = PackedAssets.Open(vfs, entry);
        var manifest = files.Find("map.xml") ?? throw new InvalidDataException($"{entry.Path}: no map.xml");
        using var s = files.Open(manifest);
        return new MapPackage { Entry = entry, Files = files, Manifest = System.Xml.Linq.XDocument.Load(s) };
    }

    public void Dispose() => Files.Dispose();
}
