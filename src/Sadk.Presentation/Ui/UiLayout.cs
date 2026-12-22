using System.Globalization;
using System.Xml.Linq;
using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// A picture of the layout: a texture of <c>game/gfx/</c> and a region of it in pixels (ingame-ui.md §3.1.6), with the
/// nine-patch border a <c>&lt;shape border&gt;</c> gives.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record UiPicture(string Texture, Rect2 Region, int Border = 0);

/// <summary>
/// The primitives of the original's layout files (ingame-ui.md §3.1): the files every screen reads, a picture's texture path
/// and region, number pairs, fonts and colours as the attributes write them. <see cref="UiElement"/> reads an element with its
/// templates; this reads single attributes of plain <see cref="XElement"/>s.
/// </summary>
public static class UiLayout
{
    /// <summary>
    /// The in-match layout (<c>menuingame.xml</c>).
    /// </summary>
    public const string IngameFile = "game/ui/layout/menuingame.xml";

    /// <summary>
    /// The templates every layout's <c>template="X"</c> may name (<see cref="UiTemplates"/>).
    /// </summary>
    public const string TemplatesFile = "game/ui/layout/templates.xml";

    /// <summary>
    /// The icons of buildings and goods (<c>iconconfig.xml</c>, <c>nMenu::IconConfig::LoadFromXml</c> S 0061236d).
    /// </summary>
    public const string IconConfigFile = "game/ui/layout/iconconfig.xml";

    /// <summary>
    /// A shape's picture (<c>&lt;shape texture mapping border&gt;</c>), or null without a shape or an empty region.
    /// </summary>
    public static UiPicture? Picture(XElement? shape) =>
        shape is null ? null : Region((string?)shape.Attribute("texture"), (string?)shape.Attribute("mapping"),
                                      int.TryParse((string?)shape.Attribute("border"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : 0);

    /// <summary>
    /// A region of a layout texture (looked up in <c>[data]\gfx\</c>, ingame-ui.md §3.1.6) from its mapping
    /// <c>"x y w h"</c>; null without a texture or for a region with no extent, which draws nothing.
    /// </summary>
    public static UiPicture? Region(string? texture, string? mapping, int border = 0)
    {
        var m = Numbers(mapping);
        if (texture is null || m.Length != 4 || m[2] <= 0 || m[3] <= 0) return null;
        return new UiPicture(TexturePath(texture), new Rect2(m[0], m[1], m[2], m[3]), border);
    }

    /// <summary>
    /// A layout texture's logical path: <c>game/gfx/&lt;name&gt;.dds</c>. A name that already ends in <c>.dds</c> (only the
    /// statistics' tech tree pictures, <c>menuStatistics.xml</c> <c>techtree_bavaria.dds</c>) is taken as it is [inferred: the
    /// original's code also loads interface textures by names with the extension, <c>ui_ingame4.dds</c> S 007e5b20, so both
    /// forms resolve there].
    /// </summary>
    public static string TexturePath(string texture) =>
        texture.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? $"game/gfx/{texture}" : $"game/gfx/{texture}.dds";

    /// <summary>
    /// A pair of numbers (<c>"24 6"</c>) of an attribute, or null.
    /// </summary>
    public static Vector2? Pair(XElement? e, string attribute) => Pair((string?)e?.Attribute(attribute));

    /// <summary>
    /// A pair of numbers (<c>"24 6"</c>), or null.
    /// </summary>
    public static Vector2? Pair(string? text) => Numbers(text) is { Length: 2 } v ? new Vector2(v[0], v[1]) : null;

    /// <summary>
    /// A layout font's Garamond role (<c>Chapter_Garamond</c> → <see cref="GaramondRole.Chapter"/>), or null.
    /// </summary>
    public static GaramondRole? Font(string? font) =>
        font is not null && Enum.TryParse<GaramondRole>(font.Split('_')[0], ignoreCase: true, out var role) ? role : null;

    /// <summary>
    /// A colour of four numbers (<c>"r g b a"</c>, 0..1), or null.
    /// </summary>
    public static Color? Colour(string? text) => Numbers(text) is { Length: 4 } c ? new Color(c[0], c[1], c[2], c[3]) : null;

    /// <summary>
    /// A deployment token on a screen axis (ingame-ui.md §3.1.5): <c>N%</c> a fraction of the axis, <c>Npx</c> or a bare number
    /// pixels (the original's are real pixels: it has no virtual resolution); null when it is no number.
    /// </summary>
    public static float? Measure(string token, float axis) => Measure(token.AsSpan(), axis);

    /// <summary>
    /// <see cref="Measure(string, float)"/> of a token in a longer text: a widget is placed every frame, so its attributes are
    /// read without strings.
    /// </summary>
    public static float? Measure(ReadOnlySpan<char> token, float axis)
    {
        if (token.EndsWith('%') && float.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p / 100f * axis;
        if (token.EndsWith("px", StringComparison.Ordinal)) token = token[..^2];
        return float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>
    /// The next token of a text split at <see cref="Blanks"/> (empty tokens skipped) from <paramref name="at"/>, which moves past
    /// it; false when none is left. The tokens are those of <c>Split(Blanks, RemoveEmptyEntries)</c>, without strings.
    /// </summary>
    internal static bool NextToken(ReadOnlySpan<char> text, ref int at, out ReadOnlySpan<char> token)
    {
        while (at < text.Length && IsBlank(text[at])) at++;
        int start = at;
        while (at < text.Length && !IsBlank(text[at])) at++;
        token = text[start..at];
        return token.Length > 0;
    }

    static bool IsBlank(char c) => c is ' ' or '\t' or '\n' or '\r';

    /// <summary>
    /// The first two numbers of <see cref="Numbers"/> when it holds exactly two, without the array: the pair a widget's own
    /// <c>pos</c> attribute gives as its place is read every frame.
    /// </summary>
    internal static bool TryNumberPair(string? text, out Vector2 pair)
    {
        pair = default;
        if (text is null) return false;
        int at = 0, count = 0;
        float x = 0, y = 0;
        while (NextToken(text, ref at, out var token))
        {
            if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || float.IsNaN(v)) continue;
            if (count == 0) x = v;
            else if (count == 1) y = v;
            count++;
        }
        if (count != 2) return false;
        pair = new Vector2(x, y);
        return true;
    }

    /// <summary>
    /// The numbers of an attribute, split at blanks; a token that is no number is left out. Only the array returned is made:
    /// the tokens are read as spans (a box's build reads thousands of attributes).
    /// </summary>
    public static float[] Numbers(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        // a token and a blank at least per number
        int most = text.Length / 2 + 1;
        Span<float> found = most <= 64 ? stackalloc float[most] : new float[most];
        int at = 0, count = 0;
        while (NextToken(text, ref at, out var token))
            if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !float.IsNaN(v)) found[count++] = v;
        return found[..count].ToArray();
    }

    /// <summary>
    /// The blanks an attribute's numbers and words are split at.
    /// </summary>
    internal static readonly char[] Blanks = [' ', '\t', '\n', '\r'];
}
