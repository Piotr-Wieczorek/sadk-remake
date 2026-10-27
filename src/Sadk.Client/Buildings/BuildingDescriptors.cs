using System.Globalization;
using System.Xml.Linq;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A state clip of a building type (<c>DoorOpen</c>, <c>DoorClose</c>, <c>Working</c>): an animation-only model file
/// played on the type's skeleton, and its timed events (<c>EffectScriptMgr::LoadAnimEvents</c> S 006867d0,
/// animation-models.md §3.12: the <c>&lt;Sound start duration name slot&gt;</c> and
/// <c>&lt;Particle start duration name slot offset&gt;</c> children of the clip's element, on the clip file's own time axis).
/// </summary>
public sealed record BuildingClip(string File, IReadOnlyList<AnimationEvent> Events);

/// <summary>
/// A <c>&lt;Production&gt;</c> child: the animals shown at a farm by productivity (rendering.md §3.9 "Farm props").
/// </summary>
public sealed record BuildingProduction(string? Mesh, string? Model, string? Texture, float Scale, IReadOnlyList<string> Animations,
    IReadOnlyList<string> BoneLinks, IReadOnlyList<string> Locations);

/// <summary>
/// One <c>&lt;Building&gt;</c> of <c>buildings.xml</c> as <c>BuildingDesc::LoadFromXml</c> S 006d3880 reads it (rendering.md
/// §3.9, animation-models.md §3.16): its model, construction frame, turn, entrance distances, LOD values and clips. The
/// defaults are <c>BuildingDesc::ctor</c>'s (S 006a0990) and the root's.
/// </summary>
public sealed class BuildingDescriptor
{
    public required string Name { get; init; }

    /// <summary>
    /// The model: LOD part 0 (its <c>House</c> mesh, else its first), the type's skeleton and the ground decal
    /// (<c>GROUND</c>).
    /// </summary>
    public required string Mesh { get; init; }

    /// <summary>
    /// The construction frame (meshes <c>"0" .. "N − 1"</c>), or null.
    /// </summary>
    public string? Frame { get; init; }

    /// <summary>
    /// The turn about the vertical in degrees (default −30; no shipped type sets it).
    /// </summary>
    public float Heading { get; init; } = -30;

    /// <summary>
    /// The path progress past the entrance at which a settler going in opens the door (default 0.3).
    /// </summary>
    public float EnterDistance { get; init; } = 0.3f;

    /// <summary>
    /// The same for a settler coming out (default 0).
    /// </summary>
    public float LeaveDistance { get; init; }

    /// <summary>
    /// The LOD values, the root's unless the type sets its own; null when neither does.
    /// </summary>
    public float? LodBias { get; init; }

    /// <inheritdoc cref="LodBias"/>
    public float? LodScale { get; init; }

    public BuildingClip? DoorOpen { get; init; }
    public BuildingClip? DoorClose { get; init; }
    public BuildingClip? Working { get; init; }
    public BuildingProduction? Production { get; init; }

    /// <summary>
    /// The LOD parts' model files after part 0 (<c>BuildingDesc::LoadResources</c> S 006d4060): the path up to its first
    /// <c>.</c> plus <c>LOD0</c>, <c>LOD1</c>, ... plus the rest, as long as such a file exists.
    /// </summary>
    public IEnumerable<string> LodFiles(Func<string, bool> exists)
    {
        int dot = Mesh.IndexOf('.');
        if (dot < 0) yield break;
        for (int i = 0; ; i++)
        {
            var path = Mesh[..dot] + "LOD" + i.ToString(CultureInfo.InvariantCulture) + Mesh[dot..];
            if (!exists(path)) yield break;
            yield return path;
        }
    }
}

/// <summary>
/// <c>game/settings/buildings.xml</c> as the original reads it (a presentation document, so a mod's patch counts): the
/// root's LOD values, colour map and variation count, and the types by name. The name a building is looked up by is
/// <c>&lt;tribe name&gt;_&lt;gfx name&gt;</c> [known: <c>BuildingRenderer::AddBuilding</c> S 006a2bf0]: the tribe property's name
/// of the building's placement tribe (<c>NVillage::Building +0x34</c>, <c>ResourceDb_GetNameCStr</c> S 00687340), "_", then
/// <c>BuildingProperty.gfxName</c> (<c>+0x20</c>), compared exactly (length and bytes), as the ordinal comparer here. An attribute that does not parse is reported and
/// its default kept.
/// </summary>
public sealed class BuildingDescriptors
{
    readonly Dictionary<string, BuildingDescriptor> byName = new(StringComparer.Ordinal);

    /// <summary>
    /// The root's <c>lodBias</c> and <c>lodScale</c>, the defaults of every type; null when absent.
    /// </summary>
    public float? LodBias { get; private set; }

    /// <inheritdoc cref="LodBias"/>
    public float? LodScale { get; private set; }

    /// <summary>
    /// The colour map (the root's <c>colorMap</c>, default <see cref="GameSettings.DefaultBuildingColorMap"/>).
    /// </summary>
    public string ColorMap { get; private set; } = GameSettings.DefaultBuildingColorMap;

