using System.Xml.Linq;

namespace Sadk.Formats.Settings;

/// <summary>
/// One environment (<c>EnvData</c>): from a map's <c>.bin</c> sidecar (map-format.md §4.17), <c>local_enviroment.xml</c> or the
/// map package's <c>world/environment.xml</c> (docs/remake/assets.md §7). A zone's environment may name only some of its values
/// (<see cref="Sets"/>, the remake's partial zones: docs/remake/map-editor.md §3.3); the map's always names all.
/// </summary>
public sealed class EnvData
{
    // every reader sets every value (ParseBin, FromXml, local_enviroment.xml); these are only zeros of the right size

    /// <summary>
    /// The skydome index, the light's heading and its elevation.
    /// </summary>
    public int Skydome, Heading, Elevation;

    /// <summary>
    /// The background colour, the ambient and the light colour (three components each) and the fog's start and end.
    /// </summary>
    public float[] Background = new float[3], Ambient = new float[3], LightColor = new float[3], Fog = new float[2];

    /// <summary>
    /// The shadow intensity.
    /// </summary>
    public float ShadowIntensity;

    /// <summary>
    /// The values this environment names: all of them for the map's own and for every zone the original knows; a partial zone (the
    /// remake's) only some, and the others come from the map (<c>Core.Game.Rendering.MapEnvironment.Blend</c>).
    /// </summary>
    public EnvFields Sets = EnvFields.All;

    /// <summary>
    /// The remake's additions (water colour, weather, sky, the day, the weather's spells; docs/remake/map-editor.md §3.3), each
    /// named or not; the original's <c>.bin</c> holds none of them.
    /// </summary>
    public EnvExtras Extras = new();

    /// <summary>
    /// Local environments of the map (the original's <c>EnvSphere</c>; the editor's zones): the same values, weighted by the
    /// distance of the blend point to a centre.
    /// </summary>
    public List<EnvSphere> Spheres { get; } = new();

    /// <summary>
    /// Whether the environment holds anything only the remake knows: a partial zone, a zone with the smooth blend, or an addition
    /// (<see cref="Extras"/>) of the map's or a zone's. The original's <c>.bin</c> holds the rest (<see cref="AsOriginal"/>).
    /// </summary>
    public bool HasRemakeParts => !Extras.IsEmpty || Spheres.Any(s => s.Env.Sets != EnvFields.All || s.Blend != EnvBlend.Linear || !s.Env.Extras.IsEmpty);

    /// <summary>
    /// A copy of every value and zone, nothing shared.
    /// </summary>
    public EnvData Clone()
    {
        var e = CloneValues();
        e.Extras = Extras.Clone();
        foreach (var s in Spheres) e.Spheres.Add(s.Clone());
        return e;
    }

    EnvData CloneValues() => new()
    {
        Skydome = Skydome, Heading = Heading, Elevation = Elevation,
        Background = (float[])Background.Clone(), Ambient = (float[])Ambient.Clone(), LightColor = (float[])LightColor.Clone(),
        Fog = (float[])Fog.Clone(), ShadowIntensity = ShadowIntensity, Sets = Sets,
    };

