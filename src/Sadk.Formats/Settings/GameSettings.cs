using System.Globalization;
using System.Xml.Linq;
using Sadk.Formats.Container;
using Sadk.Formats.Install;

namespace Sadk.Formats.Settings;

/// <summary>
/// The presentation settings a map view needs, read from the XML files of <c>data/game/settings</c>
/// (sadk-resurrected/docs/sim/rendering.md §6). <c>[data]</c> in a path is <c>data/game</c>.
/// <para>
/// Every value comes from the files. Where an attribute is absent, a value applies only when it is the original
/// executable's own default, cited with its address; otherwise the value stays absent (null, or -1 for an index) and
/// <see cref="Problems"/> names it, so the renderer reports it and does without, instead of drawing with a value the
/// data never gave.
/// </para>
/// </summary>
public sealed class GameSettings
{
    public string GameData { get; }                               // <install>/data/game
    /// <summary>
    /// <c>&lt;Map scaling&gt;</c>: step x, height scale, step z (rendering.md §2.1); null when absent.
    /// </summary>
    public (float X, float Height, float Z)? MapScaling;
    public List<TerrainPattern> Patterns { get; } = new();         // in file order = blend rank
    public List<string> Transitions { get; } = new();              // mask textures by index
    public List<WaterPreset> WaterPresets { get; } = new();
    public WaterParams Water = new();
    public Dictionary<string, LandscapeElement> Elements { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, AnimalGfx> Animals { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// <c>local_enviroment.xml &lt;Enviroment&gt;</c> (MapEnvData::LoadDefaultsXml S 006aec60, EnvData::LoadFromXml
    /// S 006ae0b0, which keep a field unchanged when its attribute is absent); null when the file, the element or one
    /// of its attributes is absent.
    /// </summary>
    public EnvData? DefaultEnvironment;

    /// <summary>
    /// <c>&lt;Street width&gt;</c>; null when absent.
    /// </summary>
    public float? StreetWidth;

    /// <summary>
    /// <c>graphics.xml &lt;Street&gt;</c> (<c>ai::gfx::StreetRenderer::LoadConfigXml</c> S 006c3f10); null when the element is
    /// absent.
    /// </summary>
    public StreetGfx? Street;
    /// <summary>
    /// &lt;Landscape&gt;&lt;ResourceFX minTime maxTime&gt;: the interval of the resource hints in whole seconds
    /// (Landscape_LoadSettingsXml S 00689bf0, GetAttrInt; code defaults 10 and 30, S 00881554).
    /// </summary>
    public int ResourceFxMinTime = 10, ResourceFxMaxTime = 30;
    /// <summary>
    /// <c>&lt;Landscape lodDistance&gt;</c>: the base distance of the terrain's levels of detail (rendering.md §3.3;
    /// <c>Landscape_LoadSettingsXml</c> S 00689bf0 into <c>g_Landscape_LodDistance</c> S 0088d478, which is 0 until it is read).
    /// </summary>
    public float LandscapeLodDistance;
    /// <summary>
    /// <c>settings\buildings.xml</c> (BuildingDesc::LoadFromXml S 006d3880, rendering.md §3.9): the types by name and the root's
    /// colour map, variation count (1 without the attribute, S 008819d0) and LOD defaults.
    /// </summary>
    public Dictionary<string, BuildingGfx> Buildings { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// The root's <c>colorMap</c>; the code's default without it (<see cref="DefaultBuildingColorMap"/>, rendering.md §3.9).
    /// </summary>
    public string BuildingColorMap = DefaultBuildingColorMap;

    /// <summary>
    /// The colour map of the buildings when <c>buildings.xml</c>'s root has no <c>colorMap</c>: the exe's literal at
    /// S 007f9070, which <c>Scene_LoadBuildingsXml</c> takes at S 006822a1 [known].
    /// </summary>
    public const string DefaultBuildingColorMap = @"[data]\buildings\colors.tga";
    public int BuildingVariations = 1;

    /// <summary>
    /// The root's <c>lodBias</c> and <c>lodScale</c>, the defaults of every building (BuildingDesc::ctor S 006a0990); null
    /// when absent.
    /// </summary>
    public float? BuildingLodBias, BuildingLodScale;
    public List<(string Name, string Texture, float Rotation)> Skydomes { get; } = new();   // by the .bin's skydome index

    /// <summary>
    /// <c>&lt;Enviroment&gt;&lt;Cubemap texture&gt;</c>: the environment cube map the swamp patterns mirror (terrain_shader.fx type 2).
    /// </summary>
    public string? EnvironmentCube;

    /// <summary>
    /// The settings files that were not there.
    /// </summary>
    public List<string> Missing { get; } = new();

    /// <summary>
    /// Attributes the renderer needs that the files do not give and the original has no default for
    /// (<c>graphics.xml: &lt;Map scaling&gt;</c>, <c>graphics.xml: WaterProperty Default: waterColor</c>, ...).
    /// </summary>
    public List<string> Problems { get; } = new();

    GameSettings(string gameData) => GameData = gameData;

    /// <summary>
    /// The settings files of an installation's <c>data</c> folder (encrypted or plain).
    /// </summary>
    public static GameSettings Load(string dataFolder)
    {
        var gameData = Path.Combine(dataFolder, "game");
        return Load(name => Xml(Path.Combine(gameData, "settings", name)), gameData);
    }

    /// <summary>
    /// The settings from documents the caller provides by file name (<c>graphics.xml</c>, <c>terrain_static_data.xml</c>,
    /// <c>map_objects.xml</c>, <c>animals.xml</c>, <c>buildings.xml</c>, <c>local_enviroment.xml</c>): the game passes its mod set's
    /// merged and patched presentation documents (<c>game/settings/&lt;name&gt;</c>). A file the function does not have (null)
    /// reads as empty, so its defaults apply; <c>Missing</c> names it. <c>gameData</c> is only for <c>Resolve</c>.
    /// </summary>
    public static GameSettings Load(Func<string, XDocument?> documents, string gameData = "")
    {
        var s = new GameSettings(gameData);
        XDocument Doc(string name)
        {
            if (documents(name) is { Root: not null } d) return d;
            s.Missing.Add(name);
            return new XDocument(new XElement("Missing"));
        }

        var g = Doc("graphics.xml");
        if (g.Descendants("Map").FirstOrDefault()?.Attribute("scaling") is { } sc && Floats(sc.Value) is { Length: >= 3 } v)
            s.MapScaling = (v[0], v[1], v[2]);
        else s.Problems.Add("graphics.xml: <Map scaling>");
        if (g.Descendants("Street").FirstOrDefault() is { } st)
        {
            s.StreetWidth = Opt(st, "width");
            s.Street = StreetGfx.Read(st, s.Problems);
        }
        if (g.Descendants("Landscape").FirstOrDefault() is { } land && Opt(land, "lodDistance") is { } lod) s.LandscapeLodDistance = lod;
        else s.Problems.Add("graphics.xml: <Landscape lodDistance> (the terrain's levels of detail use the program's 0)");
        if (g.Descendants("Landscape").Elements("ResourceFX").FirstOrDefault() is { } fx)
        {
            if (int.TryParse(fx.Attribute("minTime")?.Value.Trim(), out var a)) s.ResourceFxMinTime = a;
            if (int.TryParse(fx.Attribute("maxTime")?.Value.Trim(), out var b)) s.ResourceFxMaxTime = b;
        }
        foreach (var t in g.Descendants("Transitions").Elements("Transition")) s.Transitions.Add(t.Attribute("texture")!.Value);
        if (g.Descendants("Enviroment").Elements("Cubemap").FirstOrDefault()?.Attribute("texture")?.Value is { } cube) s.EnvironmentCube = cube;
        foreach (var d in g.Descendants("Enviroment").Elements("Skydome"))
            s.Skydomes.Add((d.Attribute("name")?.Value ?? "", d.Attribute("texture")?.Value ?? "", Num(d, "rotation", 0)));
        // Gfx_Water_LoadFromXml S 006a93c0: the <Water> values go into globals that start at zero (S 0088d9b4..d9d8), so
        // an absent one is 0. A preset's fields stay as the empty slot left them (Gfx_WaterPreset_ctor S 006a8880 sets
        // only the strings), except shallowColor and deepColor, which default to the globals S 00881ae0 (0, 0.8, 0.3) and
        // S 00881af0 (0, 0, 0.05) as the executable initialises them.
        if (g.Descendants("Water").FirstOrDefault() is { } w)
        {
            s.Water = new WaterParams
            {
                PhaseSpeed0 = Vec(w, "phaseSpeed0", 0, 0), PhaseSpeed1 = Vec(w, "phaseSpeed1", 0, 0),
                Tex0Rot = Num(w, "tex0Rot", 0), Tex1Rot = Num(w, "tex1Rot", 0),
            };
            foreach (var p in w.Elements("WaterProperty"))
            {
                var name = p.Attribute("name")?.Value ?? "";
                float[]? Need(string a, int n)
                {
                    var v = Opt(p, a, n);
                    if (v is null) s.Problems.Add($"graphics.xml: WaterProperty {name}: {a}");
                    return v;
                }
                s.WaterPresets.Add(new WaterPreset
                {
                    Name = name,
                    WaterColor = Need("waterColor", 3), WaveColor = Need("waveColor", 3), Opacity = Need("opacity", 2),
                    ReflectionFactor = Need("reflectionFactor", 1)?[0], ReflectionNoise = Need("reflectionNoise", 2),
                    NormalMap0 = p.Attribute("normalMap0")?.Value, NormalMap1 = p.Attribute("normalMap1")?.Value,
                    ShallowColor = Opt(p, "shallowColor", 3) ?? new[] { 0f, 0.8f, 0.3f },
                    DeepColor = Opt(p, "deepColor", 3) ?? new[] { 0f, 0f, 0.05f },
                });
            }
        }

        // TerrainPatterns_RegisterFromXml S 006bade0: a second <Pattern> of a known name is ignored; texScale and nrmScale
        // default to 1 1; transition, type and the specular values are only written when present, so an absent one keeps
        // the value the slot was constructed with: every slot comes from TerrainPatternDef::NewArray S 006ba520, which
        // runs TerrainPatternDef::ctor S 006ba3f0 (transition 0, type 0, specularIntensity 0, specularPower 1).
        var t2 = Doc("terrain_static_data.xml");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in t2.Descendants("Pattern"))
        {
            var name = p.Attribute("name")?.Value ?? "";
            if (!seen.Add(name)) continue;
            s.Patterns.Add(new TerrainPattern
            {
                Rank = s.Patterns.Count, Name = name,
                Alias = p.Attribute("alias")?.Value, Texture = p.Attribute("texture")?.Value, Normal = p.Attribute("normal")?.Value,
                TexScale = Vec(p, "texScale", 1, 1), NrmScale = Vec(p, "nrmScale", 1, 1),
                Transition = (int)Num(p, "transition", 0), Type = (int)Num(p, "type", 0),
                SpecularIntensity = Num(p, "specularIntensity", 0), SpecularPower = Num(p, "specularPower", 1),
            });
        }

        // MapObjDefs_ParseLandscapeElement S 0068f200: an element without mesh or shader is not stored; its defaults for
        // absent attributes: rot 0 0, the three scales 1 1, offset 0 0, shadowCast and shadowReceive true, blendMode 0,
        // alignOnWater and transparent false (rendering.md §3.11).
        var mo = Doc("map_objects.xml");
        foreach (var e in mo.Descendants("LandscapeElement"))
        {
            var mesh = e.Attribute("mesh")?.Value; var shader = e.Attribute("shader")?.Value;
            var name = e.Attribute("name")?.Value;
            if (mesh is null || shader is null || name is null) continue;
            s.Elements.TryAdd(name, new LandscapeElement
            {
                Name = name, Mesh = mesh, Shader = shader, Type = e.Attribute("type")?.Value,
                Rot = Vec(e, "rot", 0, 0), ScaleX = Vec(e, "scaleX", 1, 1), ScaleY = Vec(e, "scaleY", 1, 1), ScaleZ = Vec(e, "scaleZ", 1, 1),
                Offset = Vec(e, "offset", 0, 0), AlignOnWater = Bool(e, "alignOnWater"), BlendMode = (int)Num(e, "blendMode", 0),
                Transparent = Bool(e, "transparent"),
                ShadowCast = e.Attribute("shadowCast") is null || Bool(e, "shadowCast"),          // default true
                ShadowReceive = e.Attribute("shadowReceive") is null || Bool(e, "shadowReceive"),
                // meshType: "extended" 1, "none" 2, anything else 0 (exact compares, S 0068f200)
                MeshNone = e.Attribute("meshType")?.Value == "none",
                MeshExtended = e.Attribute("meshType")?.Value == "extended",
                // priority: 0 when absent (read at S 0068f57b)
                Priority = (int)Num(e, "priority", 0),
            });
        }

        var an = Doc("animals.xml");
        foreach (var e in an.Root!.Elements())
            s.Animals[e.Name.LocalName] = new AnimalGfx
            {
                Name = e.Name.LocalName, Model = e.Attribute("model")?.Value, Mesh = e.Attribute("mesh")?.Value,
                Scale = Opt(e, "scale"),
                Animations = e.Descendants("Animation").Select(a => (a.Attribute("name")?.Value ?? "", a.Attribute("filename")?.Value ?? "")).ToList(),
            };

        var bx = Doc("buildings.xml");
        if (bx.Descendants("Buildings").FirstOrDefault() is { } broot)
        {
            s.BuildingColorMap = broot.Attribute("colorMap")?.Value ?? s.BuildingColorMap;
            s.BuildingVariations = (int)Num(broot, "numVariations", 1);
            s.BuildingLodBias = Opt(broot, "lodBias"); s.BuildingLodScale = Opt(broot, "lodScale");
            foreach (var b in broot.Elements("Building"))
            {
                var name = b.Attribute("name")?.Value;
                if (name is null || b.Attribute("mesh")?.Value is not { } mesh) continue;
                s.Buildings.TryAdd(name, new BuildingGfx
                {
                    Name = name, Mesh = mesh, Frame = b.Attribute("frame")?.Value,
                    Heading = Num(b, "heading", -30),                          // BuildingDesc::ctor S 006a0990
                    DoorOpen = b.Element("DoorOpen")?.Attribute("file")?.Value, DoorClose = b.Element("DoorClose")?.Attribute("file")?.Value,
                    Working = b.Element("Working")?.Attribute("file")?.Value,
                });
            }
        }

        if (Doc("local_enviroment.xml").Descendants("Enviroment").FirstOrDefault() is { } env)
        {
            var absent = new[] { "skydomeindex", "lightheading", "lightelevation", "background", "lightambient", "lightcolor", "shadowIntensity", "fog" }
                .Where(a => env.Attribute(a) is null).ToList();
            if (absent.Count > 0) s.Problems.Add($"local_enviroment.xml: <Enviroment> {string.Join(", ", absent)}");
            else
                s.DefaultEnvironment = new EnvData
                {
                    Skydome = (int)Num(env, "skydomeindex", 0), Heading = (int)Num(env, "lightheading", 0), Elevation = (int)Num(env, "lightelevation", 0),
                    Background = Opt(env, "background", 3)!, Ambient = Opt(env, "lightambient", 3)!, LightColor = Opt(env, "lightcolor", 3)!,
                    ShadowIntensity = Num(env, "shadowIntensity", 0), Fog = Opt(env, "fog", 2)!,
                };
        }
        return s;
    }

    /// <summary>
    /// The file under data/game an original reference names (<see cref="OriginalReference.Readings"/>):
    /// <c>[data]\map\textures\x.dds</c> → <c>&lt;GameData&gt;/map/textures/x.dds</c>, matched without regard to case; the
    /// last reading's path when no reading is a file.
    /// </summary>
    public string Resolve(string path)
    {
        string? last = null;
        foreach (var p in OriginalReference.Readings(path))
        {
            var full = Path.Combine(GameData, p.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full)) return full;
            if (FindIgnoringCase(GameData, p.Split('/')) is { } found) return found;
            last = full;
        }
        return last!;
    }

    /// <summary>
    /// The data names files without regard to case (Windows); on other systems each part is matched.
    /// </summary>
    static string? FindIgnoringCase(string dir, string[] parts)
    {
        foreach (var part in parts)
        {
            if (part.Length == 0) continue;
            var next = Directory.Exists(dir)
                ? Directory.EnumerateFileSystemEntries(dir).FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase))
                : null;
            if (next is null) return null;
            dir = next;
        }
        return File.Exists(dir) ? dir : null;
    }

    internal static XDocument Xml(string path) => ParseXml(SadkContainer.ReadFile(path));

    /// <summary>
    /// A settings file's plain bytes as XML: Latin-1 text, a leading UTF-8 byte-order mark skipped.
    /// </summary>
    public static XDocument ParseXml(byte[] plain)
    {
        var text = System.Text.Encoding.Latin1.GetString(plain);
        if (text.StartsWith("ï»¿")) text = text[3..];               // UTF-8 BOM read as Latin-1
        return XDocument.Parse(text);
    }

    internal static float[] Floats(string s) =>
        s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
    static float Num(XElement e, string a, float def) => e.Attribute(a) is { } v ? Floats(v.Value)[0] : def;

    /// <summary>
    /// The first <c>n</c> numbers of an attribute; null when it is absent or has fewer.
    /// </summary>
    static float[]? Opt(XElement e, string a, int n) =>
        e.Attribute(a) is { } v && Floats(v.Value) is { } f && f.Length >= n ? f[..n] : null;

    static float? Opt(XElement e, string a) => Opt(e, a, 1)?[0];
    static bool Bool(XElement e, string a) => e.Attribute(a)?.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true;
    static float[] Vec(XElement e, string a, params float[] def)
    {
        if (e.Attribute(a) is not { } v) return def;
        var f = Floats(v.Value);
        return f.Length >= def.Length ? f : f.Concat(def.Skip(f.Length)).ToArray();
    }
}

