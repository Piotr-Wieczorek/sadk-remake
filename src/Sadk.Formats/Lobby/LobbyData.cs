using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// The lobby world's data read through a file lookup: the world file, its scene and settings files, the object classes and
/// the materials (lobby-world-client.md §3.1, §6). The lookup takes a logical path (<c>lobby/scene/world1.xml</c>) and
/// returns the document or null, so a mod that overrides a file in the virtual file system changes what is read.
/// </summary>
public sealed class LobbyData
{
    /// <summary>The lobby's folder in the virtual file system.</summary>
    public const string Folder = "lobby";

    /// <summary>The world file, as read.</summary>
    public LobbyWorldFile World { get; }

    /// <summary>One entry per <see cref="LobbyWorldFile.Scenes"/> entry, in the same order (a missing file is empty).</summary>
    public IReadOnlyList<LobbySceneFile> Scenes { get; }

    /// <summary>All objects of all scene files, in world-file order.</summary>
    public IReadOnlyList<LobbySceneObject> Objects { get; }

    /// <summary>All emitters of all scene files, in world-file order.</summary>
    public IReadOnlyList<LobbyEmitter> Emitters { get; }

    /// <summary>The zone table of all settings files (index = zone; null = no entry).</summary>
    public IReadOnlyList<LobbyZoneSettings?> Zones { get; }

    /// <summary><c>config/lobbyobj.xml</c>.</summary>
    public LobbyObjectClasses ObjectClasses { get; }

    /// <summary><c>config/materials.xml</c>.</summary>
    public LobbyMaterials Materials { get; }

    /// <summary>The logical paths the world named that the lookup did not find.</summary>
    public IReadOnlyList<string> MissingFiles { get; }

    LobbyData(LobbyWorldFile world, IReadOnlyList<LobbySceneFile> scenes, LobbyZoneSettings?[] zones,
        LobbyObjectClasses classes, LobbyMaterials materials, IReadOnlyList<string> missing)
    {
        World = world;
        Scenes = scenes;
        Objects = scenes.SelectMany(s => s.Objects).ToList();
        Emitters = scenes.SelectMany(s => s.Emitters).ToList();
        Zones = zones;
        ObjectClasses = classes;
        Materials = materials;
        MissingFiles = missing;
    }

    /// <summary>
    /// Loads the world <paramref name="worldName"/> (<see cref="LobbyWorldFile.DefaultWorldName"/> by default).
    /// </summary>
    /// <param name="lookup">Logical path to document, null when the file does not exist</param>
    /// <param name="worldName">The world file's name inside <c>lobby/scene</c></param>
    public static LobbyData Load(Func<string, XDocument?> lookup, string worldName = LobbyWorldFile.DefaultWorldName)
    {
        var missing = new List<string>();
        XDocument? Get(string path)
        {
            var d = lookup(path);
            if (d is null) missing.Add(path);
            return d;
        }
        var world = LobbyWorldFile.Read(Get($"{Folder}/scene/{worldName}") ?? new XDocument());
        var scenes = world.Scenes
            .Select(s => Get($"{Folder}/scene/{s.File}") is { } d ? LobbySceneFile.Read(d, s.SceneIdOffset) : new LobbySceneFile([], []))
            .ToList();
        var settings = world.SettingsFiles
            .SelectMany(f => Get($"{Folder}/scene/{f}") is { } d ? LobbyZoneSettings.Read(d) : []);
        var classes = LobbyObjectClasses.Read(Get($"{Folder}/config/lobbyobj.xml") ?? new XDocument());
        var materials = LobbyMaterials.Read(Get($"{Folder}/config/materials.xml") ?? new XDocument());
        return new LobbyData(world, scenes, LobbyZoneSettings.Table(settings), classes, materials, missing);
    }

    /// <summary>
    /// Loads from a directory laid out as <c>data/</c> (the converted data folder).
    /// </summary>
    public static LobbyData LoadFromDirectory(string dataDirectory, string worldName = LobbyWorldFile.DefaultWorldName) =>
        Load(path =>
        {
            var full = Path.Combine(dataDirectory, path);
            return File.Exists(full) ? XDocument.Load(full) : null;
        }, worldName);
}
