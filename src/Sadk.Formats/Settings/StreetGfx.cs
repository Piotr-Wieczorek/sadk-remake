using System.Globalization;
using System.Xml.Linq;

namespace Sadk.Formats.Settings;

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
            if (e.Attribute(a) is { } attr && GameSettings.TryFloats(attr.Value) is { Length: 1 } v) return v[0];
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
            if (e.Attribute(a) is { } attr && GameSettings.TryFloats(attr.Value) is { Length: 4 } v) return v;
            problems.Add($"graphics.xml: <Street {a}>");
            return null;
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
