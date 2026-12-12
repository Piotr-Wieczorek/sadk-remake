using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

public sealed partial class MatchView
{
    /// <summary>
    /// <c>load=</c>: the save file read (save-format.md §3.8); a bare name is looked up in the save folder. The world is built
    /// from it with <see cref="World.Load(SimulationCatalog, Sadk.Engine.Registry.Registry, SaveGame, MapScriptSource)"/> and the map of <see cref="MatchMaps.ForSave"/>.
    /// </summary>
    static SaveGame ReadSave(Sadk.Engine.Registry.Registry registry, string path) => SaveGame.ReadFile(SaveFile(path), registry);

    /// <summary>
    /// The file of a save named by its path, its file name or its name in the save folder.
    /// </summary>
    internal static string SaveFile(string path) =>
        File.Exists(path) ? path
        : SaveGame.IsSaveFile(path) ? Path.Combine(CurrentMatch.SaveFolder, path)
        : SaveGame.Find(CurrentMatch.SaveFolder, path) ?? Path.Combine(CurrentMatch.SaveFolder, path + SaveGame.FileExtension);
}