    /// <summary>
    /// The environment as the original's <c>.bin</c> holds it (docs/remake/map-editor.md §6.4): every zone carries all its values,
    /// a value a partial zone does not name taken from the map's, and blends linearly; the remake's additions
    /// (<see cref="Extras"/>) are left out.
    /// </summary>
    public EnvData AsOriginal()
    {
        var e = CloneValues();
        e.Sets = EnvFields.All;
        foreach (var s in Spheres)
        {
            var z = s.Env.CloneValues();
            if ((z.Sets & EnvFields.Background) == 0) z.Background = (float[])Background.Clone();
            if ((z.Sets & EnvFields.Ambient) == 0) z.Ambient = (float[])Ambient.Clone();
            if ((z.Sets & EnvFields.LightColor) == 0) z.LightColor = (float[])LightColor.Clone();
            if ((z.Sets & EnvFields.Shadow) == 0) z.ShadowIntensity = ShadowIntensity;
            if ((z.Sets & EnvFields.Fog) == 0) z.Fog = (float[])Fog.Clone();
            z.Sets = EnvFields.All;
            e.Spheres.Add(new EnvSphere(s.CentreX, s.CentreZ, s.Inner, s.Outer, z));
        }
        return e;
    }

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
            env.Spheres.Add(new EnvSphere(F(o + 0x30), F(o + 0x34), F(o + 0x38), F(o + 0x3c), Values(o, new EnvData())));
        }
        return env;
    }

    /// <summary>
    /// The map package's <c>world/environment.xml</c> (docs/remake/assets.md §7): the <c>.bin</c> fields under the names
    /// <c>local_enviroment.xml</c> gives them, floats in their shortest round-trip form, so nothing is lost. The remake's own
    /// (docs/remake/map-editor.md §3.3): a partial zone's <c>&lt;Values&gt;</c> carries only the attributes it names, and a zone
    /// with the smooth blend says <c>blend="smooth"</c>, and the additions (<see cref="EnvExtras"/>) follow a <c>&lt;Values&gt;</c> as
    /// elements of their own; an environment without them is written as the converter has always written it.
    /// </summary>
    public XElement ToXml()
    {
        var root = new XElement("Environment",
            new XAttribute("skydomeindex", Skydome),
            new XAttribute("lightheading", Heading),
            new XAttribute("lightelevation", Elevation));
        root.Add(ValuesXml(this, EnvFields.All));
        Extras.Write(root);
        foreach (var s in Spheres)
        {
            var e = new XElement("Sphere",
                new XAttribute("center", Floats(s.CentreX, s.CentreZ)),
                new XAttribute("innerRadius", Float(s.Inner)),
                new XAttribute("outerRadius", Float(s.Outer)));
            if (s.Blend == EnvBlend.Smooth) e.Add(new XAttribute("blend", "smooth"));
            e.Add(ValuesXml(s.Env, s.Env.Sets));
            s.Env.Extras.Write(e);
            root.Add(e);
        }
        return root;
    }

    /// <summary>
    /// The environment of <see cref="ToXml"/>'s element. A zone's value whose attribute is absent is one it does not name
    /// (<see cref="Sets"/>); the map's must name all.
    /// </summary>
    public static EnvData FromXml(XElement root)
    {
        int I(string n) => int.Parse((string?)root.Attribute(n) ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var env = ReadValues(root.Element("Values")!, new EnvData { Skydome = I("skydomeindex"), Heading = I("lightheading"), Elevation = I("lightelevation") }, false);
        env.Extras = EnvExtras.Read(root);
        foreach (var s in root.Elements("Sphere"))
        {
            var c = GameSettings.Floats((string)s.Attribute("center")!);
            var blend = string.Equals((string?)s.Attribute("blend"), "smooth", StringComparison.OrdinalIgnoreCase) ? EnvBlend.Smooth : EnvBlend.Linear;
            var values = ReadValues(s.Element("Values") ?? new XElement("Values"), new EnvData(), true);
            values.Extras = EnvExtras.Read(s);
            env.Spheres.Add(new EnvSphere(c[0], c[1], GameSettings.Floats((string)s.Attribute("innerRadius")!)[0],
                GameSettings.Floats((string)s.Attribute("outerRadius")!)[0], values, blend));
        }
        return env;
    }

    static XElement ValuesXml(EnvData e, EnvFields sets)
    {
        var v = new XElement("Values");
        if ((sets & EnvFields.Background) != 0) v.Add(new XAttribute("background", Floats(e.Background)));
        if ((sets & EnvFields.Ambient) != 0) v.Add(new XAttribute("lightambient", Floats(e.Ambient)));
        if ((sets & EnvFields.LightColor) != 0) v.Add(new XAttribute("lightcolor", Floats(e.LightColor)));
        if ((sets & EnvFields.Shadow) != 0) v.Add(new XAttribute("shadowIntensity", Float(e.ShadowIntensity)));
        if ((sets & EnvFields.Fog) != 0) v.Add(new XAttribute("fog", Floats(e.Fog)));
        return v;
    }

    static EnvData ReadValues(XElement v, EnvData into, bool partial)
    {
        var sets = EnvFields.None;
        float[]? Read(string name, EnvFields field)
        {
            if ((string?)v.Attribute(name) is not { } text)
            {
                if (!partial) throw new FormatException($"environment: <Values> has no {name}");
                return null;
            }
            sets |= field;
            return GameSettings.Floats(text);
        }
        if (Read("background", EnvFields.Background) is { } bg) into.Background = bg;
        if (Read("lightambient", EnvFields.Ambient) is { } am) into.Ambient = am;
        if (Read("lightcolor", EnvFields.LightColor) is { } lc) into.LightColor = lc;
        if (Read("shadowIntensity", EnvFields.Shadow) is { } sh) into.ShadowIntensity = sh[0];
        if (Read("fog", EnvFields.Fog) is { } fog) into.Fog = fog;
        into.Sets = sets;
        return into;
    }

    static string Float(float f) => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    static string Floats(params float[] f) => string.Join(' ', f.Select(Float));
}

