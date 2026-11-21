using System.Globalization;
using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// Attribute helpers of the lobby readers: attribute names and values as the XML parser gives them (the original's
/// parser compares attribute names exactly, so a lookup is by exact name), numbers in the invariant culture.
/// </summary>
static class LobbyXml
{
    public static string? Str(XElement e, string name) => (string?)e.Attribute(name);

    public static float Float(XElement e, string name, float fallback = 0f) =>
        Str(e, name) is { } s && TryFloat(s, out var v) ? v : fallback;

    public static int Int(XElement e, string name, int fallback = 0) =>
        Str(e, name) is { } s && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public static bool TryFloat(string s, out float v) =>
        float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    /// <summary>
    /// Reads up to <paramref name="count"/> whitespace separated floats; missing or malformed ones stay 0.
    /// </summary>
    public static float[] Floats(XElement e, string name, int count)
    {
        var result = new float[count];
        if (Str(e, name) is not { } s) return result;
        var parts = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < count && i < parts.Length; i++)
            if (TryFloat(parts[i], out var v)) result[i] = v;
        return result;
    }
}
