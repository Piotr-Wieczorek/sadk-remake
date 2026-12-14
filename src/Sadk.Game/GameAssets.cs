using Sadk.Engine.Assets;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Sadk.Game;

/// <summary>
/// The game's virtual file system with its loaders and cache (docs/remake/assets.md §5). Layers, bottom to top: the
/// engine's own assets (<see cref="EngineAssets"/>), the converted installation, then the mods with the mod loader
/// (mods.md §6.1 step 2).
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
    /// Mounts the engine's assets alone, at the start: the screens before the conversion (finding the installation,
    /// converting) have the UI theme too. <see cref="MountConversion"/> mounts them again under the installation.
    /// </summary>
    /// <returns>false when the game folder has no <c>engine/</c> (reported): without its texts every screen would show its keys</returns>
    public static bool MountEngine()
    {
        if (Vfs.Layers.Count == 0 && EngineAssets.Open(Boot.GameFolder) is { } engine) Vfs.Mount(engine);
        RebuildTheme();
        if (Vfs.Layers.Count > 0) return true;
        Godot.GD.PrintErr($"engine assets missing: {Path.Combine(Boot.GameFolder, EngineAssets.FolderName)}");
        return false;
    }

    /// <summary>
    /// The UI theme made again from the layers (<see cref="UiTheme"/>), after they changed, in the player's interface font
    /// (<see cref="UiFonts"/>); files left out are reported.
    /// </summary>
    public static void RebuildTheme()
    {
        UiTheme.Rebuild(Vfs, ResourceLoader);
        foreach (var p in UiTheme.Problems) Godot.GD.PrintErr($"ui theme: {p}");
        UiFonts.Apply(InterfaceSettings.Current.Font, BitmapFont);
    }

    // a font of the language folder, or null while there is none (no installation mounted, no text service yet)
    static Godot.FontFile? BitmapFont(string relative)
    {
        if (Sadk.Engine.Text.Locale.Current is null) return null;
        var path = Sadk.Engine.Text.Locale.LanguageFile(relative);
        if (Vfs.Find(path) is null) return null;
        try { return Cache.Load<Godot.FontFile>(path, AssetKinds.Font); }
        catch (AssetLoadException e)
        {
            Godot.GD.PrintErr($"ui fonts: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Mounts the engine's assets as the bottom layer and the converted installation above it; the mod set mounts its
    /// layers on top. A missing engine folder is reported.
    /// </summary>
    public static void MountConversion(string conversionFolder)
    {
        GameMods.Unload();
        foreach (var old in Vfs.Layers.ToList()) Vfs.Unmount(old);
        if (EngineAssets.Open(Boot.GameFolder) is { } engine) Vfs.Mount(engine);
        else Godot.GD.PrintErr($"engine assets missing: {Path.Combine(Boot.GameFolder, EngineAssets.FolderName)} (the world renderers' shaders will not load)");
        Vfs.Mount(new DirectoryLayer("install", Path.Combine(conversionFolder, "data")));
        // the maps received from rooms' hosts (docs/remake/multiplayer.md §4)
        ReceivedAssets.MountMaps(Vfs);
        RebuildTheme();
    }
}
