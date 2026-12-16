using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// The brush list as the Brushes tab and the brush editor show it (docs/remake/map-editor.md §4.2): in groups, each group's
/// brushes by name, narrowed by the object list's biome (<see cref="ObjectChoice.Biome"/>) and a search.
/// <list type="bullet">
/// <item><description>A brush's <b>group</b> is its own (<see cref="Brush.Group"/>: core.mapeditor's brushes name theirs, a mod's and
/// the user's may), else its source's: the original's presets, the mods' brushes, the user's own. The named groups come first, in
/// the order of their shown names, then the sources' groups in that order, whatever the language.</description></item>
/// <item><description>Within a group the brushes are in the order of their names, the characters before the first letter or digit
/// left out (the original's landscape prefixes <c>!!!MED</c>, <c>__Highland</c>, <c>--Snow</c> sort as <c>MED</c>,
/// <c>Highland</c>, <c>Snow</c>), without case.</description></item>
/// <item><description>A brush's <b>biomes</b> are its own (<see cref="Brush.Biomes"/>), else those every entry of a section with
/// biomes belongs to (a meadow brush of the common set belongs to every landscape, one with highland ground to the highland),
/// else, when its entries share none, those any of them belongs to; a brush with no such entry (animals) belongs to every
/// biome. A biome shows the brushes that belong to it.</description></item>
/// <item><description>The search finds a brush by its name, its id or its group.</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.3")]
public static class BrushListing
{
    /// <summary>
    /// The group of a brush of the original's presets, of a mod's brush and of the user's own brush that names none.
    /// </summary>
    public const string OriginalGroup = "!core.mapeditor.brushes.group.original", ModGroup = "!core.mapeditor.brushes.group.mods",
        UserGroup = "!core.mapeditor.brushes.group.yours";

    /// <summary>
    /// The group a brush is listed in: its own, else its source's (the user's changed copy of the game's or a mod's brush stays in
    /// that brush's group).
    /// </summary>
    public static string GroupOf(BrushStore store, Brush b) => b.Group is { Length: > 0 } group ? group : SourceGroupOf(store, b);

    /// <summary>
    /// The group of a brush's source, which it is listed in when it names none (of the user's changed copy, the source of the brush
    /// it covers).
    /// </summary>
    public static string SourceGroupOf(BrushStore store, Brush b) => (store.Below(b.Id)?.Source ?? b.Source) switch
    {
        BrushSource.Original => OriginalGroup,
        BrushSource.Mod => ModGroup,
        _ => UserGroup,
    };

    /// <summary>
    /// The biomes a brush belongs to; empty for every biome (see the class remarks).
    /// </summary>
    public static IReadOnlySet<string> BiomesOf(EditorContext c, Brush b) => BiomesOf(b, e => EntryBiomes(c, e));

    /// <summary>
    /// The biomes a brush belongs to, from the biomes of its entries (<paramref name="entryBiomes"/>: null for an entry of a section
    /// without biomes or that no section lists); empty for every biome.
    /// </summary>
    public static IReadOnlySet<string> BiomesOf(Brush b, Func<BrushEntry, IReadOnlySet<string>?> entryBiomes)
    {
        if (b.Biomes.Count > 0) return b.Biomes.ToHashSet(StringComparer.Ordinal);
        HashSet<string>? all = null;
        var any = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in b.Entries)
        {
            if (entryBiomes(e) is not { Count: > 0 } biomes) continue;
            any.UnionWith(biomes);
            if (all is null) all = new HashSet<string>(biomes, StringComparer.Ordinal);
            else all.IntersectWith(biomes);
        }
        return all is { Count: > 0 } ? all : any;
    }

    // the biomes of a brush's entry in the object list (null: its section has none, or no section lists it)
    static IReadOnlySet<string>? EntryBiomes(EditorContext c, BrushEntry e) =>
        Brush.Resolve(c.Registry, e) is { } re && BrushGroups.SectionOf(c, re) is { } hit && hit.Section.HasBiomes ? hit.Entry.Biomes : null;

    /// <summary>
    /// The key a brush's name sorts by: the name without the characters before its first letter or digit.
    /// </summary>
    public static string SortKey(string name)
    {
        int i = 0;
        while (i < name.Length && !char.IsLetterOrDigit(name[i])) i++;
        return i < name.Length ? name[i..] : name;
    }

    /// <summary>
    /// The brushes a biome (null: all) and a search (empty: none) let through, by group (the group's text key or plain text, and
    /// its shown name), the groups and each group's brushes in their order.
    /// </summary>
    public static List<(string Group, string Text, List<Brush> Brushes)> Groups(EditorContext c, string? biome, string search)
    {
        var cache = new Dictionary<Brush, IReadOnlySet<string>>();
        return Groups(c.Brushes, b => cache.TryGetValue(b, out var s) ? s : cache[b] = BiomesOf(c, b), biome, search);
    }

    /// <summary>
    /// The brushes of a list a biome (null: all) and a search (empty: none) let through, by group, with each brush's biomes from
    /// <paramref name="biomesOf"/> (empty: every biome).
    /// </summary>
    public static List<(string Group, string Text, List<Brush> Brushes)> Groups(BrushStore store, Func<Brush, IReadOnlySet<string>> biomesOf,
        string? biome, string search)
    {
        string q = search.Trim();
        var groups = new Dictionary<string, List<Brush>>(StringComparer.Ordinal);
        foreach (var b in store.All)
        {
            string group = GroupOf(store, b);
            if (q.Length > 0 && !b.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !b.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !Locale.Localize(group).Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            if (biome is not null && biomesOf(b) is { Count: > 0 } biomes && !biomes.Contains(biome)) continue;
            if (!groups.TryGetValue(group, out var list)) groups[group] = list = new();
            list.Add(b);
        }
        return groups
            .Select(g => (Group: g.Key, Text: Locale.Localize(g.Key), Brushes: g.Value
                .OrderBy(b => SortKey(b.Name), StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Name, StringComparer.Ordinal)
                .ThenBy(b => b.Id, StringComparer.Ordinal).ToList()))
            .OrderBy(g => Rank(g.Group)).ThenBy(g => g.Text, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Group, StringComparer.Ordinal)
            .ToList();
    }

    // a named group before the sources' groups, which keep their own order
    static int Rank(string group) => group switch
    {
        OriginalGroup => 1,
        ModGroup => 2,
        UserGroup => 3,
        _ => 0,
    };

    /// <summary>
    /// The groups the brushes name, in the list's order (the brush editor's choice of a group).
    /// </summary>
    public static List<string> KnownGroups(BrushStore store) =>
        store.All.Select(b => GroupOf(store, b)).Distinct(StringComparer.Ordinal).OrderBy(Rank)
            .ThenBy(Locale.Localize, StringComparer.OrdinalIgnoreCase).ThenBy(g => g, StringComparer.Ordinal).ToList();
}