/// <summary>
/// The values of an environment, as a zone names them (<see cref="EnvData.Sets"/>): the groups the blend weighs together.
/// </summary>
[Flags]
public enum EnvFields
{
    None = 0,

    /// <summary>
    /// The background colour (also the fog's colour).
    /// </summary>
    Background = 1,

    /// <summary>
    /// The ambient light's colour.
    /// </summary>
    Ambient = 2,

    /// <summary>
    /// The sunlight's colour.
    /// </summary>
    LightColor = 4,

    /// <summary>
    /// The shadow intensity.
    /// </summary>
    Shadow = 8,

    /// <summary>
    /// The fog's start and end.
    /// </summary>
    Fog = 16,

    All = Background | Ambient | LightColor | Shadow | Fog,
}

/// <summary>
/// How a zone's weight falls from its inner radius to its outer one (docs/remake/map-editor.md §3.3).
/// </summary>
public enum EnvBlend
{
    /// <summary>
    /// The original's: linearly (<c>MapEnvData::Update</c> S 006ae700).
    /// </summary>
    Linear,

    /// <summary>
    /// The remake's: along a smooth curve (<c>3w² − 2w³</c> of the linear weight), without the kinks at both radii.
    /// </summary>
    Smooth,
}

/// <summary>
/// A local environment of a map (the original's <c>S2CG::EnvSphere</c>, 0x44 bytes: its <c>EnvData</c>, the centre's x and z in
/// the original's world axes, the inner and the outer radius; <c>EnvSphere::Load</c> S 006ae290), and the remake's blend curve.
/// Converts from and deconstructs into the tuple the readers used before it.
/// </summary>
public sealed class EnvSphere(float centreX, float centreZ, float inner, float outer, EnvData env, EnvBlend blend = EnvBlend.Linear)
{
    public float CentreX { get; set; } = centreX;
    public float CentreZ { get; set; } = centreZ;

    /// <summary>
    /// Inside this radius the zone's environment is whole.
    /// </summary>
    public float Inner { get; set; } = inner;

    /// <summary>
    /// Beyond this radius the zone does not count.
    /// </summary>
    public float Outer { get; set; } = outer;

    public EnvData Env { get; set; } = env;
    public EnvBlend Blend { get; set; } = blend;

    /// <summary>
    /// A copy, its environment copied too.
    /// </summary>
    public EnvSphere Clone() => new(CentreX, CentreZ, Inner, Outer, Env.Clone(), Blend);

    public void Deconstruct(out float centreX, out float centreZ, out float inner, out float outer, out EnvData env)
    {
        centreX = CentreX;
        centreZ = CentreZ;
        inner = Inner;
        outer = Outer;
        env = Env;
    }

    public static implicit operator EnvSphere((float CentreX, float CentreZ, float Inner, float Outer, EnvData Env) t) =>
        new(t.CentreX, t.CentreZ, t.Inner, t.Outer, t.Env);
}
