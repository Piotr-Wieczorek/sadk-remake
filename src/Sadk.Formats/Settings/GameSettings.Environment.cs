using System.Xml.Linq;

namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// <c>local_enviroment.xml &lt;Enviroment&gt;</c> (MapEnvData::LoadDefaultsXml S 006aec60, EnvData::LoadFromXml
    /// S 006ae0b0, which keep a field unchanged when its attribute is absent); null when the file, the element or one
    /// of its attributes is absent.
    /// </summary>
    public EnvData? DefaultEnvironment;

    // the attributes <Enviroment> must give
    static readonly string[] EnvironmentAttributes =
        ["skydomeindex", "lightheading", "lightelevation", "background", "lightambient", "lightcolor", "shadowIntensity", "fog"];

    /// <summary>
    /// <c>local_enviroment.xml</c>'s <c>&lt;Enviroment&gt;</c>.
    /// </summary>
    void ReadEnvironment(XDocument doc)
    {
        if (doc.Descendants("Enviroment").FirstOrDefault() is not { } env) return;
        var absent = EnvironmentAttributes.Where(a => env.Attribute(a) is null).ToList();
        if (absent.Count > 0) Problems.Add($"local_enviroment.xml: <Enviroment> {string.Join(", ", absent)}");
        else
            DefaultEnvironment = new EnvData
            {
                Skydome = (int)Num(env, "skydomeindex", 0), Heading = (int)Num(env, "lightheading", 0), Elevation = (int)Num(env, "lightelevation", 0),
                Background = Opt(env, "background", 3)!, Ambient = Opt(env, "lightambient", 3)!, LightColor = Opt(env, "lightcolor", 3)!,
                ShadowIntensity = Num(env, "shadowIntensity", 0), Fog = Opt(env, "fog", 2)!,
            };
    }
}