public sealed class TerrainPattern
{
    public int Rank;
    public string Name = "";
    public string? Alias, Texture, Normal;
    public float[] TexScale = { 1, 1 }, NrmScale = { 1, 1 };

    /// <summary>
    /// The transition mask index and the shading type; 0 when absent (TerrainPatternDef::ctor S 006ba3f0).
    /// </summary>
    public int Transition, Type;

    /// <summary>
    /// <c>specularIntensity</c> and <c>specularPower</c>; 0 and 1 when absent (TerrainPatternDef::ctor S 006ba3f0).
    /// </summary>
    public float SpecularIntensity, SpecularPower = 1;
}

/// <summary>
/// One <c>&lt;WaterProperty&gt;</c>. A value the preset does not give is null (the original has no default for it);
/// <c>ShallowColor</c> and <c>DeepColor</c> fall back to the executable's own defaults.
/// </summary>
public sealed class WaterPreset
{
    public string Name = "";
    public float[]? WaterColor, WaveColor, Opacity, ReflectionNoise;
    public float? ReflectionFactor;
    public float[] ShallowColor = null!, DeepColor = null!;
    public string? NormalMap0, NormalMap1;

    /// <summary>
    /// Whether every value the water shader needs is there.
    /// </summary>
    public bool IsComplete => WaterColor is not null && WaveColor is not null && Opacity is not null && ReflectionNoise is not null
                              && ReflectionFactor is not null;
}

