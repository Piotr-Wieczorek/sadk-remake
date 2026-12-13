using System.Xml.Linq;

namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// <c>graphics.xml &lt;Enviroment localtime&gt;</c>: the hour the original's environment starts at and keeps
    /// (<c>Env_ParseEnvironmentXml</c> S 00684c38 reads it, 10 when absent; the constructor S 006850ca takes it as the hour, and
    /// <c>CEnviromentMgr::Update</c> S 00683d50 never advances it) [known]. The remake's map editor starts a map's new day at this
    /// hour (docs/remake/map-editor.md §3.3).
    /// </summary>
    public int LocalTime = OriginalLocalTime;

    /// <summary>
    /// The hour when <c>localtime</c> is absent (S 00684c38).
    /// </summary>
    public const int OriginalLocalTime = 10;

    void ReadDaytime(XDocument g)
    {
        if (g.Descendants("Enviroment").FirstOrDefault() is { } env && (string?)env.Attribute("localtime") is { } text
            && int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int hour))
            LocalTime = hour;
    }
}
