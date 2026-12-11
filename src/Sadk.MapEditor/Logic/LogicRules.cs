using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine;

namespace Core.MapEditor.Logic;

/// <summary>
/// The grid the logical editor's rules run on (docs/remake/map-editor.md §3.7, "The grid"): the logical grid (cells: textures,
/// objects, resources) or the detailed grid (vertices: heights, non-blocking doodads), as Tools, Mesh settings names them.
/// </summary>
[ModApi(Since = "0.3")]
public enum LogicGrid
{
    Cells,
    Vertices,
}

/// <summary>
/// One condition or operation of a rule, as data (map-editor.md §3.7: "A rule is data, not code"): the id of its type
/// (<see cref="LogicParts.Conditions"/>, <see cref="LogicParts.Operations"/>), whether it is negated (conditions only), its
/// parameters by name (each type says which, <see cref="LogicParam"/>) and, for a condition about other places (Neighbours), the
/// condition those places must meet. In XML a condition is <c>&lt;If type="…" not="true" name="value" …&gt;</c>, an operation
/// <c>&lt;Do type="…" …&gt;</c>; a list of values is written separated by spaces; the nested condition is an <c>&lt;If&gt;</c>
/// inside.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicStep
{
    public LogicStep(string type) => Type = type;

    /// <summary>
    /// The id of the condition's or operation's type.
    /// </summary>
    public string Type { get; set; }

    /// <summary>
    /// The condition is negated (holds where it would not).
    /// </summary>
    public bool Negate { get; set; }

    /// <summary>
    /// The parameters by name, as text (numbers in the invariant culture; a list separated by spaces).
    /// </summary>
    public Dictionary<string, string> Args { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The condition the other places must meet (Neighbours), or null.
    /// </summary>
    public LogicStep? Child { get; set; }

    /// <summary>
    /// A parameter's text, or <paramref name="fallback"/>.
    /// </summary>
    public string Get(string name, string fallback = "") => Args.TryGetValue(name, out var v) ? v : fallback;

    public int Int(string name, int fallback = 0) =>
        Args.TryGetValue(name, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (int)Math.Round(d) : fallback;

    public float Float(string name, float fallback = 0) =>
        Args.TryGetValue(name, out var v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : fallback;

    public bool Bool(string name, bool fallback = false) => Args.TryGetValue(name, out var v) ? v is "true" or "1" : fallback;

    /// <summary>
    /// A parameter that holds a list: its values, separated by spaces.
    /// </summary>
    public IReadOnlyList<string> List(string name) =>
        Args.TryGetValue(name, out var v) ? v.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];

    public LogicStep Set(string name, string value)
    {
        Args[name] = value;
        return this;
    }

    public LogicStep Set(string name, double value) => Set(name, value.ToString(CultureInfo.InvariantCulture));

    public LogicStep Set(string name, bool value) => Set(name, value ? "true" : "false");

    public LogicStep Set(string name, IEnumerable<string> values) => Set(name, string.Join(' ', values));

    public LogicStep Clone()
    {
        var s = new LogicStep(Type) { Negate = Negate, Child = Child?.Clone() };
        foreach (var (k, v) in Args) s.Args[k] = v;
        return s;
    }

    /// <summary>
    /// The step as an element named <paramref name="name"/> (<c>If</c> or <c>Do</c>).
    /// </summary>
    public XElement ToXml(string name)
    {
        var x = new XElement(name, new XAttribute("type", Type));
        if (Negate) x.SetAttributeValue("not", "true");
        foreach (var (k, v) in Args.OrderBy(a => a.Key, StringComparer.Ordinal))
            if (k is not ("type" or "not")) x.SetAttributeValue(k, v);
        if (Child is not null) x.Add(Child.ToXml("If"));
        return x;
    }

    public static LogicStep FromXml(XElement x)
    {
        var s = new LogicStep((string?)x.Attribute("type") ?? "") { Negate = (string?)x.Attribute("not") is "true" or "1" };
        foreach (var a in x.Attributes())
            if (a.Name.LocalName is not ("type" or "not")) s.Args[a.Name.LocalName] = a.Value;
        if (x.Element("If") is { } child) s.Child = FromXml(child);
        return s;
    }
}

/// <summary>
/// A rule of the logical editor (map-editor.md §3.7): its name, its colour (Collect shows its places in it), its conditions (all
/// must hold; "Flip conditions" negates them together), its operations (run in their order at every place where the conditions
/// hold) and End processing (after it ran, the place is done: the rules after it are not tried there).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicRule
{
    public string Name { get; set; } = "";

    /// <summary>
    /// The colour as <c>#rrggbb</c>.
    /// </summary>
    public string Colour { get; set; } = "#ff8000";

    /// <summary>
    /// After this rule ran at a place, the place is done.
    /// </summary>
    public bool EndProcessing { get; set; }

    /// <summary>
    /// The conditions negated together: the rule runs where not all of them hold.
    /// </summary>
    public bool Flip { get; set; }

    public List<LogicStep> Conditions { get; } = new();
    public List<LogicStep> Operations { get; } = new();

    public LogicRule Clone()
    {
        var r = new LogicRule { Name = Name, Colour = Colour, EndProcessing = EndProcessing, Flip = Flip };
        r.Conditions.AddRange(Conditions.Select(c => c.Clone()));
        r.Operations.AddRange(Operations.Select(o => o.Clone()));
        return r;
    }

    public XElement ToXml()
    {
        var x = new XElement("Rule", new XAttribute("name", Name), new XAttribute("colour", Colour));
        if (EndProcessing) x.SetAttributeValue("end", "true");
        if (Flip) x.SetAttributeValue("flip", "true");
        foreach (var c in Conditions) x.Add(c.ToXml("If"));
        foreach (var o in Operations) x.Add(o.ToXml("Do"));
        return x;
    }

    public static LogicRule FromXml(XElement x)
    {
        var r = new LogicRule
        {
            Name = (string?)x.Attribute("name") ?? "",
            Colour = (string?)x.Attribute("colour") ?? "#ff8000",
            EndProcessing = (string?)x.Attribute("end") is "true" or "1",
            Flip = (string?)x.Attribute("flip") is "true" or "1",
        };
        r.Conditions.AddRange(x.Elements("If").Select(LogicStep.FromXml));
        r.Operations.AddRange(x.Elements("Do").Select(LogicStep.FromXml));
        return r;
    }
}

/// <summary>
/// A list of rules (map-editor.md §3.7, "A list of rules"): the grid they run on, the seed Probability and Noise draw from, and the
/// rules in their order. At every place of Where the rules are gone through in order; each whose conditions hold runs its
/// operations, until one with End processing has run. A logic preset (kind <c>logic</c>, <see cref="Dialogs.EditorPresets"/>) holds
/// one as <c>&lt;Logic grid="cells" seed="…"&gt;&lt;Rule …&gt;…&lt;/Rule&gt;&lt;/Logic&gt;</c>.
/// <code><![CDATA[
/// <Logic grid="cells" seed="1">
///   <Rule name="Fish" colour="#4080ff">
///     <If type="core.mapeditor.logic.gridstate" flag="water"/>
///     <Do type="core.mapeditor.logic.setresource" good="fish" mode="set" min="1" max="7"/>
///   </Rule>
/// </Logic>
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicRuleList
{
    public LogicGrid Grid { get; set; } = LogicGrid.Cells;

    /// <summary>
    /// The seed Probability, Noise and the drawn operations draw from: the same seed changes the same places.
    /// </summary>
    public int Seed { get; set; } = 1;

    public List<LogicRule> Rules { get; } = new();

    public LogicRuleList Clone()
    {
        var l = new LogicRuleList { Grid = Grid, Seed = Seed };
        l.Rules.AddRange(Rules.Select(r => r.Clone()));
        return l;
    }

    public XElement ToXml()
    {
        var x = new XElement("Logic", new XAttribute("grid", Grid == LogicGrid.Vertices ? "vertices" : "cells"),
            new XAttribute("seed", Seed.ToString(CultureInfo.InvariantCulture)));
        foreach (var r in Rules) x.Add(r.ToXml());
        return x;
    }

    /// <summary>
    /// The list of a <c>&lt;Logic&gt;</c> element, or of the first one inside <paramref name="x"/> (a preset's body).
    /// </summary>
    public static LogicRuleList FromXml(XElement x)
    {
        if (x.Name != "Logic" && x.Element("Logic") is { } inner) x = inner;
        var l = new LogicRuleList
        {
            Grid = (string?)x.Attribute("grid") == "vertices" ? LogicGrid.Vertices : LogicGrid.Cells,
            Seed = int.TryParse((string?)x.Attribute("seed"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 1,
        };
        l.Rules.AddRange(x.Elements("Rule").Select(LogicRule.FromXml));
        return l;
    }
}
