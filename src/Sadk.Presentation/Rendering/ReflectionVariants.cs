using System.Xml.Linq;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The shaders a reflective material draws with in each reflection mode (<see cref="RenderSettings.Reflections"/>,
/// docs/remake/renderer.md §8.3), from the <c>&lt;Reflection&gt;</c> children of its entry in a data table
/// (<c>shaders/terrain/types.xml</c>, <c>shaders/fx-map.xml</c>, <c>shaders/water/water.xml</c>). A child names a mode
/// and, for each of the entry's shader roles it replaces in that mode, a shader:
/// <code><![CDATA[
/// <Type id="6" name="ice" solid="shaders/terrain/ice.gdshader" blend="shaders/terrain/ice_blend.gdshader" mirror="true">
///   <Reflection mode="ScreenSpace" solid="shaders/terrain/ice_ssr.gdshader" blend="shaders/terrain/ice_ssr_blend.gdshader"/>
/// </Type>
/// ]]></code>
/// The entry's own shaders are its planar ones. They read the planar picture through
/// <c>shaders/sadk/reflection_planar.gdshaderinc</c>, which finds nothing while the picture is not drawn, and then take
/// the material's no-mirror path; so a mode without a variant still draws, without reflection.
/// </summary>
public sealed class ReflectionVariants
{
    readonly Dictionary<ReflectionMode, Dictionary<string, string>> byMode = new();

    /// <summary>
    /// No variants: the entry's own shaders in every mode.
    /// </summary>
    public static ReflectionVariants None { get; } = new();

    /// <summary>
    /// The modes the entry has variants for.
    /// </summary>
    public IEnumerable<ReflectionMode> Modes => byMode.Keys;

    /// <summary>
    /// Whether the entry has a variant for a mode.
    /// </summary>
    public bool Has(ReflectionMode mode) => byMode.ContainsKey(mode);

    /// <summary>
    /// The <c>&lt;Reflection&gt;</c> children of a table entry; a child with an unknown mode is a problem named after
    /// <c>where</c>, and is left out.
    /// </summary>
    public static ReflectionVariants Read(XElement entry, string where, List<string> problems)
    {
        var children = entry.Elements("Reflection").ToList();
        if (children.Count == 0) return None;
        var v = new ReflectionVariants();
        foreach (var r in children)
        {
            var mode = (string?)r.Attribute("mode");
            if (!Enum.TryParse<ReflectionMode>(mode, ignoreCase: false, out var m) || !Enum.IsDefined(m))
            {
                problems.Add($"{where}: <Reflection mode=\"{mode}\"> names no mode ({string.Join(", ", Enum.GetNames<ReflectionMode>())})");
                continue;
            }
            v.byMode[m] = r.Attributes().Where(a => a.Name.LocalName != "mode")
                           .ToDictionary(a => a.Name.LocalName, a => a.Value, StringComparer.Ordinal);
        }
        return v;
    }

    /// <summary>
    /// The shader of a role in a mode: the mode's variant; else, in <see cref="ReflectionMode.Off"/> and
    /// <see cref="ReflectionMode.ScreenSpace"/>, the Off variant; else <c>own</c>, the entry's own shader (which draws
    /// without reflection when no planar picture is drawn). <c>fellBack</c> is true when the mode is ScreenSpace and the
    /// entry has no ScreenSpace variant for the role, so it is drawn without reflection.
    /// </summary>
    public string? ShaderFor(string role, ReflectionMode mode, string? own, out bool fellBack)
    {
        fellBack = false;
        if (Get(mode, role) is { } exact) return exact;
        if (mode == ReflectionMode.ScreenSpace) fellBack = true;
        if (mode != ReflectionMode.Planar && Get(ReflectionMode.Off, role) is { } off) return off;
        return own;
    }

    string? Get(ReflectionMode mode, string role) =>
        byMode.TryGetValue(mode, out var roles) && roles.TryGetValue(role, out var path) ? path : null;
}
