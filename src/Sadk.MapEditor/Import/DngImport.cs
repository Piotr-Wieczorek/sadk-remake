using System.Globalization;
using Core.Game.Editing;
using Core.Game.Logic;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor.Import;

/// <summary>
/// A DnG map imported: the new map's session (unsaved, its history starting there) and what the import did.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record DngImportResult(EditorSession Session, DngImportReport Report);

/// <summary>
/// File, Import DnG map (docs/remake/map-editor.md §6.5): a map of <i>The Settlers II: 10th Anniversary</i> (DnG) read
/// (<see cref="DngMapReader"/>) and made a new map of the editor, as DnG-AdK-Mapedit (public domain) converts one into an AdK
/// map, without its defects (DnG-AdK-Mapedit's review) and without its template: the map is built as File, New builds one
/// (<see cref="NewMaps"/>) and everything on it is put down through set-up mode with the game's operations (<see cref="MapEditing"/>),
/// as Resize map carries a map over (§3.5).
/// <list type="number">
/// <item>DnG's entries are AdK's by their ids: DnG is an older build of the same game, and every pattern, deposit, animal, doodad
/// and ambient sound the S2-modders' description of DnG's format (<c>s2-map-format</c>) and DnG-AdK-Mapedit's lists name is made
/// by AdK's property scripts under the same id [known for the descriptions' ids: 263 of 267 measured against
/// <c>data/game/scripts/properties/*.lua</c>, the four others goods that lie on no map: tools, beer, shield, the donkey; inferred
/// for DnG's maps]. An id the registry lacks is left out and counted;
/// a texture cannot be left out and becomes the ground a new map offers first (<see cref="NewMaps.Grounds"/>).</item>
/// <item>The heights and the water level as DnG has them; the textures, with the import's swaps (<see cref="DngImportRules"/>:
/// DnG's pavement, a building spot in DnG, is the AdK pattern of ship ground, so it becomes sand stones, a building spot too, §6.5).</item>
/// <item>The cells' flags are derived from AdK's textures and objects, never taken from the file (§3.6): the pattern bits
/// (<c>MapModifier_RefreshPatternBitsAll</c> S 00673050), the water, shore and cliff bits and the construction flags
/// (<c>RefreshWaterAndCliffsAll</c> S 00672f30), the objects' bits by their constructors, the continents last.</item>
/// <item>A ground resource stays where AdK's ground holds its good (<see cref="HoldsResource"/>), the rest is counted.</item>
/// <item>The deposits, animals, ambient sounds, doodads and start positions go down where DnG has them, without the editor
/// tools' tests (a resize placed freely, §3.5: what the map's author put there is not taken away); one whose place is outside the
/// map or taken is counted.</item>
/// <item>The map info: the start positions, the slots' kinds, colours, teams and computer levels, the win condition, the water
/// preset and the names as AdK's loader reads DnG's version (<c>MapInfo::Load</c> S 0052bd40) and upgrades it
/// (<see cref="MapInfoUpgrades"/>); every slot's tribe free, since DnG's nations are not AdK's tribes; a new UUID; the editor's
/// defaults for starting goods when given (<see cref="TribeSetup"/>), as File, New.</item>
/// <item>What AdK cannot hold is left out and counted: the triggers of DnG's logic system (map-format.md §9.2).</item>
/// </list>
/// What DnG's map does not hold (harbours and ship routes, the environment, chests, the players' goods and sacrifices) is set in
/// the editor afterwards, as DnG-AdK-Mapedit's tabs set it. [inferred] throughout until a real DnG map has been imported: the
/// three sources describe the format, no DnG map was read.
/// </summary>
[ModApi(Since = "0.3")]
public static class DngImport
{
    /// <summary>
    /// The doodads that store a lifetime in a map file: the registry's (<see cref="DoodadDef.LifeTime"/> at least 0), as for an
    /// AdK map (<c>MatchMaps.Parse</c>). DnG's doodads are AdK's by their ids; the ones <c>s2-map-format</c> (<c>doodads.rs</c>
    /// <c>has_lifetime</c>) and DnG-AdK-Mapedit (<c>is_lifetime_dng</c>) give a lifetime, the geologist's signs, are those AdK's
    /// <c>doodads.lua</c> gives one (<c>dd_setLifeTime</c>) [known for the names; inferred for a real map].
    /// </summary>
    public static Func<int, bool> LifetimeOf(Registry registry) =>
        id => registry.TryGetById(BaseKinds.Doodad, id, out var d) && d.Definition is DoodadDef { LifeTime: >= 0 };

