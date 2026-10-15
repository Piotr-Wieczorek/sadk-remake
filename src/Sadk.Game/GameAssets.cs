using Sadk.Engine.Assets;
using Sadk.Presentation.Assets;

namespace Sadk.Game;

/// <summary>
/// The game's virtual file system with its loaders and cache (docs/remake/assets.md §5). Layers today: the converted
/// installation; <c>base</c>'s own files, <c>refined</c> and the mods follow with the mod loader (mods.md §6.1 step 2).
/// </summary>
public static class GameAssets
{
    public static VirtualFileSystem Vfs { get; } = new();
    public static AssetLoaders Loaders { get; } = CreateLoaders();
    public static AssetCache Cache { get; } = new(Vfs, Loaders);

    /// <summary>
    /// The file system in Godot's <c>ResourceLoader</c> under <c>vfs://</c> (a mod's <c>.tres</c> may name
    /// <c>vfs://game/map/textures/x.dds</c>; shaders loaded from <c>vfs://</c> resolve their includes through it).
    /// </summary>
    public static VfsResourceLoader ResourceLoader { get; } = VfsResourceLoader.Register(Cache);

    static AssetLoaders CreateLoaders()
    {
        var l = new AssetLoaders();
        CoreLoaders.Register(l);
        GodotLoaders.Register(l);
        return l;
    }

    /// <summary>
    /// Mounts the converted installation as the bottom layer; the mod set mounts its layers above it.
    /// </summary>
    public static void MountConversion(string conversionFolder)
    {
        GameMods.Unload();
        foreach (var old in Vfs.Layers.ToList()) Vfs.Unmount(old);
        Vfs.Mount(new DirectoryLayer("install", Path.Combine(conversionFolder, "data")));
    }
}
