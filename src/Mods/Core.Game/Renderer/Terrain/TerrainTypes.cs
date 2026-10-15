using System.Globalization;
using System.Xml.Linq;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// How one terrain pattern type is drawn (an entry of <c>shaders/terrain/types.xml</c>).
/// </summary>
/// <param name="Id">the type number of <c>terrain_static_data.xml &lt;Pattern type&gt;</c></param>
/// <param name="Name">a name for reports</param>
/// <param name="Solid">the shader of the opaque pass (a logical path)</param>
/// <param name="Blend">the shader of the blend pass</param>
/// <param name="Mirror">the material reads the planar mirror picture: the terrain asks for the mirror over the blocks
/// that hold such a pattern</param>
/// <param name="EnvironmentCube">the material gets the environment cube map (<c>graphics.xml &lt;Enviroment&gt;&lt;Cubemap&gt;</c>)</param>
/// <param name="Reflections">the type's shaders in other reflection modes (<c>&lt;Reflection&gt;</c> children; roles
/// <c>solid</c> and <c>blend</c>); <see cref="ReflectionVariants.None"/> when it has none</param>
public sealed record TerrainType(int Id, string Name, string Solid, string Blend, bool Mirror, bool EnvironmentCube,
    ReflectionVariants? Reflections = null)
{
    /// <summary>
    /// The shader of a pass (<c>solid</c> or <c>blend</c>) in a reflection mode; <c>fellBack</c> as
    /// <see cref="ReflectionVariants.ShaderFor"/>.
    /// </summary>
    public string? ShaderFor(string pass, ReflectionMode mode, out bool fellBack) =>
        (Reflections ?? ReflectionVariants.None).ShaderFor(pass, mode, pass == "blend" ? Blend : Solid, out fellBack);
}

/// <summary>
/// The terrain pattern types (<c>shaders/terrain/types.xml</c>, a presentation document that mods patch): which shaders
/// draw each type and what its material needs. Nothing in the code knows a particular type; a new one (a glass that
/// mirrors, say) is an entry with its shaders.
/// </summary>
public sealed class TerrainTypes
{
    /// <summary>
    /// The logical path of the table.
    /// </summary>
    public const string Path = "shaders/terrain/types.xml";

    readonly Dictionary<int, TerrainType> byId = new();

    /// <summary>
    /// The entries by type number.
    /// </summary>
    public IReadOnlyDictionary<int, TerrainType> ById => byId;

    /// <summary>
    /// Entries that could not be read, each with the reason.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The table of a document; null gives an empty table with the problem named.
    /// </summary>
    public static TerrainTypes Read(XDocument? doc)
    {
        var t = new TerrainTypes();
        if (doc?.Root is null)
        {
            t.Problems.Add($"{Path}: not found; no terrain is drawn");
            return t;
        }
        foreach (var e in doc.Root.Elements("Type"))
        {
            var id = (string?)e.Attribute("id");
            var solid = (string?)e.Attribute("solid");
            var blend = (string?)e.Attribute("blend");
            if (!int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || solid is null || blend is null)
            {
                t.Problems.Add($"{Path}: <Type id=\"{id}\"> needs a numeric id and both solid and blend");
                continue;
            }
            t.byId[n] = new TerrainType(n, (string?)e.Attribute("name") ?? $"type {n}", solid, blend, Flag(e, "mirror"), Flag(e, "environmentCube"),
                ReflectionVariants.Read(e, $"{Path}: <Type id=\"{id}\">", t.Problems));
        }
        return t;
    }

    /// <summary>
    /// The entry of a type number, or null.
    /// </summary>
    public TerrainType? Get(int type) => byId.TryGetValue(type, out var t) ? t : null;

    static bool Flag(XElement e, string name) => string.Equals((string?)e.Attribute(name), "true", StringComparison.OrdinalIgnoreCase);
}