    /// <summary>
    /// Reads the DnG map at <paramref name="path"/> (<see cref="DngMapReader.Load"/>).
    /// </summary>
    public static DngMap Read(string path, Registry registry) => DngMapReader.Load(path, LifetimeOf(registry));

    /// <summary>
    /// The DnG import as File, Import's entry (<see cref="MapImporters.DngId"/>): the file read and converted with the import's
    /// data (<see cref="DngImportRules.Read"/>, the object list's obsolete entries left out) and the editor's starting goods; the
    /// report's lines, and the swap presets the import's data offers.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static MapImported Run(MapImportRequest request)
    {
        var rules = DngImportRules.Read(request.Vfs, m => Godot.GD.PushWarning($"core.mapeditor: {m}")) with { Obsolete = request.Obsolete };
        var result = Convert(Read(request.File, request.Registry), request.Name, request.Catalog, request.Registry, rules, request.TribeSetup);
        return new MapImported(result.Session, result.Report.Name, result.Report.Lines().ToList()) { Offers = rules.Offers };
    }

    /// <summary>
    /// Makes the DnG map a new map of the editor named <paramref name="name"/>.
    /// </summary>
    /// <param name="dng">the map read</param>
    /// <param name="name">the new map's name (the file's, <see cref="EditorMaps.Sanitize"/>)</param>
    /// <param name="catalog">the mod set's simulation</param>
    /// <param name="registry">the mod set's registry</param>
    /// <param name="rules">the import's data (<see cref="DngImportRules.Read"/>)</param>
    /// <param name="setup">the editor's defaults for a new map's starting goods, or null for the tribes' own</param>
    public static DngImportResult Convert(DngMap dng, string name, SimulationCatalog catalog, Registry registry, DngImportRules rules,
        TribeSetup? setup = null)
    {
        var src = dng.Map;
        int w = src.Width, h = src.Height;
        if (w < 1 || h < 1) throw new InvalidDataException($"a map of {w} × {h} cells");
        if (src.VertexWidth != 4 * w + 1 || src.VertexHeight != 4 * h + 1 || src.Heights.Length != src.VertexWidth * src.VertexHeight
            || src.Patterns.Length != w * h || src.GroundResources.Length != w * h)
            throw new InvalidDataException($"the grids do not fit a map of {w} × {h} cells");
        var grounds = NewMaps.Grounds(registry);
        if (grounds.Count == 0) throw new InvalidOperationException("the registry has no ground textures");
        var report = new DngImportReport
        {
            Name = name, Width = w, Height = h, MapInfoVersion = src.Info.Version, LogicVersion = src.LogicVersion,
        };
        var map = NewMaps.Create(registry, name, w, h, grounds[0].Id);
        map.MinHeight = src.MinHeight;
        map.Heights = (int[])src.Heights.Clone();
        map.Patterns = Textures(src, registry, rules, grounds[0], report);
        map.UidCounter = Math.Max(map.UidCounter, src.UidCounter);
        TakeInfo(src.Info, map.Info, registry, setup, report);
        var session = NewMaps.Session(catalog, registry, map);
        new Carry(src, session.Edit, registry, rules, report).Run();
        if (src.Triggers.Count > 0)
            report.LeftOut.Add(new DngImportLeftOut(DngImportKinds.Triggers, DngImportReasons.Missing, src.Triggers.Count,
                string.Join(", ", src.Triggers.Select(t => t.Name).Where(n => n.Length > 0).Distinct())));
        return new DngImportResult(session, report);
    }

    /// <summary>
    /// Whether a cell's ground holds a ground resource of the good: <c>MapModifier::CanHoldResourceAtCell</c> S 00674210 (a good
    /// that lies on water, <see cref="GoodRulesDef.GroundResourceOnWater"/>, on a water cell; any other on land with the mining
    /// bit) without its test for a shore beside a water cell, which the shipped maps' fish do not keep (Resize map carries them
    /// so too, §3.5). DnG-AdK-Mapedit drops the mining goods off rock textures the same way.
    /// </summary>
    public static bool HoldsResource(MapSystem map, MapPos cell, RegistryEntry good)
    {
        uint bits = map.GridStateAt(cell);
        bool water = (bits & GridBits.Water) != 0;
        return GoodRulesDef.Of(good)?.GroundResourceOnWater == true ? water : !water && (bits & GridBits.Mining) != 0;
    }