public sealed class WaterParams
{
    public float[] PhaseSpeed0 = { 0, 0 }, PhaseSpeed1 = { 0, 0 };
    public float Tex0Rot, Tex1Rot;                                  // degrees
}

public sealed class LandscapeElement
{
    public string Name = "", Mesh = "", Shader = "";
    public string? Type;
    public float[] Rot = null!, ScaleX = null!, ScaleY = null!, ScaleZ = null!, Offset = null!;
    public bool AlignOnWater, MeshNone, Transparent, ShadowCast = true, ShadowReceive = true;
    /// <summary>
    /// <c>meshType="extended"</c> (mesh type 1, <c>MapObjDefs_ParseLandscapeElement</c> S 0068f200, compared exactly): drawn as
    /// a scattered cluster of its subsets (<c>S2CG::ExtendedMeshData</c>, made by <c>InstanceMeshRenderer::LoadMesh</c>
    /// S 006b9690).
    /// </summary>
    public bool MeshExtended;
    public int BlendMode;
    /// <summary>
    /// <c>priority</c> (<c>MapObjDefs_ParseLandscapeElement</c> S 0068f200, read at S 0068f57b; 0 when absent): the detail level
    /// from which the element is drawn. <c>MapObjLayer::RenderEntries</c> S 0068d360 draws an element only while its priority
    /// is not above the pass's detail level; the minimap's overview passes level 0 (<c>RenderWaterPass</c> S 00688f70).
    /// </summary>
    public int Priority;
}

