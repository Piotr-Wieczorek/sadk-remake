using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// One scene file of the lobby world and the offset added to its objects' zone numbers
/// (<c>world/world_scenes/scene file scene_id_offset</c>).
/// </summary>
/// <param name="File">The file name inside the lobby's <c>scene</c> folder</param>
/// <param name="SceneIdOffset">Added to the <c>scene</c> of every object of the file; 12 places a file's zone 0 at zone 12</param>
public readonly record struct LobbySceneEntry(string File, int SceneIdOffset);

/// <summary>
/// The lobby world file (<c>scene/world1.xml</c>; <c>CLobby::LoadZoneTable</c> S 004f57f0, S 00502380;
/// lobby-world-client.md §3.1, §6.2): the settings files and the scene files with their zone offsets, in file order.
/// <para>A scene file named twice (the sky dome, once per zone offset) is two entries. [known]</para>
/// </summary>
public sealed record LobbyWorldFile(IReadOnlyList<string> SettingsFiles, IReadOnlyList<LobbySceneEntry> Scenes)
{
    /// <summary>
    /// The world file the lobby loads: the exe's string <c>world1.xml</c> (S 007d41a8). [known] lobby-world-client.md §2.3
    /// </summary>
    public const string DefaultWorldName = "world1.xml";

    /// <summary>
    /// Reads <c>world/world_settings/setting@file</c> and <c>world/world_scenes/scene@file, @scene_id_offset</c> (offset
    /// default 0). Every child of the two containers counts; a child without <c>file</c> is skipped.
    /// </summary>
    public static LobbyWorldFile Read(XDocument document)
    {
        var settings = new List<string>();
        var scenes = new List<LobbySceneEntry>();
        var root = document.Root;
        if (root is not null)
        {
            foreach (var e in root.Elements("world_settings").SelectMany(c => c.Elements()))
                if (LobbyXml.Str(e, "file") is { Length: > 0 } f) settings.Add(f);
            foreach (var e in root.Elements("world_scenes").SelectMany(c => c.Elements()))
                if (LobbyXml.Str(e, "file") is { Length: > 0 } f)
                    scenes.Add(new LobbySceneEntry(f, LobbyXml.Int(e, "scene_id_offset")));
        }
        return new LobbyWorldFile(settings, scenes);
    }
}
