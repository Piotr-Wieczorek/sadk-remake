using System.Xml.Linq;
using Core.Game.Editing;
using Core.MapEditor.Dialogs;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Logic;

/// <summary>
/// A line of Swap objects (docs/remake/map-editor.md §3.6): every <see cref="From"/> of <see cref="FromKind"/> becomes a
/// <see cref="To"/> of <see cref="ToKind"/>; <see cref="To"/> empty takes them away. A kind is <see cref="Swaps.Textures"/>,
/// <see cref="Swaps.Resources"/> or an object kind's id (<see cref="LogicParts.ObjectKinds"/>); an entry is a registry key. In a
/// preset (kind <c>swap</c>): <c>&lt;Swap kind="…" from="…" tokind="…" to="…"/&gt;</c>.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record SwapLine(string FromKind, string From, string ToKind, string To)
{
    public XElement ToXml()
    {
        var x = new XElement("Swap", new XAttribute("kind", FromKind), new XAttribute("from", From));
        if (ToKind != FromKind) x.SetAttributeValue("tokind", ToKind);
        x.SetAttributeValue("to", To);
        return x;
    }

    public static SwapLine FromXml(XElement x)
    {
        var kind = (string?)x.Attribute("kind") ?? "";
        return new SwapLine(kind, (string?)x.Attribute("from") ?? "", (string?)x.Attribute("tokind") ?? kind, (string?)x.Attribute("to") ?? "");
    }
}

/// <summary>
/// What a run of a swap list did: per line the places it changed, and how many cells a texture swap emptied of their ground
/// resource (§3.6: "the dialog says how many cells that are").
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SwapResult
{
    public List<List<LogicPlace>> Changed { get; } = new();
    public List<int> ResourcesLost { get; } = new();
    public List<string> Problems { get; } = new();
}

/// <summary>
/// Swap objects (docs/remake/map-editor.md §3.6, after DnG-AdK-Mapedit's swapping): a list of swaps run from top to bottom, each
/// over Where, so one swap builds on the one before. Each line runs as a rule of the logical editor on the grid of what it swaps:
/// a texture through <c>MapModifier::SetCellPattern</c> S 00674360 (the cell's flags derived anew from the new texture, and a
/// flag that changes empties the ground resource, as the original does and DnG-AdK-Mapedit's <c>S2mRules.RecomputePatternBits</c>
/// reproduces), a resource keeping its amount where the cell may hold the new one, an object taken away and the new one put in
/// its place by the game's rule (the old one back where the new one may not stand). A remake tool; the original's editor has none.
/// </summary>
[ModApi(Since = "0.3")]
public static class Swaps
{
    /// <summary>
    /// The kind of ground textures (patterns) in a swap line.
    /// </summary>
    public const string Textures = LogicBase.Prefix + "textures";

    /// <summary>
    /// The kind of ground resources (goods) in a swap line.
    /// </summary>
    public const string Resources = LogicBase.Prefix + "resources";

