using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// The lighting and fog of one zone (<c>&lt;setting&gt;</c> of a settings file, <c>CLobbyScene</c> +0x28 entry of 0x98 bytes;
/// S 005013b0; lobby-world-client.md §2.3, §3.1).
/// </summary>
/// <param name="Zone"><c>scene</c>: the entry's index</param>
/// <param name="FogStart"><c>fog_start</c></param>
/// <param name="FogEnd"><c>fog_end</c></param>
/// <param name="ShadowLightIntensity"><c>shadow_light_intensity</c></param>
/// <param name="FogColor"><c>fog_color</c>, alpha 1</param>
/// <param name="Ambient"><c>ambient</c>, alpha 1</param>
/// <param name="Diffuse"><c>diffuse</c>, alpha 1</param>
/// <param name="LightDirection"><c>light_dir</c>, normalised (all zero stays zero)</param>
/// <param name="LightMap"><c>light_map</c>: the light map's texture name</param>
/// <param name="LightMapObject"><c>light_map_object</c>: the object of the zone whose bounds and transform define the light-map projection and the zone's bounds</param>
public sealed record LobbyZoneSettings(
    int Zone, float FogStart, float FogEnd, float ShadowLightIntensity,
    LobbyColor FogColor, LobbyColor Ambient, LobbyColor Diffuse, LobbyVector3 LightDirection,
    string LightMap, string LightMapObject)
{
    /// <summary>
    /// The number of zone entries the original holds (<c>sceneSettings[32]</c>). [known] S 005013b0
    /// </summary>
    public const int MaxZones = 32;

    /// <summary>
    /// Reads every <c>&lt;setting&gt;</c> of a settings file in file order. A later entry for the same zone replaces an earlier one
    /// when the entries are put into a table by <see cref="Table"/>.
    /// <para>[deviation: crash] S 005013b0: the original does not range-check <c>scene</c>; an entry outside 0..31 is dropped here.</para>
    /// </summary>
    public static IReadOnlyList<LobbyZoneSettings> Read(XDocument document)
    {
        var list = new List<LobbyZoneSettings>();
        foreach (var e in document.Root?.Elements("setting") ?? Enumerable.Empty<XElement>())
        {
            var zone = LobbyXml.Int(e, "scene");
            if (zone is < 0 or >= MaxZones) continue;
            var dir = LobbyXml.Floats(e, "light_dir", 3);
            var len = MathF.Sqrt(dir[0] * dir[0] + dir[1] * dir[1] + dir[2] * dir[2]);
            var n = len > 0 ? new LobbyVector3(dir[0] / len, dir[1] / len, dir[2] / len) : new LobbyVector3(0, 0, 0);
            list.Add(new LobbyZoneSettings(
                zone, LobbyXml.Float(e, "fog_start"), LobbyXml.Float(e, "fog_end"), LobbyXml.Float(e, "shadow_light_intensity"),
                Color(e, "fog_color"), Color(e, "ambient"), Color(e, "diffuse"), n,
                LobbyXml.Str(e, "light_map") ?? "", LobbyXml.Str(e, "light_map_object") ?? ""));
        }
        return list;
    }

    /// <summary>
    /// Puts entries into the zone table (index = zone, null = no entry); the last entry of a zone wins, as the original's
    /// writes into <c>sceneSettings[scene]</c> do.
    /// </summary>
    public static LobbyZoneSettings?[] Table(IEnumerable<LobbyZoneSettings> entries)
    {
        var table = new LobbyZoneSettings?[MaxZones];
        foreach (var s in entries) table[s.Zone] = s;
        return table;
    }

    static LobbyColor Color(XElement e, string name)
    {
        var f = LobbyXml.Floats(e, name, 3);
        return new LobbyColor(f[0], f[1], f[2], 1f);
    }
}

/// <summary>
/// An RGBA colour of floats.
/// </summary>
public readonly record struct LobbyColor(float R, float G, float B, float A);
