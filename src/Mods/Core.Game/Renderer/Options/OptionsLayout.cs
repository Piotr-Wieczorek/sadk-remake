using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine.Settings;

namespace Core.Game.Rendering.Options;

/// <summary>
/// The options panel's groups and the elements the remake adds to <c>menuoptions.xml</c>, made from the layout's own templates
/// (<c>t_headlinebar</c>, <c>t_combo</c>, <c>t_comboOffOn</c>, <c>t_combodesc</c>, <c>t_sliderVolume</c>, <c>t_slidersubline</c>,
/// <c>t_sliderVolumeHeadline</c>) and placed on the original's grid. Pure XML, so the layout can be checked without Godot.
/// <para>
/// The original's grid [known: data, <c>menuoptions.xml</c>]: a group is a headline bar 980 × 45 at x 17 (<c>t_headlinebar</c>)
/// with its controls in a base 20 / 70 below the bar's corner, in columns 160 apart (x 0, 160, ... 800) and rows 50 apart; the
/// bars stand at y 34 (two rows), 190, 300, 410, 520 and 630 (one row each), so a group of one row is 110 high and the second
/// row of <c>!VIDEO</c> adds 46. A group the remake adds, or one it gives more rows, follows the same rule: 110 for the first
/// row and 46 for each further one [inferred: the original has no group of three or more rows].
/// </para>
/// </summary>
public static class OptionsLayout
{
    /// <summary>
    /// The y of the first bar (<c>barVideo</c>).
    /// </summary>
    public const float FirstBarY = 34;

    /// <summary>
    /// The x of every bar.
    /// </summary>
    public const float BarX = 17;

    /// <summary>
    /// The height of a group of one row (the step between the one-row bars 190, 300, 410, 520, 630).
    /// </summary>
    public const float GroupHeight = 110;

    /// <summary>
    /// What each further row adds (<c>barVideo</c> at 34 with two rows, the next bar at 190).
    /// </summary>
    public const float FurtherRow = 46;

    /// <summary>
    /// The columns' distance (x 0, 160, ... 800 in the bases) and the rows' (y 0 and 50 in <c>videoBase</c>).
    /// </summary>
    public const float ColumnStep = 160, RowStep = 50;

    /// <summary>
    /// The number of columns of a row (x 0 to 800; the base's 980 − 20 holds six of 160).
    /// </summary>
    public const int Columns = 6;

    /// <summary>
    /// The bars in their order, the original's six (<c>barVideo</c>, <c>barVideoLobby</c>, <c>barAudio</c>, <c>barInput</c>,
    /// <c>barGame</c>, <c>barNetwork</c>, top to bottom as the layout places them) with the remake's groups after the original
    /// group they belong to: the window, the renderer's graphics, its shadows and its quality settings after <c>!VIDEO</c>, the
    /// key bindings after <c>!INPUT</c>, the interface (language, fonts) after <c>!GAME</c>, the mods' settings last.
    /// </summary>
    public static IReadOnlyList<string> BarOrder { get; } = new[]
    {
        "barVideo", "barWindow", "barGraphics", "barShadows", "barQuality", "barVideoLobby", "barAudio", "barInput", "barKeys",
        "barGame", "barInterface", "barNetwork", "barMods",
    };

    /// <summary>
    /// The bars of the original's layout.
    /// </summary>
    public static IReadOnlyList<string> OriginalBars { get; } = new[] { "barVideo", "barVideoLobby", "barAudio", "barInput", "barGame", "barNetwork" };

    /// <summary>
    /// The <c>tab</c> names of <c>engine.options</c> and the group each shows (the old options screen's tabs among them).
    /// </summary>
    public static IReadOnlyDictionary<string, string> Tabs { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["video"] = "barVideo", ["window"] = "barWindow", ["graphics"] = "barGraphics", ["shadows"] = "barShadows",
        ["quality"] = "barQuality", ["lobby"] = "barVideoLobby", ["audio"] = "barAudio", ["input"] = "barInput",
        ["keys"] = "barKeys", ["game"] = "barGame", ["language"] = "barInterface", ["interface"] = "barInterface",
        ["network"] = "barNetwork", ["mods"] = "barMods",
    };

    /// <summary>
    /// The y of each bar for groups of <paramref name="rows"/> rows, top to bottom.
    /// </summary>
    public static IReadOnlyList<float> BarPositions(IReadOnlyList<int> rows)
    {
        var y = new float[rows.Count];
        float at = FirstBarY;
        for (int i = 0; i < rows.Count; i++)
        {
            y[i] = at;
            at += GroupHeight + FurtherRow * (Math.Max(1, rows[i]) - 1);
        }
        return y;
    }

    /// <summary>
    /// The height of all groups from the first bar's top to the end of the last group.
    /// </summary>
    public static float ContentHeight(IReadOnlyList<int> rows) =>
        rows.Count == 0 ? 0 : BarPositions(rows)[^1] + GroupHeight + FurtherRow * (Math.Max(1, rows[^1]) - 1);

