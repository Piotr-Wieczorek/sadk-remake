using Sadk.Engine.Assets;
using Sadk.Presentation.Assets;

namespace Sadk.Game;

/// The game's virtual file system with its loaders and cache (docs/remake/assets.md §5). Layers today: the converted
/// installation; `base`'s own files, `refined` and the mods follow with the mod loader (mods.md §6.1 step 2).
public static class GameAssets
{
    public static VirtualFileSystem Vfs { get; } = new();
    public static AssetLoaders Loaders { get; } = CreateLoaders();
    public static AssetCache Cache { get; } = new(Vfs, Loaders);

    static AssetLoaders CreateLoaders()
    {
        var l = new AssetLoaders();
        CoreLoaders.Register(l);
        GodotLoaders.Register(l);
        return l;
    }

    /// Mounts the converted installation as the bottom layer.
    public static void MountConversion(string conversionFolder)
    {
        foreach (var old in Vfs.Layers.ToList()) Vfs.Unmount(old);
        Vfs.Mount(new DirectoryLayer("install", Path.Combine(conversionFolder, "data")));
    }

    /// The map packages of the conversion (`maps/*.sadkmap`).
    public static IReadOnlyList<string> MapPackages(string conversionFolder)
    {
        var dir = Path.Combine(conversionFolder, "maps");
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.sadkmap").Order(StringComparer.Ordinal).ToList() : Array.Empty<string>();
    }
}