    // the cells' patterns: an id the registry lacks becomes the first ground, then the import's texture swaps
    static int[] Textures(S2mMap src, Registry registry, DngImportRules rules, RegistryEntry fallback, DngImportReport report)
    {
        var ids = (int[])src.Patterns.Clone();
        var unknown = new SortedDictionary<int, int>();
        var known = new Dictionary<int, bool>();
        for (int i = 0; i < ids.Length; i++)
        {
            int id = ids[i];
            if (!known.TryGetValue(id, out bool k)) known[id] = k = registry.TryGetById(BaseKinds.Pattern, id, out _);
            if (k) continue;
            unknown[id] = unknown.GetValueOrDefault(id) + 1;
            ids[i] = fallback.Id;
        }
        foreach (var (id, n) in unknown)
            report.Swapped.Add(new DngImportSwap(DngImportKinds.Textures, Hex(id), fallback.Key, n));
        foreach (var line in rules.Swaps)
        {
            if (line.FromKind != Logic.Swaps.Textures || line.ToKind != Logic.Swaps.Textures) continue;
            if (!registry.TryGet(BaseKinds.Pattern, line.From, out var from) || !registry.TryGet(BaseKinds.Pattern, line.To, out var to)) continue;
            int n = 0;
            for (int i = 0; i < ids.Length; i++)
                if (ids[i] == from.Id)
                {
                    ids[i] = to.Id;
                    n++;
                }
            report.Swapped.Add(new DngImportSwap(DngImportKinds.Textures, from.Key, to.Key, n));
        }
        report.Converted.Add(new DngImportCount(DngImportKinds.Cells, ids.Length));
        return ids;
    }

    // the map info's fields DnG's version holds (MapInfo::Load S 0052bd40's gates, S2mReader.ReadMapInfo) laid over a new map's;
    // the start positions go down with the objects (Carry), so the slots are seated as the editor seats them
    static void TakeInfo(MapInfo from, MapInfo to, Registry registry, TribeSetup? setup, DngImportReport report)
    {
        int v = from.Version;
        var nations = new List<string>();
        for (int k = 0; k < 8; k++)
        {
            // the slot kinds are AdK's (0 none, 1 computer, 2 human: s2-map-format's PlayerType)
            to.PlayerController[k] = from.PlayerController[k] is >= 0 and <= 2 ? from.PlayerController[k] : 0;
            if (v < 3) continue;
            var (nation, colour, team, ai) = from.Players[k];
            var mine = to.Players[k];
            to.Players[k] = (mine.Tribe, colour is >= 0 and <= 7 ? colour : mine.Colour, team is >= -1 and <= 7 ? team : mine.Team,
                v >= 6 && ai is >= 0 and <= 2 ? ai : mine.Ai);
            if (k < from.StartPositions.Count && nation >= 0) nations.Add($"{k + 1} → {nation}");
        }
        // DnG's mission targets 1 to 3 are AdK's win conditions of the same numbers; 4, reaching the portal, AdK has not
        // (s2-map-format logic.rs MissionTarget) [inferred]
        if (v >= 1) to.WinCondition = from.WinCondition is >= 1 and <= 3 ? from.WinCondition : 0;
        if (v >= 4) to.WaterPreset = from.WaterPreset;
        if (v >= 8)
            for (int k = 0; k < 8; k++)
                if (from.PlayerNames[k] is { Length: > 0 } n) to.PlayerNames[k] = n;
        MapInfoUpgrades.Apply(to, v, registry);
        setup?.Apply(to, registry);
        if (nations.Count > 0)
            report.LeftOut.Add(new DngImportLeftOut(DngImportKinds.Tribes, DngImportReasons.Setup, nations.Count, string.Join(", ", nations)));
    }

    static string Hex(int id) => "0x" + unchecked((uint)id).ToString("x8", CultureInfo.InvariantCulture);

    // ── The objects, through set-up mode ─────────────────────────────────────────────────────────────────────────────

    sealed class Carry(S2mMap src, MapEditing edit, Registry registry, DngImportRules rules, DngImportReport report)
    {
        readonly MapSystem map = edit.Map;
        readonly SortedDictionary<(string Kind, int Id), int> unknown = new();
        readonly SortedDictionary<string, int> place = new(StringComparer.Ordinal);
        readonly SortedDictionary<string, int> ground = new(StringComparer.Ordinal);
        readonly SortedDictionary<(string Kind, string Name), int> obsolete = new();
        readonly Dictionary<string, int> converted = new(StringComparer.Ordinal);
        readonly MapPlacer placer = new(edit, registry, PlaceRule.WhereFree);
        // the kinds the import carries (MapContentKind.Imported), the cells' then the vertices', each by its carry order
        readonly List<MapContentKind> kinds = MapContentKinds.All().Where(k => k.Imported).OrderBy(k => k.OnVertices).ThenBy(k => k.CarryOrder).ToList();
        int resources, starts;

