namespace Sadk.Formats.Settings;

/// <summary>
/// One environment (<c>EnvData</c>): from a map's <c>.bin</c> sidecar (map-format.md §4.17) or <c>local_enviroment.xml</c>.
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

    /// <summary>
    /// The environment of <see cref="ToXml"/>'s element.
    /// </summary>
    public static EnvData FromXml(System.Xml.Linq.XElement root)
    {
        int I(string n) => int.Parse((string?)root.Attribute(n) ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var env = ReadValues(root.Element("Values")!, new EnvData { Skydome = I("skydomeindex"), Heading = I("lightheading"), Elevation = I("lightelevation") });
        foreach (var s in root.Elements("Sphere"))
        {
            var c = GameSettings.Floats((string)s.Attribute("center")!);
            env.Spheres.Add((c[0], c[1], GameSettings.Floats((string)s.Attribute("innerRadius")!)[0],
                             GameSettings.Floats((string)s.Attribute("outerRadius")!)[0], ReadValues(s.Element("Values")!, new EnvData())));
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
        into.Background = GameSettings.Floats((string)v.Attribute("background")!);
        into.Ambient = GameSettings.Floats((string)v.Attribute("lightambient")!);
        into.LightColor = GameSettings.Floats((string)v.Attribute("lightcolor")!);
        into.ShadowIntensity = GameSettings.Floats((string)v.Attribute("shadowIntensity")!)[0];
        into.Fog = GameSettings.Floats((string)v.Attribute("fog")!);
        return into;
    }

    static string Float(float f) => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    static string Floats(params float[] f) => string.Join(' ', f.Select(Float));
}
