using System.Xml.Linq;

namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// <c>&lt;Map scaling&gt;</c>: step x, height scale, step z (rendering.md §2.1); null when absent.
    /// </summary>
    public (float X, float Height, float Z)? MapScaling;

    /// <summary>
    /// The mask textures of <c>&lt;Transitions&gt;</c> by index.
    /// </summary>
    public List<string> Transitions { get; } = new();

    /// <summary>
    /// The <c>&lt;WaterProperty&gt;</c> presets in file order.
    /// </summary>
    public List<WaterPreset> WaterPresets { get; } = new();

    /// <summary>
    /// The <c>&lt;Water&gt;</c> element's own values.
    /// </summary>
    public WaterParams Water = new();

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
    /// <c>graphics.xml &lt;Animations globalSpeed&gt;</c> (<c>Scene::LoadSettingsFromXml</c> S 0067edd0): <c>g_AnimTimeScale</c>
    /// S 00884a6c, the speed of every clip and of its events' local time (<c>EventBase::Tick</c> S 006b00f0); 1.0, the program
    /// image's value, without the element (animation-models.md §6.5).
    /// </summary>
    public float AnimationSpeed = 1f;

    /// <summary>
    /// <c>&lt;Enviroment&gt;&lt;Skydome&gt;</c> (name, texture, rotation) by the .bin's skydome index.
    /// </summary>
    public List<(string Name, string Texture, float Rotation)> Skydomes { get; } = new();

    /// <summary>
    /// <c>&lt;Enviroment&gt;&lt;Cubemap texture&gt;</c>: the environment cube map the swamp patterns mirror (terrain_shader.fx type 2).
    /// </summary>
    public string? EnvironmentCube;

    /// <summary>
    /// <c>&lt;Enviroment&gt;&lt;Sun texture size&gt;</c> and <c>&lt;Moon texture size&gt;</c> (<c>Env_ParseEnvironmentXml</c> S 00684c38):
    /// the original loads both textures (<c>CEnviromentMgr::CreateCelestialTextures</c> S 00683c90) and hands the sizes to its sky
    /// renderer (the constructor S 00685169), but draws neither: <c>RenderSkydome</c> S 00683e50 draws the dome alone [inferred:
    /// no reader of the textures found]. The remake's sun disc shows the sun's picture, and the moon opposite the sun at night,
    /// its disc the sun's times the moon's size over the sun's (docs/remake/renderer.md §11.3). Null without the element.
    /// </summary>
    public (string Texture, float Size)? Sun, Moon;

    /// <summary>
    /// <c>graphics.xml</c>: the map scaling, the street, the landscape's values, the transitions, the environment's cube map and
    /// skydomes and the water.
    /// </summary>
    void ReadGraphics(XDocument g)
    {
        if (g.Descendants("Map").FirstOrDefault()?.Attribute("scaling") is { } sc && Floats(sc.Value) is { Length: >= 3 } v)
            MapScaling = (v[0], v[1], v[2]);
        else Problems.Add("graphics.xml: <Map scaling>");
        if (g.Descendants("Street").FirstOrDefault() is { } st)
        {
            StreetWidth = Opt(st, "width");
            Street = StreetGfx.Read(st, Problems);
        }
        if (g.Descendants("Animations").FirstOrDefault()?.Attribute("globalSpeed")?.Value is { } speed)
        {
            if (TryFloats(speed) is [var gs]) AnimationSpeed = gs;
            else Problems.Add($"graphics.xml: <Animations globalSpeed=\"{speed}\"> is no number: 1.0");
        }
        if (g.Descendants("Landscape").FirstOrDefault() is { } land && Opt(land, "lodDistance") is { } lod) LandscapeLodDistance = lod;
        else Problems.Add("graphics.xml: <Landscape lodDistance> (the terrain's levels of detail use the program's 0)");
        if (g.Descendants("Landscape").Elements("ResourceFX").FirstOrDefault() is { } fx)
        {
            if (int.TryParse(fx.Attribute("minTime")?.Value.Trim(), out var a)) ResourceFxMinTime = a;
            if (int.TryParse(fx.Attribute("maxTime")?.Value.Trim(), out var b)) ResourceFxMaxTime = b;
        }
        foreach (var t in g.Descendants("Transitions").Elements("Transition")) Transitions.Add(t.Attribute("texture")!.Value);
        if (g.Descendants("Enviroment").Elements("Cubemap").FirstOrDefault()?.Attribute("texture")?.Value is { } cube) EnvironmentCube = cube;
        if (g.Descendants("Enviroment").Elements("Sun").FirstOrDefault() is { } sun && sun.Attribute("texture")?.Value is { Length: > 0 } sunTex)
            Sun = (sunTex, Num(sun, "size", 0));
        if (g.Descendants("Enviroment").Elements("Moon").FirstOrDefault() is { } moon && moon.Attribute("texture")?.Value is { Length: > 0 } moonTex)
            Moon = (moonTex, Num(moon, "size", 0));
        foreach (var d in g.Descendants("Enviroment").Elements("Skydome"))
            Skydomes.Add((d.Attribute("name")?.Value ?? "", d.Attribute("texture")?.Value ?? "", Num(d, "rotation", 0)));
        // Gfx_Water_LoadFromXml S 006a93c0: the <Water> values go into globals that start at zero (S 0088d9b4..d9d8), so
        // an absent one is 0. A preset's fields stay as the empty slot left them (Gfx_WaterPreset_ctor S 006a8880 sets
        // only the strings), except shallowColor and deepColor, which default to the globals S 00881ae0 (0, 0.8, 0.3) and
        // S 00881af0 (0, 0, 0.05) as the executable initialises them.

        if (g.Descendants("Water").FirstOrDefault() is { } w)
            ReadWater(w);
    }

    /// <summary>
    /// <c>&lt;Water&gt;</c> and its presets.
    /// </summary>
    void ReadWater(XElement w)
    {
        // Gfx_Water_LoadFromXml S 006a93c0: the <Water> values go into globals that start at zero (S 0088d9b4..d9d8), so
        // an absent one is 0. A preset's fields stay as the empty slot left them (Gfx_WaterPreset_ctor S 006a8880 sets
        // only the strings), except shallowColor and deepColor, which default to the globals S 00881ae0 (0, 0.8, 0.3) and
        // S 00881af0 (0, 0, 0.05) as the executable initialises them.
        Water = new WaterParams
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
                if (v is null) Problems.Add($"graphics.xml: WaterProperty {name}: {a}");
                return v;
            }
            WaterPresets.Add(new WaterPreset
            {
                Name = name,
                WaterColor = Need("waterColor", 3), WaveColor = Need("waveColor", 3), Opacity = Need("opacity", 2),
                ReflectionFactor = Need("reflectionFactor", 1)?[0], ReflectionNoise = Need("reflectionNoise", 2),
                NormalMap0 = p.Attribute("normalMap0")?.Value, NormalMap1 = p.Attribute("normalMap1")?.Value,
#pragma warning disable CA1861 // each preset owns its colours (public arrays a reader may change): a fresh copy of the defaults per preset
                ShallowColor = Opt(p, "shallowColor", 3) ?? new[] { 0f, 0.8f, 0.3f },
                DeepColor = Opt(p, "deepColor", 3) ?? new[] { 0f, 0f, 0.05f },
#pragma warning restore CA1861
            });
        }
    }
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

/// <summary>
/// The <c>&lt;Water&gt;</c> element's own values (<c>Gfx_Water_LoadFromXml</c> S 006a93c0); an absent one is 0.
/// </summary>
public sealed class WaterParams
{
    /// <summary>
    /// The phase speeds of the two normal maps (<c>phaseSpeed0</c>, <c>phaseSpeed1</c>).
    /// </summary>
    public float[] PhaseSpeed0 = { 0, 0 }, PhaseSpeed1 = { 0, 0 };

    /// <summary>
    /// The rotations of the two normal maps in degrees (<c>tex0Rot</c>, <c>tex1Rot</c>).
    /// </summary>
    public float Tex0Rot, Tex1Rot;
}