public sealed class BuildingGfx
{
    public string Name = "", Mesh = "";
    public string? Frame, DoorOpen, DoorClose, Working;
    public float Heading = -30;
}

public sealed class AnimalGfx
{
    public string Name = "";
    public string? Model, Mesh;
    public float? Scale;
    public List<(string Name, string File)> Animations = new();
}

/// <summary>
/// One environment (<c>EnvData</c>): from a map's <c>.bin</c> sidecar (map-format.md §4.17) or <c>local_enviroment.xml</c>.
/// </summary>
public sealed class EnvData
{
    // every reader sets every value (ParseBin, FromXml, local_enviroment.xml); these are only zeros of the right size
    public int Skydome, Heading, Elevation;
    public float[] Background = new float[3], Ambient = new float[3], LightColor = new float[3], Fog = new float[2];
    public float ShadowIntensity;
    /// <summary>
    /// Local environments of the map (EnvSphere): the same values, weighted by the camera's distance to a centre.
    /// </summary>
    public List<(float CentreX, float CentreZ, float Inner, float Outer, EnvData Env)> Spheres { get; } = new();

    /// <summary>
    /// The map's <c>&lt;name&gt;.bin</c> (ai::render::MapEnvData::LoadBin S 006aea80); null when absent or too short.
    /// </summary>
    public static EnvData? LoadBin(string path) => File.Exists(path) ? ParseBin(File.ReadAllBytes(path)) : null;

