using System.Globalization;
using System.Text.RegularExpressions;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The C runtime's number conversions the original's XML readers use (<c>ai::xml::XmlDoc::GetAttrFloat</c> S 006e7bd0 calls
/// <c>_atof</c> S 006f5820, <c>GetAttrInt</c> S 006e7b20 calls <c>_atol</c> S 006f68fc; both store the result whenever the
/// attribute is present and leave the output alone only when it is absent). Pure text conversions, no locale: the game never
/// sets a C locale for them.
/// </summary>
public static partial class CrtNumbers
{
    [GeneratedRegex(@"^[ \t\n\v\f\r]*([+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eEdD][+-]?[0-9]+)?)")]
    private static partial Regex AtofPrefix();

    /// <summary>
    /// <c>atof</c>: leading white space skipped, an optional sign, digits with an optional point and fraction, an optional
    /// exponent (<c>e</c>, <c>E</c>, <c>d</c> or <c>D</c>, an optional sign, digits); the rest is ignored; 0 when nothing parses.
    /// </summary>
    public static double Atof(string text)
    {
        var m = AtofPrefix().Match(text);
        if (!m.Success) return 0.0;
        var s = m.Groups[1].Value.Replace('d', 'e').Replace('D', 'e');
        return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// <c>atol</c>, which is <c>strtol(text, NULL, 10)</c> in the game's runtime (S 006f68eb): leading white space skipped, an
    /// optional sign, decimal digits; the rest is ignored; 0 when nothing parses; a value beyond the 32-bit range gives
    /// <c>LONG_MAX</c> or <c>LONG_MIN</c>.
    /// </summary>
    public static int Atol(string text)
    {
        int i = 0;
        while (i < text.Length && text[i] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r') i++;
        bool negative = false;
        if (i < text.Length && text[i] is '+' or '-') negative = text[i++] == '-';
        long total = 0;
        while (i < text.Length && text[i] is >= '0' and <= '9')
        {
            total = 10 * total + (text[i++] - '0');
            if (total > 1L << 32) total = 1L << 32;   // past either bound; kept small so it cannot overflow
        }
        long v = negative ? -total : total;
        return v > int.MaxValue ? int.MaxValue : v < int.MinValue ? int.MinValue : (int)v;
    }
}
