using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// One pass of a material's level of detail (<c>&lt;pass&gt;</c>; <c>MaterialManager</c> S 0050c300).
/// </summary>
/// <param name="Names"><c>name</c> split on commas: <c>std</c>, <c>shadow</c>, <c>mirror</c></param>
/// <param name="Shader"><c>shader</c>: the effect file</param>
/// <param name="Technique"><c>technique</c></param>
/// <param name="TransparentShader"><c>transparent_shader</c>, null without the attribute</param>
/// <param name="TransparentTechnique"><c>transparent_technique</c>, null without the attribute</param>
/// <param name="AlphaSorting"><c>alpha_sorting</c> (<c>true</c> case-insensitively), null without the attribute</param>
public sealed record LobbyMaterialPass(
    IReadOnlyList<string> Names, string Shader, string Technique, string? TransparentShader, string? TransparentTechnique, bool? AlphaSorting)
{
    /// <summary>
    /// Whether the pass is used for <paramref name="name"/> (<c>std</c>, <c>shadow</c>, <c>mirror</c>), without regard to case.
    /// </summary>
    public bool Serves(string name) => Names.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// One level of detail of a material (<c>&lt;lod&gt;</c>): either a <c>default</c> one or one for a combination of
/// <c>shadow</c> and <c>pplighting</c>, optionally <c>instanced</c>. How the renderer picks among them is the rendering
/// spec's matter. [TODO] S 0050c300: the selection rule is not modelled here.
/// </summary>
/// <param name="IsDefault"><c>default="true"</c>: the level that serves every setting</param>
/// <param name="Shadow"><c>shadow</c>, null without the attribute</param>
/// <param name="PerPixelLighting"><c>pplighting</c>, null without the attribute</param>
/// <param name="Instanced"><c>instanced</c>, false without the attribute</param>
/// <param name="Passes">The passes in file order</param>
public sealed record LobbyMaterialLod(
    bool IsDefault, bool? Shadow, bool? PerPixelLighting, bool Instanced, IReadOnlyList<LobbyMaterialPass> Passes);

/// <summary>
/// A material of <c>config/materials.xml</c>.
/// </summary>
/// <param name="Name">The material's name as written</param>
/// <param name="Lods">Its levels of detail in file order</param>
public sealed record LobbyMaterial(string Name, IReadOnlyList<LobbyMaterialLod> Lods);

/// <summary>
/// The lobby's materials (<c>config/materials.xml</c>, S 0050c300; lobby-world-client.md §6.2).
/// </summary>
public sealed class LobbyMaterials
{
    readonly Dictionary<string, LobbyMaterial> byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The materials in file order.
    /// </summary>
    public IReadOnlyList<LobbyMaterial> All { get; }

    LobbyMaterials(IReadOnlyList<LobbyMaterial> all)
    {
        All = all;
        foreach (var m in all) byName.TryAdd(m.Name, m);
    }

    /// <summary>
    /// A material by name without regard to case [inferred], or null.
    /// </summary>
    public LobbyMaterial? Find(string name) => byName.GetValueOrDefault(name);

    /// <summary>
    /// Reads every <c>&lt;material&gt;</c> with its <c>&lt;lod&gt;</c> and <c>&lt;pass&gt;</c> children.
    /// </summary>
    public static LobbyMaterials Read(XDocument document)
    {
        var all = new List<LobbyMaterial>();
        foreach (var m in document.Root?.Elements("material") ?? Enumerable.Empty<XElement>())
        {
            var lods = new List<LobbyMaterialLod>();
            foreach (var l in m.Elements("lod"))
            {
                var passes = l.Elements("pass").Select(p => new LobbyMaterialPass(
                    (LobbyXml.Str(p, "name") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    LobbyXml.Str(p, "shader") ?? "", LobbyXml.Str(p, "technique") ?? "",
                    LobbyXml.Str(p, "transparent_shader"), LobbyXml.Str(p, "transparent_technique"),
                    Bool(p, "alpha_sorting"))).ToList();
                lods.Add(new LobbyMaterialLod(Bool(l, "default") ?? false, Bool(l, "shadow"), Bool(l, "pplighting"), Bool(l, "instanced") ?? false, passes));
            }
            all.Add(new LobbyMaterial(LobbyXml.Str(m, "name") ?? "", lods));
        }
        return new LobbyMaterials(all);
    }

    static bool? Bool(XElement e, string name) =>
        LobbyXml.Str(e, name) is { } s ? s.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) : null;
}