    /// <summary>
    /// The <c>.bin</c> sidecar's bytes (map-format.md §4.17); null when too short.
    /// </summary>
    public static EnvData? ParseBin(byte[] b)
    {
        if (b.Length < 64) return null;
        float F(int o) => BitConverter.ToSingle(b, o);
        // 12 floats: background, ambient and light colour interleaved per component, shadow intensity, fog start, end
        EnvData Values(int o, EnvData into)
        {
            var c = Enumerable.Range(0, 9).Select(i => F(o + 4 * i)).ToArray();
            into.Background = new[] { c[0], c[3], c[6] }; into.Ambient = new[] { c[1], c[4], c[7] }; into.LightColor = new[] { c[2], c[5], c[8] };
            into.ShadowIntensity = F(o + 0x24); into.Fog = new[] { F(o + 0x28), F(o + 0x2c) };
            return into;
        }
        var env = Values(0x0c, new EnvData { Skydome = BitConverter.ToInt32(b, 0), Heading = BitConverter.ToInt32(b, 4), Elevation = BitConverter.ToInt32(b, 8) });
        int count = BitConverter.ToInt32(b, 0x3c);
        for (int k = 0; k < count && 0x40 + 64 * (k + 1) <= b.Length; k++)    // EnvSphere::Load S 006ae290: values, centre, radii
        {
            int o = 0x40 + 64 * k;
            env.Spheres.Add((F(o + 0x30), F(o + 0x34), F(o + 0x38), F(o + 0x3c), Values(o, new EnvData())));
        }
        return env;
    }

