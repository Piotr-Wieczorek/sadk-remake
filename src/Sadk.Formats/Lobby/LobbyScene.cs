using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// An object of a scene file, placed in the engine's coordinates (<c>CLobby</c> scene loading S 00501b90;
/// lobby-world-client.md §3.1).
/// </summary>
/// <param name="Name">The object's <c>name</c> as written</param>
/// <param name="Class">The lower-cased <c>type</c>: the key into the object classes</param>
/// <param name="Zone"><c>scene</c> plus the scene file's <c>scene_id_offset</c></param>
/// <param name="Position">The engine position (−pos[2], pos[1], pos[0]) of the file's <c>pos</c></param>
/// <param name="Rotation">The quaternion <see cref="LobbyQuaternion.FromEuler"/> makes of the file's degrees</param>
/// <param name="RawPosition">The file's <c>pos</c> as written</param>
/// <param name="RawOrientationDegrees">The file's first three <c>orientation</c> values (the file's x, y, z; a fourth value is dropped)</param>
public sealed record LobbySceneObject(
    string Name, string Class, int Zone, LobbyVector3 Position, LobbyQuaternion Rotation,
    LobbyVector3 RawPosition, LobbyVector3 RawOrientationDegrees);

/// <summary>
/// A sound emitter of a scene file (<c>type="sound:&lt;hex id&gt;"</c>; S 00501b90, list at <c>CLobbyScene</c> +0x1334).
/// </summary>
/// <param name="Name">The lower-cased <c>name</c></param>
/// <param name="SoundId">The hexadecimal id after <c>sound:</c> (0 when it does not parse)</param>
/// <param name="Position"><c>pos</c> as written: world coordinates, not remapped</param>
/// <param name="Zone"><c>scene</c> without the file's offset</param>
public sealed record LobbyEmitter(string Name, uint SoundId, LobbyVector3 Position, int Zone);

/// <summary>
/// A vector of three floats (the lobby readers' own, so the readers stay free of Godot).
/// </summary>
public readonly record struct LobbyVector3(float X, float Y, float Z);

/// <summary>
/// A rotation quaternion.
/// </summary>
public readonly record struct LobbyQuaternion(float X, float Y, float Z, float W)
{
    /// <summary>
    /// <c>Quaternion::FromEuler(orientation[2], orientation[1], orientation[0])</c> in radians (S 006e8700;
    /// lobby-world-client.md §3.1): with half angles a = x/2, b = y/2, c = z/2 of the file's three degree values,
    /// x = sin a cos b cos c + cos a sin b sin c, y = cos a sin b cos c + sin a cos b sin c,
    /// z = cos a cos b sin c − sin a sin b cos c, w = cos a cos b cos c − sin a sin b sin c. [known]
    /// <para>As a product this is R_y · R_z · R_x about the engine's axes. [inferred] from the formula.</para>
    /// </summary>
    public static LobbyQuaternion FromEuler(float xDegrees, float yDegrees, float zDegrees)
    {
        const double ToRad = Math.PI / 180.0;
        double a = xDegrees * ToRad * 0.5, b = yDegrees * ToRad * 0.5, c = zDegrees * ToRad * 0.5;
        double sa = Math.Sin(a), ca = Math.Cos(a), sb = Math.Sin(b), cb = Math.Cos(b), sc = Math.Sin(c), cc = Math.Cos(c);
        return new LobbyQuaternion(
            (float)(sa * cb * cc + ca * sb * sc),
            (float)(ca * sb * cc + sa * cb * sc),
            (float)(ca * cb * sc - sa * sb * cc),
            (float)(ca * cb * cc - sa * sb * sc));
    }
}

/// <summary>
/// One scene file read: its objects and emitters in file order.
/// </summary>
public sealed record LobbySceneFile(IReadOnlyList<LobbySceneObject> Objects, IReadOnlyList<LobbyEmitter> Emitters)
{
    /// <summary>
    /// The prefix of a <c>type</c> that makes the entry an emitter (compared without regard to case). [known] S 00501b90
    /// </summary>
    public const string SoundPrefix = "sound:";

    /// <summary>
    /// Reads every child of the root as one entry (neither the root's nor the children's names are tested): <c>name</c>,
    /// <c>type</c>, <c>scene</c> (default 0), <c>pos</c>, <c>orientation</c> (a fourth value is ignored).
    /// </summary>
    /// <param name="document">The scene file</param>
    /// <param name="sceneIdOffset">The offset the world file gives this file; added to the zone of every object, not of an emitter</param>
    public static LobbySceneFile Read(XDocument document, int sceneIdOffset = 0)
    {
        var objects = new List<LobbySceneObject>();
        var emitters = new List<LobbyEmitter>();
        foreach (var e in document.Root?.Elements() ?? Enumerable.Empty<XElement>())
        {
            var name = LobbyXml.Str(e, "name") ?? "";
            var type = LobbyXml.Str(e, "type") ?? "";
            var scene = LobbyXml.Int(e, "scene");
            var p = LobbyXml.Floats(e, "pos", 3);
            var rawPos = new LobbyVector3(p[0], p[1], p[2]);
            if (type.StartsWith(SoundPrefix, StringComparison.OrdinalIgnoreCase))
            {
                _ = uint.TryParse(type.AsSpan(SoundPrefix.Length).Trim(), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var id);
                emitters.Add(new LobbyEmitter(name.ToLowerInvariant(), id, rawPos, scene));
                continue;
            }
            var o = LobbyXml.Floats(e, "orientation", 3);
            objects.Add(new LobbySceneObject(
                name, type.ToLowerInvariant(), scene + sceneIdOffset,
                new LobbyVector3(-p[2], p[1], p[0]),
                LobbyQuaternion.FromEuler(o[0], o[1], o[2]),
                rawPos, new LobbyVector3(o[0], o[1], o[2])));
        }
        return new LobbySceneFile(objects, emitters);
    }
}
