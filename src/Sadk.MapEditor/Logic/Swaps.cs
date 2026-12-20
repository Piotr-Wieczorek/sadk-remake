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
        if (Kinds.Get(line.FromKind) is { } kind)
            return line.ToKind == kind.Id && kind.Rule(line, rule) ? list : null;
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
            result.ResourcesLost.Add(Kinds.Get(line.FromKind)?.Lost?.Invoke(run, edit, r.Changed[0]) ?? 0);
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
        var registry = catalog.Registry;
        foreach (var kind in Kinds.All())
            kind.Count(edit, registry, where, key => Add(kind.Id, key));
        var objects = new List<LogicObject>();
        foreach (var k in catalog.Kinds) k.Collect(edit, where.Bounds, objects);
        foreach (var o in objects)
            if (where.Contains(o.Cell)) Add(o.Kind.Id, o.Type.Key);
        return counts;
    }

    /// <summary>
    /// The kinds of the cells' content a swap goes over besides the logical editor's object kinds (<see cref="LogicParts.ObjectKinds"/>,
    /// which swap through the logic's object steps): core.mapeditor's textures and ground resources, a mod's. The dialog lists them
    /// first, in their order.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<SwapKind> Kinds = EditorEntries.Key<SwapKind>("core.mapeditor.swapKinds");

    /// <summary>
    /// core.mapeditor's swap kinds (<see cref="Kinds"/>): the textures (a cell's texture is only replaced, and a ground resource the
    /// new texture cannot hold is counted as lost) and the ground resources (retyped or cleared).
    /// </summary>
    public static IReadOnlyList<SwapKind> Own { get; } =
    [
        new(Textures, 100, "!core.mapeditor.swap.kind.textures", Objects.TextureSection.SectionId,
            c => c.Registry.Entries(BaseKinds.Pattern).Select(e => (e.Key, (e.Definition as PatternDef)?.Name is { Length: > 0 } n ? n : e.Key, e)),
            (line, rule) =>
            {
                rule.Conditions.Add(new LogicStep(LogicBase.Prefix + "texture").Set("textures", line.From));
                rule.Operations.Add(new LogicStep(LogicBase.Prefix + "settexture").Set("textures", line.To));
                return line.To.Length > 0;
            },
            (edit, registry, where, add) =>
            {
                foreach (var c in where.Cells())
                    if (registry.TryGetById(BaseKinds.Pattern, edit.Map.PatternAt(c), out var p)) add(p.Key);
            })
        {
            Removable = false,
            Lost = (run, edit, changed) => changed.Count(p => run.Before.ResourceAt(p.Cell).Type != -1 && edit.Map.ResourceAt(p.Cell).Type == -1),
        },
        new(Resources, 200, "!core.mapeditor.swap.kind.resources", Objects.ResourceSection.SectionId,
            c => c.ObjectData.Resources.Where(k => c.Registry.TryGet(BaseKinds.Good, k, out _))
                .Select(k => c.Registry.TryGet(BaseKinds.Good, k, out var e) ? (k, (e.Definition as GoodDef)?.Name is { Length: > 0 } n ? n : k, e) : default),
            (line, rule) =>
            {
                rule.Conditions.Add(new LogicStep(LogicBase.Prefix + "resource").Set("good", line.From).Set("min", 0).Set("max", 100000));
                rule.Operations.Add(line.To.Length == 0
                    ? new LogicStep(LogicBase.Prefix + "setresource").Set("good", line.From).Set("mode", "clear")
                    : new LogicStep(LogicBase.Prefix + "setresource").Set("good", line.To).Set("mode", "retype"));
                return true;
            },
            (edit, registry, where, add) =>
            {
                foreach (var c in where.Cells())
                    if (edit.Map.ResourceAt(c) is { Type: not -1 } r && registry.TryGetById(BaseKinds.Good, r.Type, out var g)) add(g.Key);
            }),
    ];

    public static XElement ToXml(IEnumerable<SwapLine> lines) => new("Swaps", lines.Select(l => l.ToXml()));

    /// <summary>
    /// The lines of the <c>&lt;Swap&gt;</c> elements in <paramref name="x"/> (a preset's body), in their order.
    /// </summary>
    public static List<SwapLine> FromXml(XElement x) => x.Descendants("Swap").Select(SwapLine.FromXml).ToList();
}

/// <summary>
/// A kind of the cells' content Edit, Swap goes over (<see cref="Swaps.Kinds"/>): its id (the swap line's kind), order and name (a
/// text key); the object list's section its pictures come from; its entries as the dialog lists them (key, name, entry); how a
/// line of it becomes a logical rule (its condition and operation added to the rule; false: the line does nothing); and how
/// often each entry lies where the swap applies. A swap stays within its kind.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record SwapKind(string Id, int Order, string Text, string? Section,
    Func<EditorContext, IEnumerable<(string Key, string Name, Sadk.Engine.Registry.RegistryEntry Entry)>> Entries,
    Func<SwapLine, LogicRule, bool> Rule,
    Action<MapEditing, Sadk.Engine.Registry.Registry, EditScope, Action<string>> Count) : IEditorEntry
{
    /// <summary>
    /// Whether an entry may be swapped for nothing (taken away); a texture may not: every cell has one.
    /// </summary>
    public bool Removable { get; init; } = true;

    /// <summary>
    /// How many ground resources a line's changes cost (<see cref="SwapResult.ResourcesLost"/>), from the run's copy of the map
    /// before and the places it changed; null: none.
    /// </summary>
    public Func<LogicRun, MapEditing, IReadOnlyList<LogicPlace>, int>? Lost { get; init; }
}