    /// <summary>
    /// The map package's <c>world/environment.xml</c> (docs/remake/assets.md §7): the <c>.bin</c> fields under the names
    /// <c>local_enviroment.xml</c> gives them, floats in their shortest round-trip form, so nothing is lost.
    /// </summary>
    public System.Xml.Linq.XElement ToXml()
    {
        var root = new System.Xml.Linq.XElement("Environment",
            new System.Xml.Linq.XAttribute("skydomeindex", Skydome),
            new System.Xml.Linq.XAttribute("lightheading", Heading),
            new System.Xml.Linq.XAttribute("lightelevation", Elevation));
        root.Add(ValuesXml(this));
        foreach (var (cx, cz, inner, outer, env) in Spheres)
            root.Add(new System.Xml.Linq.XElement("Sphere",
                new System.Xml.Linq.XAttribute("center", Floats(cx, cz)),
                new System.Xml.Linq.XAttribute("innerRadius", Float(inner)),
                new System.Xml.Linq.XAttribute("outerRadius", Float(outer)),
                ValuesXml(env)));
        return root;
    }

    public static EnvData FromXml(System.Xml.Linq.XElement root)
    {
        int I(string n) => int.Parse((string?)root.Attribute(n) ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var env = ReadValues(root.Element("Values")!, new EnvData { Skydome = I("skydomeindex"), Heading = I("lightheading"), Elevation = I("lightelevation") });
        foreach (var s in root.Elements("Sphere"))
        {
            var c = ParseFloats((string)s.Attribute("center")!);
            env.Spheres.Add((c[0], c[1], ParseFloats((string)s.Attribute("innerRadius")!)[0],
                             ParseFloats((string)s.Attribute("outerRadius")!)[0], ReadValues(s.Element("Values")!, new EnvData())));
        }
        return env;
    }

    static System.Xml.Linq.XElement ValuesXml(EnvData e) => new("Values",
        new System.Xml.Linq.XAttribute("background", Floats(e.Background)),
        new System.Xml.Linq.XAttribute("lightambient", Floats(e.Ambient)),
        new System.Xml.Linq.XAttribute("lightcolor", Floats(e.LightColor)),
        new System.Xml.Linq.XAttribute("shadowIntensity", Float(e.ShadowIntensity)),
        new System.Xml.Linq.XAttribute("fog", Floats(e.Fog)));

    static EnvData ReadValues(System.Xml.Linq.XElement v, EnvData into)
    {
        into.Background = ParseFloats((string)v.Attribute("background")!);
        into.Ambient = ParseFloats((string)v.Attribute("lightambient")!);
        into.LightColor = ParseFloats((string)v.Attribute("lightcolor")!);
        into.ShadowIntensity = ParseFloats((string)v.Attribute("shadowIntensity")!)[0];
        into.Fog = ParseFloats((string)v.Attribute("fog")!);
        return into;
    }

    static string Float(float f) => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    static string Floats(params float[] f) => string.Join(' ', f.Select(Float));
    static float[] ParseFloats(string s) =>
        s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
}

/// <summary>
/// <c>graphics.xml &lt;Street&gt;</c>, the street renderer's configuration (<c>StreetRenderConfig</c> S 0088dca0, filled by
/// <c>StreetRenderer::LoadConfigXml</c> S 006c3f10; world-objects-rendering.md §2.2): slices per spline segment, half width,
/// texture stretch along the street, the crossing's radius, the buoys' distance, the textures (<c>[data]</c> references) of
/// the two street kinds and their crossings, the sea routes' values, the effect file and the two preview colours. An absent
/// attribute stays 0 or null and is reported.
/// </summary>
public sealed class StreetGfx
{
    public int NumSegments;
    public float Width, TexStretch, CrossingRadius, BuoyDistance;
    public string? Texture0, Normal0, Texture1, Normal1, CrossingTexture0, CrossingNormal0, CrossingTexture1, CrossingNormal1;
    public string? BuoyTexture, RouteTexture, Shader;
    public int RouteNumSegments, RouteTexCount;
    public float RouteWidth, RouteTexStretch, RouteTexSpeed;

