using System.Globalization;
using System.Xml.Linq;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// core.game's <c>visuals/particles.xml</c> (docs/remake/renderer.md §16), a presentation document a mod replaces or
/// patches: the effect folder, the atlas and the sphere normal map, the process shader and the shader of each pass of
/// <c>particle_shader.fx</c>, and the caps per detail level. What is missing is reported and left out.
/// </summary>
public sealed class ParticleLooks
{
    readonly Dictionary<int, string> passShaders = new();
    readonly Dictionary<ParticleDetail, (float Share, int EmittersPerEffect, int Particles)> budgets = new();

    /// <summary>
    /// The folder of the effect files (logical path).
    /// </summary>
    public string EffectFolder { get; private set; } = "";

    /// <summary>
    /// The atlas every effect draws from, as an original reference.
    /// </summary>
    public string Atlas { get; private set; } = "";

    /// <summary>
    /// The hemisphere normal map of passes 1 and 2, as an original reference; empty for none.
    /// </summary>
    public string SphereNormal { get; private set; } = "";

    /// <summary>
    /// The particles' process shader.
    /// </summary>
    public string ProcessShader { get; private set; } = "";

    /// <summary>
    /// What could not be read.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The shader of a pass, or null when the document names none.
    /// </summary>
    public string? PassShader(int pass) => passShaders.GetValueOrDefault(pass);

    /// <summary>
    /// The share of each pool drawn and the caps at a detail level; nothing (share 0) for a level the document does not
    /// name.
    /// </summary>
    public (float Share, int EmittersPerEffect, int Particles) Budget(ParticleDetail detail) =>
        budgets.TryGetValue(detail, out var b) ? b : (0, 0, 0);

    public static ParticleLooks Parse(XDocument? doc)
    {
        var l = new ParticleLooks();
        var root = doc?.Root;
        if (root is null || root.Name.LocalName != "ParticleLooks")
        {
            l.Problems.Add("visuals/particles.xml: no <ParticleLooks>: no particle effect is drawn");
            return l;
        }
        l.EffectFolder = Attr(root.Element("Effects"), "folder");
        var tex = root.Element("Textures");
        l.Atlas = Attr(tex, "atlas");
        l.SphereNormal = (string?)tex?.Attribute("sphereNormal") ?? "";
        var shaders = root.Element("Shaders");
        l.ProcessShader = Attr(shaders, "process");
        foreach (var p in shaders?.Elements("Pass") ?? Enumerable.Empty<XElement>())
        {
            if (int.TryParse((string?)p.Attribute("index"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)
                && ((string?)p.Attribute("shader"))?.Trim() is { Length: > 0 } s) l.passShaders[i] = s;
            else l.Problems.Add($"visuals/particles.xml: a <Pass> without index or shader");
        }
        foreach (var b in root.Elements("Budget"))
        {
            if (!Enum.TryParse<ParticleDetail>((string?)b.Attribute("detail"), true, out var detail))
            {
                l.Problems.Add($"visuals/particles.xml: <Budget detail=\"{(string?)b.Attribute("detail")}\"> is no detail level");
                continue;
            }
            l.budgets[detail] = (Num(b, "share", 1), (int)Num(b, "emittersPerEffect", int.MaxValue), (int)Num(b, "particles", int.MaxValue));
        }
        return l;

        string Attr(XElement? e, string name)
        {
            var v = ((string?)e?.Attribute(name))?.Trim();
            if (string.IsNullOrEmpty(v)) l.Problems.Add($"visuals/particles.xml: <{e?.Name.LocalName ?? "?"} {name}> missing");
            return v ?? "";
        }

        float Num(XElement e, string name, float fallback)
        {
            if (e.Attribute(name)?.Value is not { } v) return fallback;
            if (float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f;
            l.Problems.Add($"visuals/particles.xml: <Budget {name}=\"{v}\"> is no number");
            return fallback;
        }
    }
}
