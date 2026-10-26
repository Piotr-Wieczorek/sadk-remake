using System.Globalization;

namespace Sadk.Engine.Settings;

/// <summary>
/// The one codec of setting values, as the settings file (<see cref="SettingInfo"/>) and the profile's mod settings
/// (<c>Sadk.Engine.Mods.ModSettings</c>) keep them: the types a setting can have, how a value is parsed from and written to
/// text, and whether a number is within its range.
/// <para>
/// The rules: the text is trimmed; <c>true</c>/<c>false</c> (any case); invariant numbers, a fraction only finite (no
/// <c>NaN</c>, no infinity); an enum by the name of a defined value only (any case; a number is none); any text for a text
/// setting.
/// </para>
/// </summary>
public static class SettingValue
{
    /// <summary>
    /// Whether a setting can have values of this type: <c>bool</c>, <c>int</c>, <c>float</c>, <c>double</c>, <c>string</c> or
    /// an enum.
    /// </summary>
    public static bool IsSettingType(Type type) =>
        type == typeof(bool) || type == typeof(int) || type == typeof(float) || type == typeof(double) || type == typeof(string)
        || type.IsEnum;

    /// <summary>
    /// Whether values of this type are numbers (with a range).
    /// </summary>
    public static bool IsNumber(Type type) => type == typeof(int) || type == typeof(float) || type == typeof(double);

    /// <summary>
    /// Parses a value of <paramref name="type"/> as the file or profile writes it; false when the text is none of the type's.
    /// </summary>
    public static bool TryParse(Type type, string text, out object? value)
    {
        value = null;
        text = text.Trim();
        if (type == typeof(bool))
        {
            if (!bool.TryParse(text, out var b)) return false;
            value = b;
        }
        else if (type == typeof(int))
        {
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return false;
            value = i;
        }
        else if (type == typeof(float))
        {
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) || !float.IsFinite(f)) return false;
            value = f;
        }
        else if (type == typeof(double))
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d)) return false;
            value = d;
        }
        else if (type.IsEnum)
        {
            // by name only: a number is no value of the file's
            if (text.Length == 0 || char.IsDigit(text[0]) || text[0] == '-' || !Enum.TryParse(type, text, ignoreCase: true, out var e)
                || !Enum.IsDefined(type, e!)) return false;
            value = e!;
        }
        else if (type == typeof(string)) value = text;
        else return false;
        return true;
    }

    /// <summary>
    /// A value as the file and the profile write it: invariant numbers (a fraction round-trips), <c>true</c>/<c>false</c>, an
    /// enum's name.
    /// </summary>
    public static string Format(object value) => value switch
    {
        bool b => b ? "true" : "false",
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IFormattable n => n.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>
    /// Why a number is not valid within <paramref name="min"/> .. <paramref name="max"/> (NaN: no limit at that end), or null;
    /// a value that is no number is valid here. The limits are compared in the value's own precision (0.1 as a float is a
    /// little more than 0.1 as a double); a fraction that is not finite is never valid.
    /// </summary>
    public static string? CheckRange(object value, double min, double max)
    {
        double v, lo = min, hi = max;
        switch (value)
        {
            case int i: v = i; break;
            case float f:
                v = f;
                lo = (float)min;
                hi = (float)max;
                break;
            case double d: v = d; break;
            default: return null;
        }
        if (!double.IsFinite(v)) return "not a finite number";
        if (!double.IsNaN(lo) && v < lo) return $"below {Format(min)}";
        if (!double.IsNaN(hi) && v > hi) return $"above {Format(max)}";
        return null;
    }

    /// <summary>
    /// A number as a value of a number type (an integer rounded).
    /// </summary>
    public static object FromNumber(Type type, double v) =>
        type == typeof(int) ? (int)Math.Round(v) : type == typeof(float) ? (float)v : (object)v;
}