    /// <summary>
    /// The place of the <paramref name="index"/>-th control of a group: six to a row.
    /// </summary>
    public static (float X, float Y) Cell(int index) => (index % Columns * ColumnStep, index / Columns * RowStep);

    /// <summary>
    /// The number of rows a group's base holds: its controls' greatest y over the row step, plus one.
    /// </summary>
    public static int Rows(XElement bar)
    {
        float max = 0;
        var baseElement = bar.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith("Base", StringComparison.Ordinal));
        if (baseElement is null) return 1;
        foreach (var c in baseElement.Elements().Where(e => e.Attribute("controltype") is not null))
            if (c.Element("deployment")?.Attribute("pos")?.Value is { } pos && pos.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 2 } p
                && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                max = Math.Max(max, y);
        return (int)(max / RowStep) + 1;
    }

    /// <summary>
    /// A group of the remake's: a headline bar (<c>t_headlinebar</c>) with the title in <c>Head_Garamond</c> at 10 23, upper case
    /// (as <c>barVideo</c>'s <c>desc</c>), and a base 20 / 70 below with the controls.
    /// </summary>
    public static XElement Bar(string name, string titleKey, IEnumerable<XElement> controls) =>
        new(name, new XAttribute("controltype", "picture"), new XAttribute("template", "t_headlinebar"),
            new XElement("deployment", new XAttribute("pos", Pair(BarX, 0))),
            new XElement("desc", new XAttribute("controltype", "Label"),
                new XElement("text", new XAttribute("content", titleKey), new XAttribute("font", "Head_Garamond"), new XAttribute("pos", "10 23"),
                    new XAttribute("uppercase", "true"))),
            new XElement(BaseName(name), new XAttribute("controltype", "picture"), new XElement("deployment", new XAttribute("pos", "20 70")),
                controls));

    /// <summary>
    /// The base element's name of a bar (<c>barAudio</c> → <c>audioBase</c>, as the layout names them).
    /// </summary>
    public static string BaseName(string bar) =>
        bar.StartsWith("bar", StringComparison.Ordinal) && bar.Length > 3 ? char.ToLowerInvariant(bar[3]) + bar[4..] + "Base" : bar + "Base";

    /// <summary>
    /// A combo box of the original's kind (<c>comboboxnew</c>, template <c>t_combo</c>: <c>comboboxSettings</c>, 109 × 18) with its
    /// label above (<c>desc</c>, <c>t_combodesc</c>: <c>Subline_Garamond</c> at 5 −10, upper case).
    /// </summary>
    public static XElement Combo(string name, (float X, float Y) at, IReadOnlyList<string> entries, string labelKey, string template = "t_combo")
    {
        var e = new XElement(name, new XAttribute("controltype", "comboboxnew"), new XAttribute("template", template),
            new XAttribute("size", entries.Count.ToString(CultureInfo.InvariantCulture)));
        for (int i = 0; i < entries.Count; i++) e.Add(new XAttribute($"string{i}", entries[i]));
        e.Add(new XElement("deployment", new XAttribute("pos", Pair(at.X, at.Y))),
            new XElement("desc", new XAttribute("controltype", "label"), new XAttribute("template", "t_combodesc"),
                new XElement("text", new XAttribute("content", labelKey))));
        return e;
    }

    /// <summary>
    /// A volume slider as the original's four (<c>slider2</c>, template <c>t_sliderVolume</c>: ten snap positions, 0% and 100%
    /// under its ends, the value in the middle) with its headline (<c>t_sliderVolumeHeadline</c>).
    /// </summary>
    public static XElement VolumeSlider(string name, (float X, float Y) at, string labelKey) =>
        new(name, new XAttribute("controltype", "slider2"), new XAttribute("template", "t_sliderVolume"),
            new XElement("deployment", new XAttribute("pos", Pair(at.X, at.Y))),
            new XElement("headline", new XAttribute("controltype", "label"), new XAttribute("template", "t_sliderVolumeHeadline"),
                new XElement("text", new XAttribute("content", labelKey), new XAttribute("uppercase", "true"))));

    /// <summary>
    /// A slider for a setting with a range, made as the original's sliders (<c>slider_snap</c>; the ends under it in
    /// <c>t_slidersubline</c> as <c>sScrollSpeed</c>'s <c>!LOW</c> and <c>!HIGH</c>, the value in its middle as <c>t_sliderVolume</c>'s,
    /// the headline above): <paramref name="snapCount"/> positions, the value text <paramref name="format"/> of
    /// <c>min + (max − min) · v</c>.
    /// </summary>
    public static XElement RangeSlider(string name, (float X, float Y) at, string labelKey, double min, double max, int snapCount, string format) =>
        new(name, new XAttribute("controltype", "slider2"), new XAttribute("template", "slider_snap"),
            new XAttribute("value", "0"), new XAttribute("snapCount", snapCount.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("useText", "true"), new XAttribute("textValMin", Number(min)), new XAttribute("textValMax", Number(max)),
            new XAttribute("textFormat", format),
            new XElement("deployment", new XAttribute("pos", Pair(at.X, at.Y))),
            new XElement("min", new XAttribute("controltype", "label"), new XAttribute("template", "t_slidersubline"),
                new XElement("text", new XAttribute("content", Printf(format, min)))),
            new XElement("max", new XAttribute("controltype", "label"), new XAttribute("template", "t_slidersubline"),
                new XElement("text", new XAttribute("align", "right"), new XAttribute("content", Printf(format, max))),
                new XElement("deployment", new XAttribute("alignx", "right"))),
            new XElement("text", new XElement("deployment", new XAttribute("pos", "65 25"), new XAttribute("size", "130 10")),
                new XElement("text", new XAttribute("align", "center"), new XAttribute("content", ""), new XAttribute("font", "Subline_Garamond"),
                    new XAttribute("uppercase", "true"))),
            new XElement("headline", new XAttribute("controltype", "label"), new XAttribute("template", "t_sliderVolumeHeadline"),
                new XElement("text", new XAttribute("content", labelKey), new XAttribute("uppercase", "true"))));

    /// <summary>
    /// A key binding of the remake's (no original element): a box in the combo boxes' frame (template <c>t_combo</c>'s shape)
    /// showing the action's first key, with the action's label above as a combo box's.
    /// </summary>
    public static XElement KeyBinding(string name, (float X, float Y) at, string labelKey) =>
        new(name, new XAttribute("controltype", "keybinding"), new XAttribute("template", "t_combo"),
            new XElement("deployment", new XAttribute("pos", Pair(at.X, at.Y))),
            new XElement("desc", new XAttribute("controltype", "label"), new XAttribute("template", "t_combodesc"),
                new XElement("text", new XAttribute("content", labelKey))));

    /// <summary>
    /// A note across a row (the remake's: the mods' startup settings' note), a label in <c>Body_Arial</c> wrapped at the row's
    /// width.
    /// </summary>
    public static XElement Note(string name, (float X, float Y) at, string textKey) =>
        new(name, new XAttribute("controltype", "label"),
            new XElement("deployment", new XAttribute("pos", Pair(at.X, at.Y))),
            new XElement("text", new XAttribute("content", textKey), new XAttribute("font", "Body_Arial"), new XAttribute("pos", "5 0"),
                new XAttribute("wrapSize", "930 40")));

    /// <summary>
    /// An edit field (<c>editex</c>) for a mod's number or text setting, 109 × 18 as a combo box, with the label above.
    /// </summary>
    public static XElement Edit(string name, (float X, float Y) at, string labelKey) =>
        new(name, new XAttribute("controltype", "editex"),
            new XElement("deployment", new XAttribute("pos", Pair(at.X, at.Y)), new XAttribute("size", "109 18")),
            new XElement("desc", new XAttribute("controltype", "label"), new XAttribute("template", "t_combodesc"),
                new XElement("text", new XAttribute("content", labelKey))));

    /// <summary>
    /// The slider's snap positions for a setting's range and step (one per step, at most 201; 0 for none beyond that), and
    /// the value text's format by the step's size.
    /// </summary>
    public static (int SnapCount, string Format) SliderOf(SettingInfo s)
    {
        double steps = (s.Max - s.Min) / s.Step;
        int snap = steps >= 1 && steps <= 200 ? (int)Math.Round(steps) + 1 : 0;
        string format = s.IsInteger || s.Step >= 1 ? "%.0f" : s.Step >= 0.1 ? "%.1f" : "%.2f";
        return (snap, format);
    }

    /// <summary>
    /// The slider position 0..1 of a setting's value.
    /// </summary>
    public static float SliderValue(SettingInfo s, double value) =>
        s.Max > s.Min ? (float)Math.Clamp((value - s.Min) / (s.Max - s.Min), 0, 1) : 0f;

    /// <summary>
    /// A setting's value at slider position <paramref name="v"/>: on its range, rounded to its step.
    /// </summary>
    public static object SettingValue(SettingInfo s, float v)
    {
        double x = s.Min + (s.Max - s.Min) * v;
        if (s.Step > 0) x = s.Min + Math.Round((x - s.Min) / s.Step) * s.Step;
        return s.FromNumber(Math.Clamp(x, s.Min, s.Max));
    }

    static string Pair(float x, float y) => $"{x.ToString(CultureInfo.InvariantCulture)} {y.ToString(CultureInfo.InvariantCulture)}";

    static string Number(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    static string Printf(string format, double v) => Panels.UiSlider.Printf(format, v);
}