        public void Run()
        {
            edit.Begin("!core.mapeditor.import.title");
            try
            {
                Resources();
                foreach (var kind in kinds.Where(k => !k.OnVertices)) Objects(kind);
                // the doodads in an edit of their own, after the deposits' bracket closed: its close takes off the doodads a new
                // deposit obstructs (DoodadSystem.RemoveObstructedAll), and the map has them side by side (MapResize does so too)
                edit.End();
                edit.Begin("!core.mapeditor.import.title");
                foreach (var kind in kinds.Where(k => k.OnVertices)) Objects(kind);
                Starts();
            }
            finally { edit.End(); }
            map.RebuildContinents();
            Tell();
        }

        bool Known(string kind, string reportKind, int id, out RegistryEntry entry)
        {
            if (registry.TryGetById(kind, id, out entry)) return true;
            unknown[(reportKind, id)] = unknown.GetValueOrDefault((reportKind, id)) + 1;
            return false;
        }

        void Missed(string kind) => place[kind] = place.GetValueOrDefault(kind) + 1;

        void Resources()
        {
            for (int y = 0; y < src.Height; y++)
                for (int x = 0; x < src.Width; x++)
                {
                    var r = src.GroundResources[y * src.Width + x];
                    if (r.Type == -1 || r.Amount <= 0) continue;
                    if (!Known(BaseKinds.Good, DngImportKinds.Resources, r.Type, out var good)) continue;
                    var c = new MapPos(x, y);
                    if (!HoldsResource(map, c, good))
                    {
                        ground[good.Key] = ground.GetValueOrDefault(good.Key) + 1;
                        continue;
                    }
                    edit.SetResource(c, new CellResource(r.Amount, r.Type));
                    resources++;
                }
        }

        // each object of a kind the file holds, where it lies, where no object of the kind stands there yet (PlaceRule.WhereFree);
        // a type the rules mark obsolete is left out by name
        void Objects(MapContentKind kind)
        {
            foreach (var o in kind.Objects(src))
            {
                if (!Known(kind.RegistryKind, kind.Name, o.Type, out var type)) continue;
                if (rules.Obsolete.Contains((kind.RegistryKind, type.Key)))
                {
                    string name = (type.Definition as DoodadDef)?.Name is { Length: > 0 } n ? n : type.Key;
                    obsolete[(kind.Name, name)] = obsolete.GetValueOrDefault((kind.Name, name)) + 1;
                    continue;
                }
                bool there = kind.OnVertices ? map.InVertexGrid(o.Vertex) : map.InMap(o.Cell);
                if (!there || !kind.Put(placer, type, o, o.Cell, o.Vertex)) Missed(kind.Name);
                else converted[kind.Name] = converted.GetValueOrDefault(kind.Name) + 1;
            }
        }

        void Starts()
        {
            var cells = new List<MapPos>();
            foreach (var s in src.Info.StartPositions)
            {
                var c = new MapPos(s.X, s.Y);
                if (!map.InMap(c) || cells.Contains(c)) Missed(DngImportKinds.Starts);
                else cells.Add(c);
            }
            if (cells.Count > 0) edit.SetStartPositions(cells);
            starts = edit.StartPositions.Count;
        }

        void Tell()
        {
            report.Converted.Add(new DngImportCount(DngImportKinds.Resources, resources));
            foreach (var kind in kinds.OrderBy(k => k.Order)) report.Converted.Add(new DngImportCount(kind.Name, converted.GetValueOrDefault(kind.Name)));
            report.Converted.Add(new DngImportCount(DngImportKinds.Starts, starts));
            foreach (var ((kind, id), n) in unknown) report.LeftOut.Add(new DngImportLeftOut(kind, DngImportReasons.Unknown, n, Hex(id)));
            foreach (var (good, n) in ground) report.LeftOut.Add(new DngImportLeftOut(DngImportKinds.Resources, DngImportReasons.Ground, n, good));
            foreach (var (kind, n) in place) report.LeftOut.Add(new DngImportLeftOut(kind, DngImportReasons.Place, n));
            foreach (var ((kind, key), n) in obsolete) report.LeftOut.Add(new DngImportLeftOut(kind, DngImportReasons.Obsolete, n, key));
        }
    }
}