    /// <summary>
    /// The root's <c>numVariations</c>, 1 without it (S 008819d0).
    /// </summary>
    public int Variations { get; private set; } = 1;

    public IReadOnlyDictionary<string, BuildingDescriptor> ByName => byName;

    /// <summary>
    /// What could not be read.
    /// </summary>
    public List<string> Problems { get; } = new();

    public BuildingDescriptor? Find(string name) => byName.GetValueOrDefault(name);

    /// <summary>
    /// <c>game/settings/buildings.xml</c> of a render context, parsed once for every layer of every map it shows.
    /// </summary>
    public static BuildingDescriptors Of(Sadk.Presentation.Rendering.RenderContext rc) =>
        rc.Shared(() => Parse(rc.Document("game/settings/buildings.xml")));

    public static BuildingDescriptors Parse(XDocument? doc)
    {
        var d = new BuildingDescriptors();
        var root = doc?.Root is { } r && r.Name.LocalName == "Buildings" ? r : doc?.Descendants("Buildings").FirstOrDefault();
        if (root is null)
        {
            d.Problems.Add("buildings.xml: no <Buildings>: no building can be drawn");
            return d;
        }
        d.LodBias = d.Float(root, "lodBias", "<Buildings>");
        d.LodScale = d.Float(root, "lodScale", "<Buildings>");
        d.ColorMap = (string?)root.Attribute("colorMap") ?? d.ColorMap;
        if (d.Float(root, "numVariations", "<Buildings>") is { } n) d.Variations = (int)n;
        foreach (var b in root.Elements("Building"))
        {
            var name = ((string?)b.Attribute("name"))?.Trim();
            var mesh = ((string?)b.Attribute("mesh"))?.Trim();
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(mesh))
            {
                d.Problems.Add($"buildings.xml: a <Building> without name or mesh ({name ?? "no name"})");
                continue;
            }
            if (d.byName.ContainsKey(name))
            {
                d.Problems.Add($"buildings.xml: {name} twice: the first is used");
                continue;
            }
            string where = $"<Building name=\"{name}\">";
            d.byName[name] = new BuildingDescriptor
            {
                Name = name, Mesh = mesh, Frame = ((string?)b.Attribute("frame"))?.Trim() is { Length: > 0 } f ? f : null,
                Heading = d.Float(b, "heading", where) ?? -30,
                EnterDistance = d.Float(b, "enterDistance", where) ?? 0.3f,
                LeaveDistance = d.Float(b, "leaveDistance", where) ?? 0,
                LodBias = d.Float(b, "lodBias", where) ?? d.LodBias,
                LodScale = d.Float(b, "lodScale", where) ?? d.LodScale,
                DoorOpen = Clip(b.Element("DoorOpen")), DoorClose = Clip(b.Element("DoorClose")), Working = Clip(b.Element("Working")),
                Production = d.Production(b.Element("Production"), where),
            };
        }
        return d;

        BuildingClip? Clip(XElement? e)
        {
            if (((string?)e?.Attribute("file"))?.Trim() is not { Length: > 0 } file) return null;
            var events = new List<AnimationEvent>();
            foreach (var c in e!.Elements())
            {
                if (c.Name.LocalName is not ("Sound" or "Particle")) continue;
                string at = $"{e.Name.LocalName} {file}: <{c.Name.LocalName}>";
                events.Add(new AnimationEvent(c.Name.LocalName, d.Float(c, "start", at) ?? 0, d.Float(c, "duration", at) ?? 0,
                    ((string?)c.Attribute("name"))?.Trim() ?? "", (string?)c.Attribute("slot"), d.Offset(c, at)));
            }
            return new BuildingClip(file, events);
        }
    }

    BuildingProduction? Production(XElement? p, string where)
    {
        if (p is null) return null;
        int anims = (int)(Float(p, "numAnims", where) ?? 0), models = (int)(Float(p, "numModels", where) ?? 0);
        List<string> List(string prefix, int count) =>
            Enumerable.Range(0, Math.Max(0, count)).Select(i => (string?)p.Attribute(prefix + i)).OfType<string>().ToList();
        return new BuildingProduction((string?)p.Attribute("mesh"), (string?)p.Attribute("model"), (string?)p.Attribute("texture"),
            Float(p, "scale", where) ?? 1, List("anim", anims), List("boneLink", models), List("location", models));
    }

    // a particle event's offset: three floats (S 006b09f0), a missing one 0; null without the attribute
    float[]? Offset(XElement e, string where)
    {
        if (e.Attribute("offset")?.Value is not { } v) return null;
        var parts = v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var o = new float[3];
        for (int i = 0; i < Math.Min(3, parts.Length); i++)
            if (float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) o[i] = f;
            else Problems.Add($"buildings.xml: {where} offset=\"{v}\" is no list of numbers: 0 is used");
        return o;
    }

    float? Float(XElement e, string attribute, string where)
    {
        if (e.Attribute(attribute)?.Value is not { } v) return null;
        if (float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f;
        Problems.Add($"buildings.xml: {where} {attribute}=\"{v}\" is no number: its default is used");
        return null;
    }
}
