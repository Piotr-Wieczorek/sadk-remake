using Sadk.Engine.Assets;

namespace Sadk.Presentation.Assets;

/// <summary>
/// The engine's own assets (docs/remake/assets.md §5.1): the shared shader includes (<c>shaders/sadk/*</c>), the skies
/// (<c>shaders/sky/*</c>) and the engine's text tables (<c>game/language/&lt;lang&gt;/engine.txt</c>), shipped with the
/// game in the folder <c>engine/</c> next to the executable (the game's project folder when run from the editor) and
/// mounted as the bottom layer of the file system, under the converted installation, so the logical paths are the same
/// as anywhere (<c>vfs://shaders/sadk/globals.gdshaderinc</c>) and core.game or any mod replaces a file by shipping one at
/// the same path. They are built from <c>src/Sadk.Presentation/assets/</c>; the folder holds a <c>.gdignore</c>, so the
/// editor does not import them into the game's project.
/// </summary>
public static class EngineAssets
{
    /// <summary>
    /// The folder's name next to the executable.
    /// </summary>
    public const string FolderName = "engine";

    /// <summary>
    /// The layer's name in the file system.
    /// </summary>
    public const string LayerName = "engine";

    /// <summary>
    /// The engine's layer from the game folder; null when the folder is missing (the startup reports it, and every
    /// world renderer's shaders then fail to load).
    /// </summary>
    public static VfsLayer? Open(string gameFolder)
    {
        var folder = Path.Combine(gameFolder, FolderName);
        return Directory.Exists(folder) ? new DirectoryLayer(LayerName, folder) : null;
    }
}
