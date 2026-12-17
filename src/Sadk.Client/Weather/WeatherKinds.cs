using System.Globalization;
using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Weather;

/// <summary>
/// A kind of weather (docs/remake/renderer.md §11.3; the remake's own: the original has an environment particle layer and never
/// makes one, rendering.md §3.13): a <c>&lt;Kind&gt;</c> of the weather table <c>shaders/weather/weather.xml</c>, which mods patch
/// to tune a kind or add one (a mod's kind takes an id with its mod's prefix). Maps name kinds by <see cref="Id"/>
/// (<c>EnvWeather.Kind</c>).
/// <code><![CDATA[
/// <Kind id="rain" name="!core.game.weather.rain" count="6000" box="70 45" lift="0.35" sound="">
///   <Value name="color" value="0.7 0.7 1.0"/>
///   <Value name="size" value="0.035 1.1"/>
/// </Kind>
/// ]]></code>
/// </summary>
public sealed class WeatherKind
{
    /// <summary>
    /// The id maps name it by.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Its name (a text key or plain text).
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The particles' shader (the table's own unless the kind names one).
    /// </summary>
    public required string Shader { get; init; }

    /// <summary>
    /// How many particles at full strength, with the weather setting at <c>Full</c>.
    /// </summary>
    public int Count { get; init; }

    /// <summary>
    /// The box the particles fill around the camera at the original's zoom: across (x and z) and high, in world units; it grows
    /// with the zoom.
    /// </summary>
    public Vector2 Box { get; init; }

    /// <summary>
    /// Where the box's centre lies between the ground the camera looks at (0) and the camera (1).
    /// </summary>
    public float Lift { get; init; }

    /// <summary>
    /// The sound (a sound's registry key or its name) played as a loop at the weather's strength, or empty for none.
    /// </summary>
    public string Sound { get; init; } = "";

    /// <summary>
    /// The shader's values (a float or a vector of two to four).
    /// </summary>
    public required IReadOnlyList<(string Name, Variant Value)> Values { get; init; }

    /// <summary>
    /// A kind from its element, or null (reported) without an id.
    /// </summary>
    public static WeatherKind? Read(XElement e, string defaultShader, string where, List<string> problems)
    {
        var id = (string?)e.Attribute("id");
        if (string.IsNullOrWhiteSpace(id))
        {
            problems.Add($"weather: {where}: a <Kind> without an id is left out");
            return null;
        }
        var values = new List<(string, Variant)>();
        foreach (var v in e.Elements("Value"))
        {
            var key = (string?)v.Attribute("name");
            var numbers = Numbers((string?)v.Attribute("value"));
            if (string.IsNullOrWhiteSpace(key) || numbers.Length is < 1 or > 4 || numbers.Any(float.IsNaN))
            {
                problems.Add($"weather: {where}: kind {id}: <Value name=\"{key}\"> needs one to four numbers; left out");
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
        var box = Numbers((string?)e.Attribute("box"));
        return new WeatherKind
        {
            Id = id,
            Name = (string?)e.Attribute("name") ?? id,
            Shader = (string?)e.Attribute("shader") ?? defaultShader,
            Count = Math.Max(0, (int)Number(e, "count", 0)),
            Box = new Vector2(box.Length > 0 && !float.IsNaN(box[0]) ? box[0] : 60, box.Length > 1 && !float.IsNaN(box[1]) ? box[1] : 40),
            Lift = Math.Clamp(Number(e, "lift", 0), 0, 1),
            Sound = (string?)e.Attribute("sound") ?? "",
            Values = values,
        };
    }

    static float Number(XElement e, string name, float otherwise) =>
        Numbers((string?)e.Attribute(name)) is { Length: > 0 } n && !float.IsNaN(n[0]) ? n[0] : otherwise;

    static float[] Numbers(string? text) => (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN).ToArray();
}

/// <summary>
/// The weather table, <c>shaders/weather/weather.xml</c> (a presentation document mods patch): its kinds in order.
/// </summary>
public sealed class WeatherKinds
{
    /// <summary>
    /// The table's logical path.
    /// </summary>
    public const string TablePath = "shaders/weather/weather.xml";

    public IReadOnlyList<WeatherKind> All { get; init; } = Array.Empty<WeatherKind>();

    public WeatherKind? Get(string id)
    {
        for (int i = 0; i < All.Count; i++)                     // every frame: no closure, no enumerator
            if (All[i].Id == id) return All[i];
        return null;
    }

    /// <summary>
    /// The table from its document (null: none, reported).
    /// </summary>
    public static WeatherKinds Read(XDocument? doc, List<string> problems)
    {
        if (doc?.Root is not { } root)
        {
            problems.Add($"weather: {TablePath} not found: no weather drawn");
            return new WeatherKinds();
        }
        var shader = (string?)root.Attribute("shader") ?? "";
        var kinds = new List<WeatherKind>();
        foreach (var e in root.Elements("Kind"))
            if (WeatherKind.Read(e, shader, TablePath, problems) is { } k)
            {
                kinds.RemoveAll(x => x.Id == k.Id);
                kinds.Add(k);
            }
        return new WeatherKinds { All = kinds };
    }
}
