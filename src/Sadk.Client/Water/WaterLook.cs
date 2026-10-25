using System.Globalization;
using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// A look of the water other than the original's (<see cref="RenderSettings.WaterLook"/>; the remake's own): a
/// <c>&lt;Look&gt;</c> of <c>shaders/water/water.xml</c> with its own planar shader, its variants per reflection mode,
/// the shader values it sets, and the reach of the shore field it reads (<see cref="ShoreField"/>, in cell steps; 0 for
/// none). A mod patches the table to tune a look or add one.
/// <code><![CDATA[
/// <Look name="Refined" shader="shaders/water/refined.gdshader" shore="3">
///   <Reflection mode="Off" shader="shaders/water/refined_plain.gdshader"/>
///   <Value name="fresnel_f0" value="0.2"/>
/// </Look>
/// ]]></code>
/// </summary>
public sealed class WaterLook
{
    public required string Name { get; init; }
    public string? Shader { get; init; }
    public required ReflectionVariants Variants { get; init; }
    public required IReadOnlyList<(string Name, Variant Value)> Values { get; init; }
    public float ShoreCells { get; init; }

    /// <summary>
    /// A look from its element, or null (reported) without a name or shader; a value of one to four numbers is a float or
    /// a vector of that size.
    /// </summary>
    public static WaterLook? Read(XElement e, string where, List<string> problems)
    {
        var name = (string?)e.Attribute("name");
        var shader = (string?)e.Attribute("shader");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(shader))
        {
            problems.Add($"water: {where}: a <Look> without name or shader is left out");
            return null;
        }
        var values = new List<(string, Variant)>();
        foreach (var v in e.Elements("Value"))
        {
            var key = (string?)v.Attribute("name");
            var numbers = ((string?)v.Attribute("value") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN).ToArray();
            if (string.IsNullOrWhiteSpace(key) || numbers.Length is < 1 or > 4 || numbers.Any(float.IsNaN))
            {
                problems.Add($"water: {where}: look {name}: <Value name=\"{key}\"> needs one to four numbers; left out");
                continue;
            }
            values.Add((key, numbers.Length switch
            {
                1 => numbers[0],
                2 => new Vector2(numbers[0], numbers[1]),
                3 => new Vector3(numbers[0], numbers[1], numbers[2]),
                _ => new Vector4(numbers[0], numbers[1], numbers[2], numbers[3]),
            }));
        }
        return new WaterLook
        {
            Name = name,
            Shader = shader,
            Variants = ReflectionVariants.Read(e, where, problems),
            Values = values,
            ShoreCells = float.TryParse((string?)e.Attribute("shore"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? Math.Max(0, s) : 0,
        };
    }
}