    /// <summary>
    /// <c>redStreetColor</c> / <c>alphaStreetColor</c> (S 00881fc8 / S 00881fd8): rgba, null when absent.
    /// </summary>
    public float[]? RedStreetColor, AlphaStreetColor;

    internal static StreetGfx Read(XElement e, List<string> problems)
    {
        var g = new StreetGfx();
        float F(string a)
        {
            if (float.TryParse(e.Attribute(a)?.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
            problems.Add($"graphics.xml: <Street {a}>");
            return 0;
        }
        int I(string a)
        {
            if (int.TryParse(e.Attribute(a)?.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return v;
            problems.Add($"graphics.xml: <Street {a}>");
            return 0;
        }
        string? S(string a)
        {
            var v = e.Attribute(a)?.Value.Trim();
            if (string.IsNullOrEmpty(v)) problems.Add($"graphics.xml: <Street {a}>");
            return string.IsNullOrEmpty(v) ? null : v;
        }
        float[]? C(string a)
        {
            var parts = e.Attribute(a)?.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var v = parts?.Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN).ToArray();
            if (v is not { Length: 4 } || v.Any(float.IsNaN)) { problems.Add($"graphics.xml: <Street {a}>"); return null; }
            return v;
        }
        g.NumSegments = I("numSegments");
        g.Width = F("width");
        g.TexStretch = F("texStretch");
        g.CrossingRadius = F("crossingRadius");
        g.BuoyDistance = F("buoyDistance");
        g.Texture0 = S("texture0");
        g.Normal0 = S("normal0");
        g.Texture1 = S("texture1");
        g.Normal1 = S("normal1");
        g.CrossingTexture0 = S("crossingTexture0");
        g.CrossingNormal0 = S("crossingNormal0");
        g.CrossingTexture1 = S("crossingTexture1");
        g.CrossingNormal1 = S("crossingNormal1");
        g.BuoyTexture = S("buoyTexture");
        g.RouteTexture = S("routeTexture");
        g.RouteNumSegments = I("routeNumSegments");
        g.RouteWidth = F("routeWidth");
        g.RouteTexStretch = F("routeTexStretch");
        g.RouteTexSpeed = F("routeTexSpeed");
        g.RouteTexCount = I("routeTexCount");
        g.Shader = S("shader");
        g.RedStreetColor = C("redStreetColor");
        g.AlphaStreetColor = C("alphaStreetColor");
        return g;
    }
}
