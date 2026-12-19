using System.Xml.Linq;

namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// The terrain patterns in file order, which is the blend rank.
    /// </summary>
    public List<TerrainPattern> Patterns { get; } = new();

    /// <summary>
    /// <c>terrain_static_data.xml</c>'s patterns.
    /// </summary>
    void ReadTerrainPatterns(XDocument t2)
    {
        // TerrainPatterns_RegisterFromXml S 006bade0: a second <Pattern> of a known name is ignored; texScale and nrmScale
        // default to 1 1; transition, type and the specular values are only written when present, so an absent one keeps
        // the value the slot was constructed with: every slot comes from TerrainPatternDef::NewArray S 006ba520, which
        // runs TerrainPatternDef::ctor S 006ba3f0 (transition 0, type 0, specularIntensity 0, specularPower 1).
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in t2.Descendants("Pattern"))
        {
            var name = p.Attribute("name")?.Value ?? "";
            if (!seen.Add(name)) continue;
            Patterns.Add(new TerrainPattern
            {
                Rank = Patterns.Count, Name = name,
                Alias = p.Attribute("alias")?.Value, Texture = p.Attribute("texture")?.Value, Normal = p.Attribute("normal")?.Value,
                TexScale = Vec(p, "texScale", 1, 1), NrmScale = Vec(p, "nrmScale", 1, 1),
                Transition = (int)Num(p, "transition", 0), Type = TypeNumber(p), TypeName = TypeNameOf(p),
                SpecularIntensity = Num(p, "specularIntensity", 0), SpecularPower = Num(p, "specularPower", 1),
                ParallaxHeight = Num(p, "parallaxHeight", 0), Depth = p.Attribute("depth")?.Value,
            });
        }
    }

    // a pattern's type: a number (the original's, Num), or the name of a look of a mod or a map, whose number the terrain's type table
    // gives it (-1 until then)
    static int TypeNumber(XElement p) => TypeNameOf(p) is null ? (int)Num(p, "type", 0) : -1;

    static string? TypeNameOf(XElement p) =>
        p.Attribute("type")?.Value is { } v && TryFloats(v) is null && v.Trim().Length > 0 ? v.Trim() : null;
}

/// <summary>
/// One terrain <c>&lt;Pattern&gt;</c> (<c>TerrainPatterns_RegisterFromXml</c> S 006bade0): its textures, scales and shading values.
/// </summary>
public sealed class TerrainPattern
{
    /// <summary>
    /// The index in file order, the pattern's blend rank.
    /// </summary>
    public int Rank;

    /// <summary>
    /// The pattern's name.
    /// </summary>
    public string Name = "";

    /// <summary>
    /// The <c>alias</c>, <c>texture</c> and <c>normal</c> references; null when absent.
    /// </summary>
    public string? Alias, Texture, Normal;

    /// <summary>
    /// <c>texScale</c> and <c>nrmScale</c>; 1 1 when absent.
    /// </summary>
    public float[] TexScale = { 1, 1 }, NrmScale = { 1, 1 };

    /// <summary>
    /// The transition mask index and the shading type; 0 when absent (TerrainPatternDef::ctor S 006ba3f0). A type given by name
    /// (<see cref="TypeName"/>) is -1 here until the terrain's type table gives it its number.
    /// </summary>
    public int Transition, Type;

    /// <summary>
    /// The <c>type</c> when it names a look instead of numbering it (<c>type="map.&lt;id&gt;.glow"</c>, the remake's own: the looks of mods
    /// and maps have names, their numbers are given at the load, docs/remake/renderer.md §10.6); null for a number. The original's
    /// <c>type</c> is always a number.
    /// </summary>
    public string? TypeName;

    /// <summary>
    /// <c>specularIntensity</c> and <c>specularPower</c>; 0 and 1 when absent (TerrainPatternDef::ctor S 006ba3f0).
    /// </summary>
    public float SpecularIntensity, SpecularPower = 1;

    /// <summary>
    /// <c>parallaxHeight</c> (<c>def+0x7c</c>, read by S 006bade0 when present; 0 when absent, TerrainPatternDef::ctor S 006ba3f0): how
    /// deep the pattern's depth map reaches below the ground, in world units. Every shipped pattern that names it says 0.0; the remake
    /// draws it only for a pattern with a <see cref="Depth"/> map (docs/remake/renderer.md §25 item 3, the setting Terrain parallax).
    /// </summary>
    public float ParallaxHeight;

    /// <summary>
    /// <c>depth</c>, the remake's own attribute: the pattern's depth map (one channel, 1 the ground's surface, 0 the deepest point
    /// <see cref="ParallaxHeight"/> reaches), tiled as the normal map; null when absent. The original has no such map.
    /// </summary>
    public string? Depth;
}
