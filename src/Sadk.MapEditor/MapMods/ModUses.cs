using System.Xml.Linq;
using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// Finds the content of mods that a map uses (<see cref="MapContentRow"/>; docs/remake/map-editor.md §6.1): the types of its cells, objects and ambient sounds, the tribes, goods and sacrifices of its map
/// info, every registry key its sections name, and the sections a mod owns.
/// </summary>
[ModApi(Since = "0.3")]
public static class ModUses
{
    /// <summary>
    /// The uses by mod, kind and key.
    /// </summary>
    /// <param name="edit">the edited world, between two edits</param>
    /// <param name="catalog">tells the mods of the loaded set from the base game (<see cref="SimulationCatalog.ExtendedBy"/>)</param>
    /// <param name="map">the map as Save writes it</param>
    public static IReadOnlyList<MapContentRow> Of(MapEditing edit, SimulationCatalog? catalog, S2mMap map)
    {
        if (edit.World.Registry is not { } registry) return [];
        var mods = catalog?.ExtendedBy.ToHashSet(StringComparer.Ordinal) ?? [];
        var rows = new Dictionary<(string Kind, string Key), MapContentRow>();
        void Add(MapContentRow row) =>
            rows[(row.Kind, row.Key)] = rows.TryGetValue((row.Kind, row.Key), out var r) ? r with { Count = r.Count + row.Count } : row;
        void Use(RegistryEntry e, int n) => Add(new MapContentRow(e.Kind.Name, e.Id, e.Key, (e.Definition as TribeDef)?.Name is { Length: > 0 } tribe ? tribe : e.Key, e.Owner, n)
        {
            Lifetime = e.Definition is DoodadDef { LifeTime: >= 0 },
        });

        foreach (var u in RemakeOnly.Survey(edit, catalog, null, map).Uses)
            if (mods.Contains(u.Entry.Owner)) Use(u.Entry, u.Count);
        foreach (var kind in new[] { BaseKinds.Tribe, BaseKinds.Good, BaseKinds.Sacrifice })
            foreach (var id in RemakeOnly.MapInfoReferences(map, kind))
                if (registry.TryGetById(kind, id, out var e) && mods.Contains(e.Owner)) Use(e, 1);

        // a section names types by their registry key (assets.md §7.2); whatever its form, an attribute or a text that is the key of a
        // mod's entry is one
        var keys = new Dictionary<string, RegistryEntry>(StringComparer.Ordinal);
        foreach (var k in registry.Kinds)
            foreach (var e in registry.Entries(k.Name))
                if (mods.Contains(e.Owner)) keys.TryAdd(e.Key, e);
        var kept = edit.World.KeptSections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var s in map.Sections)
        {
            if (mods.Contains(s.Owner) || kept.Contains(s.Id) && s.Owner.Length > 0) Add(new MapContentRow(MapContent.SectionKind, 0, s.Id, s.Id, s.Owner, 1));
            foreach (var value in Values(s.Root))
                if (keys.TryGetValue(value, out var e)) Use(e, 1);
        }
        return Sorted(rows.Values);
    }

    /// <summary>
    /// What Save notes in the manifest: what the map uses of the loaded mods (<see cref="Of"/>), and of what it noted before and no loaded
    /// mod has (<paramref name="before"/>) the content that is still in it.
    /// </summary>
    public static MapContent ToNote(MapEditing edit, SimulationCatalog? catalog, S2mMap map, MapContent before)
    {
        var rows = Of(edit, catalog, map).ToList();
        var missing = before.Rows.Where(r => r.Kind != MapContent.SectionKind && edit.World.Registry?.TryGet(r.Kind, r.Key, out _) == false).ToList();
        if (missing.Count == 0) return new MapContent(rows);
        var ids = new Dictionary<(string, int), int>();
        void Count(string kind, int id) => ids[(kind, id)] = ids.GetValueOrDefault((kind, id)) + 1;
        foreach (int p in map.Patterns) Count(BaseKinds.Pattern, p);
        foreach (var r in map.GroundResources)
            if (r.Amount > 0) Count(BaseKinds.Good, r.Type);
        foreach (var d in map.Doodads.SelectMany(l => l)) Count(BaseKinds.Doodad, d.PropertyId);
        foreach (var a in map.Ambients) Count(BaseKinds.Sound, a.Type);
        // the entities of the kinds the format survey looks at (RemakeOnly.ObjectKinds: deposits, animals, spawn points, harbours, a
        // mod's own), so both count the same kinds; the doodads and ambients are counted from the map above
        foreach (var (kind, entities) in RemakeOnly.ObjectKinds)
            if (entities is { } ek && kind != BaseKinds.Doodad)
                foreach (var v in edit.ObjectsIn(ek, edit.Map.All))
                    if (v.Type is { } t) Count(t.Kind.Name, t.Id);
        foreach (var kind in new[] { BaseKinds.Tribe, BaseKinds.Good, BaseKinds.Sacrifice })
            foreach (int id in RemakeOnly.MapInfoReferences(map, kind)) Count(kind, id);
        var named = map.Sections.SelectMany(s => Values(s.Root)).GroupBy(v => v, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        foreach (var r in missing)
            if (ids.GetValueOrDefault((r.Kind, r.Id)) + named.GetValueOrDefault(r.Key) is > 0 and var n) rows.Add(r with { Count = n });
        return new MapContent(Sorted(rows));
    }

    static List<MapContentRow> Sorted(IEnumerable<MapContentRow> rows) =>
        rows.OrderBy(u => u.Mod, StringComparer.Ordinal).ThenBy(u => u.Kind, StringComparer.Ordinal).ThenBy(u => u.Key, StringComparer.Ordinal).ToList();

    // every attribute and text of a section
    static IEnumerable<string> Values(XElement root) =>
        root.DescendantsAndSelf().SelectMany(e => e.Attributes().Select(a => a.Value).Concat(e.HasElements ? [] : [e.Value.Trim()]));
}
