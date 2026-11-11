using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

public sealed partial class MatchView
{
    /// <summary>
    /// <c>load=</c>: a world built from a save (<see cref="World.Load"/>; save-format.md §3.8), and the map it shows: the save's
    /// map part under the map package its setup names, whose assets (textures, environment) the renderer loads. A bare name is
    /// looked up in the save folder.
    /// </summary>
    static (World World, LoadedMap Map) LoadSave(SimulationCatalog catalog, Sadk.Engine.Registry.Registry registry, string path)
    {
        if (!File.Exists(path))
            path = SaveGame.IsSaveFile(path) ? Path.Combine(CurrentMatch.SaveFolder, path)
                : SaveGame.Find(CurrentMatch.SaveFolder, path) ?? Path.Combine(CurrentMatch.SaveFolder, path + SaveGame.FileExtension);
        var save = SaveGame.ReadFile(path, registry);
        var world = World.Load(catalog, registry, save);
        var setup = save.LoadSetup;
        return (world, new LoadedMap(setup.Map ?? new MapRef("maps/" + save.Map.Info.Name + ".sadkmap", ""), save.Map, false));
    }
}
