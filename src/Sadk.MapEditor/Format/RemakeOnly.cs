using System.IO.Compression;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// A registry entry a map uses that only the Remake format holds (a mod's texture or object, <see cref="MapFormats.InOriginal"/>):
/// its kind (<see cref="BaseKinds"/>), the entry, how often the map uses it, and whether setting the map to Original needs a base
/// replacement for it (a cell's texture cannot be removed) or may remove it.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record RemakeOnlyUse(string Kind, RegistryEntry Entry, int Count)
{
    /// <summary>
    /// Whether the use must be replaced (a texture: every cell has one) rather than removed.
    /// </summary>
    public bool NeedsReplacement => Kind == BaseKinds.Pattern;
}

/// <summary>
/// What a map has that only the Remake format holds (docs/remake/map-editor.md §6.4), as File, Set map format lists it before the
/// map is set to Original: the registry entries only a mod brings that its cells and objects use (each replaced by a base entry
/// or removed, <see cref="RemakeOnly.Replace"/>), and the package's parts the original files do not carry (<see cref="Notes"/>:
/// bundled mods, the map's own assets, required mods, the environment's additions, a script that is not the original's; what
/// becomes of each is said in the note). <see cref="Sections"/>: what the map's sections hold (<see cref="MapSectionParts"/>). The map
/// info's references to a mod's tribes, goods or sacrifices are listed here too
/// and are an error of Check map's original rules (map-format.md §7 X16); [TODO] their replacement in the dialog, with the map
/// info editor (version 3, the players' settings).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class RemakeOnly
{
    // core.mapeditor's own kinds, under every registered one
    static readonly (string Kind, EntityKind? Entities)[] ownKinds =
    [
        (BaseKinds.Pattern, null),
        (BaseKinds.Good, null),
        (BaseKinds.Deposit, EntityKind.Deposit),
        (BaseKinds.Doodad, EntityKind.Doodad),
        (BaseKinds.Animal, EntityKind.Animal),
        (BaseKinds.SpawnPointType, EntityKind.SpawnPoint),
        (BaseKinds.Sound, null),
        (BaseKinds.Harbour, EntityKind.Harbour),
    ];

    /// <summary>
    /// The registry kinds of a mod's map objects the survey looks at beside core.mapeditor's own (docs/remake/mods.md §14.5),
    /// by the registry kind's name: a mod whose objects lie in another registry kind registers it with the entity kind they
    /// are found under.
    /// <code><![CDATA[
    /// ctx.Register(RemakeOnly.Kinds, "mymod.beacon", new RemakeOnlyKind("mymod.beacon", new EntityKind("mymod.beacon")));
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<RemakeOnlyKind> Kinds = new("core.mapeditor.remakeOnlyKinds", Sadk.Engine.Mods.RegistryTie.Registration);

    /// <summary>
    /// The registry kinds of the map's objects the survey looks at, with the entity kind they are found under (null: on the
    /// cells, not an entity): core.mapeditor's own, then the registered ones (<see cref="Kinds"/>; one of a name of
    /// core.mapeditor's own takes its place).
    /// </summary>
    public static List<(string Kind, EntityKind? Entities)> ObjectKinds
    {
        get
        {
            var all = ownKinds.ToList();
            foreach (var e in Kinds.Current.Entries)
            {
                int at = all.FindIndex(k => k.Kind == e.Value.Kind);
                if (at >= 0) all[at] = (e.Value.Kind, e.Value.Entities);
                else all.Add((e.Value.Kind, e.Value.Entities));
            }
            return all;
        }
    }

    /// <summary>
    /// The entries only the Remake format holds, by kind and then by key.
    /// </summary>
    public List<RemakeOnlyUse> Uses { get; } = new();

    /// <summary>
    /// The other parts only the Remake format holds, each a text key with its argument, saying what becomes of it.
    /// </summary>
    public List<(string Key, string Argument)> Notes { get; } = new();

    /// <summary>
    /// What the map's sections hold (<see cref="MapSectionParts.Survey"/>), which the Original format has no place for.
    /// </summary>
    public List<SectionUse> Sections { get; } = new();

    public bool IsEmpty => Uses.Count == 0 && Notes.Count == 0 && Sections.Count == 0;

    /// <summary>
    /// Surveys a map: the world being edited, the catalog that tells the base game's entries from the mods'
    /// (<see cref="MapFormats.InOriginal"/>), the package the map was read from (null for a new map) and the map's export.
    /// </summary>
    /// <param name="edit">the world being edited</param>
    /// <param name="catalog">the loaded set's</param>
    /// <param name="package">the package the map was read from, or null</param>
    /// <param name="map">the map's export</param>
    /// <param name="mods">the map's mods as the editor holds them; null: the package's</param>
    public static RemakeOnly Survey(MapEditing edit, SimulationCatalog? catalog, byte[]? package, S2mMap map, MapMods? mods = null)
    {
        var registry = edit.World.Registry ?? throw new InvalidOperationException("the world has no registry");
        var result = new RemakeOnly();
        var counts = new Dictionary<RegistryEntry, int>();
        void Count(string kind, int id)
        {
            if (registry.TryGetById(kind, id, out var e) && !MapFormats.InOriginal(e, catalog))
                counts[e] = counts.GetValueOrDefault(e) + 1;
        }
        var grid = edit.Map;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
            {
                var c = new MapPos(x, y);
                Count(BaseKinds.Pattern, grid.PatternAt(c));
                if (grid.ResourceAt(c) is { Amount: > 0 } r) Count(BaseKinds.Good, r.Type);
            }
        foreach (var (kind, entities) in ObjectKinds)
        {
            if (entities is not { } ek) continue;
            foreach (var v in edit.ObjectsIn(ek, grid.All))
                if (v.Type is { } t && !MapFormats.InOriginal(t, catalog)) counts[t] = counts.GetValueOrDefault(t) + 1;
        }
        foreach (var a in edit.Ambients) Count(BaseKinds.Sound, a.Sound);
        var kindOrder = ObjectKinds;
        result.Uses.AddRange(counts.Select(kv => new RemakeOnlyUse(kv.Key.Kind.Name, kv.Key, kv.Value))
            .OrderBy(u => kindOrder.FindIndex(k => k.Kind == u.Kind)).ThenBy(u => u.Entry.Key, StringComparer.Ordinal));

        // the map info's references (map-format.md §7 X16)
        foreach (var id in MapInfoReferences(map, BaseKinds.Tribe))
            if (registry.TryGetById(BaseKinds.Tribe, id, out var e) && !MapFormats.InOriginal(e, catalog)) result.Notes.Add(("!core.mapeditor.format.note.tribe", e.Key));
        foreach (var id in MapInfoReferences(map, BaseKinds.Good))
            if (registry.TryGetById(BaseKinds.Good, id, out var e) && !MapFormats.InOriginal(e, catalog)) result.Notes.Add(("!core.mapeditor.format.note.good", e.Key));
        foreach (var id in MapInfoReferences(map, BaseKinds.Sacrifice))
            if (registry.TryGetById(BaseKinds.Sacrifice, id, out var e) && !MapFormats.InOriginal(e, catalog)) result.Notes.Add(("!core.mapeditor.format.note.sacrifice", e.Key));

        if (package is not null)
        {
            mods ??= MapMods.Read(package);
            SurveyPackage(package, result);
        }
        foreach (var mod in mods?.Brings.Mods ?? [])
            result.Notes.Add(Content.OwnContent.IsOwnId(mod.Source.Id) ? ("!core.mapeditor.format.note.owncontent", "") : ("!core.mapeditor.format.note.bundledmod", mod.Source.Id));
        foreach (var required in mods?.Brings.Required ?? []) result.Notes.Add(("!core.mapeditor.format.note.requiredmod", required.Id));
        return result;
    }

    /// <summary>
    /// The property ids of a kind the map info names: the players' tribes, the tribes and goods of the starting goods, the tribes
    /// and sacrifices of the sacrifice lists.
    /// </summary>
    public static IEnumerable<int> MapInfoReferences(S2mMap map, string kind)
    {
        var info = map.Info;
        var ids = new SortedSet<int>();
        if (kind == BaseKinds.Tribe)
        {
            for (int k = 0; k < info.Players.Length; k++)
                if (info.PlayerController[k] != 0 && info.Players[k].Tribe != -1) ids.Add(info.Players[k].Tribe);
            ids.UnionWith(info.InitialGoods.Keys);
            ids.UnionWith(info.Sacrifices.Keys);
        }
        else if (kind == BaseKinds.Good)
            foreach (var goods in info.InitialGoods.Values) ids.UnionWith(goods.Select(g => g.Good));
        else if (kind == BaseKinds.Sacrifice)
            foreach (var list in info.Sacrifices.Values) ids.UnionWith(list);
        return ids;
    }

    // the package's parts the original files do not carry
    static void SurveyPackage(byte[] package, RemakeOnly result)
    {
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        var paths = zip.Entries.Where(e => !e.FullName.EndsWith('/')).Select(e => e.FullName.Replace('\\', '/')).ToList();
        int assets = paths.Count(p => p.StartsWith("assets/", StringComparison.Ordinal));
        if (assets > 0) result.Notes.Add(("!core.mapeditor.format.note.assets", assets.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        XElement? manifest = null;
        if (zip.GetEntry("map.xml") is { } m)
            using (var s = m.Open()) manifest = XDocument.Load(s).Root;
        if (zip.GetEntry("world/environment.xml") is { } env)
        {
            byte[] bytes;
            using (var s = env.Open())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                bytes = ms.ToArray();
            }
            if (!XNode.DeepEquals(Load(bytes), Load(OriginalFiles.Environment(bytes))))
                result.Notes.Add(("!core.mapeditor.format.note.environment", ""));
        }
        if ((string?)manifest?.Attribute("scriptApi") is { } api && api is not ("original" or ScriptFiles.Api))
            result.Notes.Add(("!core.mapeditor.format.note.scriptapi", api));
        foreach (var script in paths.Where(p => p.StartsWith("script/", StringComparison.Ordinal) && p.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)))
            if (!paths.Contains(script + ".orig")) result.Notes.Add(("!core.mapeditor.format.note.script", script["script/".Length..]));
    }

    static XElement Load(byte[] xml)
    {
        using var s = new MemoryStream(xml);
        return XDocument.Load(s).Root!;
    }

    /// <summary>
    /// The base entries that may replace a use: the entries of its kind the Original format holds, in the registry's order.
    /// For a doodad, those of its class (blocking or not), so a replacement stands where the old one stood; for a sound, those of
    /// its type (an ambient sound by an ambient sound).
    /// </summary>
    public static IEnumerable<RegistryEntry> Replacements(Registry registry, RemakeOnlyUse use, SimulationCatalog? catalog) =>
        registry.Entries(use.Kind).Where(e => MapFormats.InOriginal(e, catalog)
            && (use.Entry.Definition is not DoodadDef d || e.Definition is DoodadDef od && od.Blocking == d.Blocking)
            && (use.Entry.Definition is not SoundDef sd || e.Definition is SoundDef os && os.Type == sd.Type));

    /// <summary>
    /// Replaces the uses inside the open edit: each entry of <paramref name="swaps"/> by its replacement, or removed where the
    /// replacement is null (a texture keeps its cell's pattern then; give one). An object is taken away and its replacement put
    /// on the same place through the game's placement rule; where the rule refuses it (the new one is bigger), the place stays
    /// empty. Returns how many places changed.
    /// </summary>
    public static int Replace(MapEditing edit, IReadOnlyDictionary<RegistryEntry, RegistryEntry?> swaps)
    {
        if (swaps.Count == 0) return 0;
        var byKindId = swaps.ToDictionary(kv => (kv.Key.Kind.Name, kv.Key.Id), kv => kv.Value);
        RegistryEntry? Swap(string kind, int id, out bool found) => (found = byKindId.TryGetValue((kind, id), out var r)) ? r : null;
        int changed = 0;
        var grid = edit.Map;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
            {
                var c = new MapPos(x, y);
                if (Swap(BaseKinds.Pattern, grid.PatternAt(c), out bool f) is { } p)
                {
                    edit.SetPattern(c, p.Id);
                    changed++;
                }
                if (grid.ResourceAt(c) is { Amount: > 0 } r && Swap(BaseKinds.Good, r.Type, out f) is var g && f)
                {
                    edit.SetResource(c, g is null ? CellResource.None : new CellResource(r.Amount, g.Id));
                    changed++;
                }
            }
        foreach (var (kind, entities) in ObjectKinds)
        {
            if (entities is not { } ek) continue;
            foreach (var v in edit.ObjectsIn(ek, grid.All))
            {
                if (v.Type is not { } t || !swaps.TryGetValue(t, out var to)) continue;
                var (cell, fine) = (v.Cell, v.FinePos);
                bool removed = kind == BaseKinds.Harbour ? edit.RemoveHarbour(v.Id) : edit.Remove(v.Id);
                if (!removed) continue;
                changed++;
                if (to is null) continue;
                if (kind == BaseKinds.Deposit) edit.AddDeposit(to, cell);
                else if (kind == BaseKinds.Doodad) edit.AddDoodad(to, fine);
                else if (kind == BaseKinds.Animal) edit.AddAnimal(to, cell);
                else if (kind == BaseKinds.SpawnPointType) edit.AddSpawn(to, cell);
                else if (kind == BaseKinds.Harbour) edit.AddHarbour(to, cell);
            }
        }
        foreach (var a in edit.Ambients.ToList())
        {
            if (Swap(BaseKinds.Sound, a.Sound, out bool f) is var s && !f) continue;
            if (!edit.RemoveAmbientAt(a.Cell)) continue;
            changed++;
            if (s is not null) edit.AddAmbient(s.Id, a.Cell);
        }
        return changed;
    }
}

/// <summary>
/// A registry kind of map objects the format survey looks at (<see cref="RemakeOnly.Kinds"/>).
/// </summary>
/// <param name="Kind">the registry kind's name</param>
/// <param name="Entities">the entity kind its objects are found under; null: on the cells, not an entity</param>
[ModApi(Since = "0.4")]
public sealed record RemakeOnlyKind(string Kind, EntityKind? Entities);