    /// <summary>
    /// The rule a line runs as, on its grid; null when a kind is unknown.
    /// </summary>
    public static LogicRuleList? RuleOf(SwapLine line, LogicCatalog catalog)
    {
        var rule = new LogicRule { Name = line.From + " → " + line.To };
        var list = new LogicRuleList { Grid = LogicGrid.Cells };
        list.Rules.Add(rule);
        if (line.FromKind == Textures)
        {
            if (line.ToKind != Textures) return null;
            rule.Conditions.Add(new LogicStep(LogicBase.Prefix + "texture").Set("textures", line.From));
            rule.Operations.Add(new LogicStep(LogicBase.Prefix + "settexture").Set("textures", line.To));
            return line.To.Length > 0 ? list : null;
        }
        if (line.FromKind == Resources)
        {
            if (line.ToKind != Resources) return null;
            rule.Conditions.Add(new LogicStep(LogicBase.Prefix + "resource").Set("good", line.From).Set("min", 0).Set("max", 100000));
            rule.Operations.Add(line.To.Length == 0
                ? new LogicStep(LogicBase.Prefix + "setresource").Set("good", line.From).Set("mode", "clear")
                : new LogicStep(LogicBase.Prefix + "setresource").Set("good", line.To).Set("mode", "retype"));
            return list;
        }
        if (catalog.Kind(line.FromKind) is not { } from) return null;
        list.Grid = from.Grid;
        var what = line.FromKind + ":" + line.From;
        rule.Conditions.Add(new LogicStep(LogicBase.Prefix + "object").Set("objects", what));
        if (line.To.Length == 0) rule.Operations.Add(new LogicStep(LogicBase.Prefix + "removeobject").Set("objects", what));
        else if (catalog.Kind(line.ToKind) is null) return null;
        else rule.Operations.Add(new LogicStep(LogicBase.Prefix + "replaceobject").Set("from", what).Set("to", line.ToKind + ":" + line.To));
        return list;
    }

    /// <summary>
    /// Runs the lines in their order inside the open edit of <paramref name="edit"/>, each over Where on the map as the lines before
    /// it left it.
    /// </summary>
    public static SwapResult Run(MapEditing edit, LogicCatalog catalog, IReadOnlyList<SwapLine> lines, EditScope where)
    {
        var result = new SwapResult();
        foreach (var line in lines)
        {
            if (RuleOf(line, catalog) is not { } list)
            {
                result.Changed.Add(new List<LogicPlace>());
                result.ResourcesLost.Add(0);
                result.Problems.Add($"the swap {line.FromKind}:{line.From} → {line.ToKind}:{line.To} names no known kind or entry");
                continue;
            }
            var run = new LogicRun(edit, catalog, list.Grid, where, 1);
            var r = LogicEngine.Run(run, list);
            result.Problems.AddRange(r.Problems);
            result.Changed.Add(r.Changed[0]);
            int lost = 0;
            if (line.FromKind == Textures)
                foreach (var p in r.Changed[0])
                    if (run.Before.ResourceAt(p.Cell).Type != -1 && edit.Map.ResourceAt(p.Cell).Type == -1) lost++;
            result.ResourcesLost.Add(lost);
        }
        return result;
    }

    /// <summary>
    /// How often the map (or Where) has each entry of a kind: the cells of a texture or a resource, the objects of a type. Key:
    /// <c>(kind, key)</c>.
    /// </summary>
    public static Dictionary<(string Kind, string Key), int> Counts(MapEditing edit, LogicCatalog catalog, EditScope where)
    {
        var counts = new Dictionary<(string, string), int>();
        void Add(string kind, string key) => counts[(kind, key)] = counts.GetValueOrDefault((kind, key)) + 1;
        var map = edit.Map;
        var registry = catalog.Registry;
        foreach (var c in where.Cells())
        {
            if (registry.TryGetById(BaseKinds.Pattern, map.PatternAt(c), out var p)) Add(Textures, p.Key);
            var r = map.ResourceAt(c);
            if (r.Type != -1 && registry.TryGetById(BaseKinds.Good, r.Type, out var g)) Add(Resources, g.Key);
        }
        var objects = new List<LogicObject>();
        foreach (var k in catalog.Kinds) k.Collect(edit, where.Bounds, objects);
        foreach (var o in objects)
            if (where.Contains(o.Cell)) Add(o.Kind.Id, o.Type.Key);
        return counts;
    }

    public static XElement ToXml(IEnumerable<SwapLine> lines) => new("Swaps", lines.Select(l => l.ToXml()));

    /// <summary>
    /// The lines of the <c>&lt;Swap&gt;</c> elements in <paramref name="x"/> (a preset's body), in their order.
    /// </summary>
    public static List<SwapLine> FromXml(XElement x) => x.Descendants("Swap").Select(SwapLine.FromXml).ToList();
}
