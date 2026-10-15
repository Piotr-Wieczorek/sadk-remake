using System.Globalization;
using System.Xml.Linq;
using Sadk.Formats.Container;

namespace Sadk.Formats.Settings;

/// <summary>
/// The presentation settings a map view needs, read from the encrypted XML files of <c>data/game/settings</c>
/// (sadk-resurrected/docs/sim/rendering.md §6). <c>[data]</c> in a path is <c>data/game</c>.
/// </summary>
public sealed class GameSettings
{
    public string GameData { get; }                               // <install>/data/game
    public (float X, float Height, float Z) MapScaling = (1.5f, 0.001f, 1.2990375f);
    public List<TerrainPattern> Patterns { get; } = new();         // in file order = blend rank
    public List<string> Transitions { get; } = new();              // mask textures by index
    public List<WaterPreset> WaterPresets { get; } = new();
    public WaterParams Water = new();
    public Dictionary<string, LandscapeElement> Elements { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, AnimalGfx> Animals { get; } = new(StringComparer.Ordinal);
    public EnvData DefaultEnvironment = new();
    public float StreetWidth = 1;                                   // <Street width>
    /// <summary>
    /// &lt;Landscape&gt;&lt;ResourceFX minTime maxTime&gt;: the interval of the resource hints in whole seconds
    /// (Landscape_LoadSettingsXml S 00689bf0, GetAttrInt; code defaults 10 and 30, S 00881554).
    /// </summary>
    public int ResourceFxMinTime = 10, ResourceFxMaxTime = 30;
    /// <summary>
    /// <c>settings\buildings.xml</c> (BuildingDesc::LoadFromXml S 006d3880, rendering.md §3.9): the types by name and the root's
    /// colour map, variation count (1 without the attribute, S 008819d0) and LOD defaults.
    /// </summary>
    public Dictionary<string, BuildingGfx> Buildings { get; } = new(StringComparer.Ordinal);
    public string BuildingColorMap = "[data]\\buildings\\colors.tga";
    public int BuildingVariations = 1;
    public float BuildingLodBias, BuildingLodScale = 1;
    public List<(string Name, string Texture, float Rotation)> Skydomes { get; } = new();   // by the .bin's skydome index

    /// <summary>
    /// <c>&lt;Enviroment&gt;&lt;Cubemap texture&gt;</c>: the environment cube map the swamp patterns mirror (terrain_shader.fx type 2).
    /// </summary>
    public string EnvironmentCube = "[data]\\enviroment\\cube_0.dds";

    /// <summary>
    /// The settings files that were not there (their defaults apply).
    /// </summary>
    public List<string> Missing { get; } = new();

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
        if (g.Descendants("Map").FirstOrDefault()?.Attribute("scaling") is { } sc)
        {
            var v = Floats(sc.Value);
            s.MapScaling = (v[0], v[1], v[2]);
        }
        if (g.Descendants("Street").FirstOrDefault() is { } st) s.StreetWidth = Num(st, "width", 1);
        if (g.Descendants("Landscape").Elements("ResourceFX").FirstOrDefault() is { } fx)
        {
            if (int.TryParse(fx.Attribute("minTime")?.Value.Trim(), out var a)) s.ResourceFxMinTime = a;
            if (int.TryParse(fx.Attribute("maxTime")?.Value.Trim(), out var b)) s.ResourceFxMaxTime = b;
        }
        foreach (var t in g.Descendants("Transitions").Elements("Transition")) s.Transitions.Add(t.Attribute("texture")!.Value);
        if (g.Descendants("Enviroment").Elements("Cubemap").FirstOrDefault()?.Attribute("texture")?.Value is { } cube) s.EnvironmentCube = cube;
        foreach (var d in g.Descendants("Enviroment").Elements("Skydome"))
            s.Skydomes.Add((d.Attribute("name")?.Value ?? "", d.Attribute("texture")?.Value ?? "", Num(d, "rotation", 0)));
        if (g.Descendants("Water").FirstOrDefault() is { } w)
        {
            s.Water = new WaterParams
            {
                PhaseSpeed0 = Vec(w, "phaseSpeed0", 0, 0), PhaseSpeed1 = Vec(w, "phaseSpeed1", 0, 0),
                Tex0Rot = Num(w, "tex0Rot", 0), Tex1Rot = Num(w, "tex1Rot", 0),
            };
            foreach (var p in w.Elements("WaterProperty"))
                s.WaterPresets.Add(new WaterPreset
                {
                    Name = p.Attribute("name")?.Value ?? "",
                    WaterColor = Vec(p, "waterColor", .3f, .55f, .7f), WaveColor = Vec(p, "waveColor", .92f, .97f, 1f),
                    Opacity = Vec(p, "opacity", .75f, .94f), ReflectionFactor = Num(p, "reflectionFactor", .8f),
                    ReflectionNoise = Vec(p, "reflectionNoise", 1.2f, 1.2f),
                    NormalMap0 = p.Attribute("normalMap0")?.Value, NormalMap1 = p.Attribute("normalMap1")?.Value,
                    ShallowColor = Vec(p, "shallowColor", 0, .8f, .5f), DeepColor = Vec(p, "deepColor", 0, 0, .1f),
                });
        }

        // TerrainPatterns_RegisterFromXml S 006bade0: a second <Pattern> of a known name is ignored.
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
                SpecularIntensity = Num(p, "specularIntensity", 0), SpecularPower = Num(p, "specularPower", 0),
            });
        }

        // MapObjDefs_ParseLandscapeElement S 0068f200: an element without mesh or shader is not stored.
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
                MeshNone = e.Attribute("meshType")?.Value == "none",
            });
        }

        var an = Doc("animals.xml");
        foreach (var e in an.Root!.Elements())
            s.Animals[e.Name.LocalName] = new AnimalGfx
            {
                Name = e.Name.LocalName, Model = e.Attribute("model")?.Value, Mesh = e.Attribute("mesh")?.Value,
                Scale = Num(e, "scale", 1),
                Animations = e.Descendants("Animation").Select(a => (a.Attribute("name")?.Value ?? "", a.Attribute("filename")?.Value ?? "")).ToList(),
            };

        var bx = Doc("buildings.xml");
        if (bx.Descendants("Buildings").FirstOrDefault() is { } broot)
        {
            s.BuildingColorMap = broot.Attribute("colorMap")?.Value ?? s.BuildingColorMap;
            s.BuildingVariations = (int)Num(broot, "numVariations", 1);
            s.BuildingLodBias = Num(broot, "lodBias", 0); s.BuildingLodScale = Num(broot, "lodScale", 1);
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
            s.DefaultEnvironment = new EnvData
            {
                Skydome = (int)Num(env, "skydomeindex", 0), Heading = (int)Num(env, "lightheading", 55), Elevation = (int)Num(env, "lightelevation", 50),
                Background = Vec(env, "background", .8f, .9f, 1), Ambient = Vec(env, "lightambient", .6f, .5f, .6f),
                LightColor = Vec(env, "lightcolor", .94f, .9f, .78f), ShadowIntensity = Num(env, "shadowIntensity", .9f),
                Fog = Vec(env, "fog", 100, 200),
            };
        return s;
    }

    /// <summary>
    /// <c>[data]\map\textures\x.dds</c> → the file under data/game.
    /// </summary>
    public string Resolve(string path)
    {
        var p = path.Replace("[data]", "", StringComparison.OrdinalIgnoreCase).TrimStart('\\', '/');
        var full = Path.Combine(GameData, p.Replace('\\', Path.DirectorySeparatorChar));
        return File.Exists(full) ? full : FindIgnoringCase(GameData, p.Split('\\', '/')) ?? full;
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

    internal static XDocument Xml(string path)
    {
        var text = System.Text.Encoding.Latin1.GetString(SadkContainer.ReadFile(path));
        if (text.StartsWith("ï»¿")) text = text[3..];               // UTF-8 BOM read as Latin-1
        return XDocument.Parse(text);
    }

    internal static float[] Floats(string s) =>
        s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
    static float Num(XElement e, string a, float def) => e.Attribute(a) is { } v ? Floats(v.Value)[0] : def;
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
    public int Transition, Type;
    public float SpecularIntensity, SpecularPower;
}

public sealed class WaterPreset
{
    public string Name = "";
    public float[] WaterColor = null!, WaveColor = null!, Opacity = null!, ReflectionNoise = null!, ShallowColor = null!, DeepColor = null!;
    public float ReflectionFactor;
    public string? NormalMap0, NormalMap1;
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
    public int BlendMode;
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
    public float Scale = 1;
    public List<(string Name, string File)> Animations = new();
}

/// <summary>
/// One environment (<c>EnvData</c>): from a map's <c>.bin</c> sidecar (map-format.md §4.17) or <c>local_enviroment.xml</c>.
/// </summary>
public sealed class EnvData
{
    public int Skydome, Heading = 55, Elevation = 50;
    public float[] Background = { .8f, .9f, 1 }, Ambient = { .6f, .5f, .6f }, LightColor = { .94f, .9f, .78f }, Fog = { 100, 200 };
    public float ShadowIntensity = .9f;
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
