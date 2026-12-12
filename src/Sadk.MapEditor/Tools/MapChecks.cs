using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// How much a problem of Check map weighs: an error keeps the map from playing as meant (a start position in the water), a
/// warning is very likely a mistake (a harbour no ship route reaches), a note is worth knowing (players on different islands).
/// </summary>
[ModApi(Since = "0.3")]
public enum ProblemLevel { Error, Warning, Note }

/// <summary>
/// A problem Check map found: its weight, its text, and the cell it is shown at on the map (null for the map as a whole).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapProblem(ProblemLevel Level, string Text, MapPos? Cell);

/// <summary>
/// What a check reads: the edited world (its map system for the grids, <see cref="Grid"/>), the map as Save would write it
/// (<see cref="Map"/>, the world's export) and the registry for the names.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapCheckInput(World World, S2mMap Map, Registry Registry)
{
    /// <summary>
    /// The world's map: heights, patterns, grid bits, continents.
    /// </summary>
    public MapSystem Grid => World.System<MapSystem>();

    /// <summary>
    /// The map's format (map-editor.md §6.4): the checks of a format (<see cref="MapCheck.Format"/>) run only in it.
    /// </summary>
    public MapFormat Format { get; init; } = MapFormat.Remake;

    /// <summary>
    /// The name Save writes the map under (the file's base name), or null when it has none yet.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// The catalog that tells the base game's registry entries from the mods' (<see cref="MapFormats.InOriginal"/>), or null.
    /// </summary>
    public SimulationCatalog? Catalog { get; init; }

    /// <summary>
    /// The other maps the game knows (every map package's name and identity but the map's own package): a map's identity is its
    /// own (map-format.md §7 X18).
    /// </summary>
    public IReadOnlyList<(string Name, Guid Id)> OtherMaps { get; init; } = [];

    /// <summary>
    /// The files of the package the map was read from or last saved to (its environment, scripts), or null for a new map.
    /// </summary>
    public byte[]? Package { get; init; }

    /// <summary>
    /// The mods the map carries and requires (map-editor.md §6.1).
    /// </summary>
    public MapMods Mods { get; init; } = MapMods.None;

    /// <summary>
    /// The player's mods and the loaded set.
    /// </summary>
    public Sadk.Engine.Mods.InstalledMods Installed { get; init; } = Sadk.Engine.Mods.InstalledMods.None;

    /// <summary>
    /// The map's C# script files as the next save writes them (map-editor.md §6.2).
    /// </summary>
    public IReadOnlyList<MapScriptFile> Scripts { get; init; } = [];

    /// <summary>
    /// The compiler of maps' scripts, or null without one.
    /// </summary>
    public Sadk.Engine.Mods.MapScriptBuild? ScriptBuild { get; init; }
}

/// <summary>
/// One check of Check map (docs/remake/map-editor.md §3, Tools): an entry of <see cref="MapChecks.Registry"/>, run in the order of
/// <see cref="Order"/>; a mod adds its own checks the same way.
/// <code><![CDATA[
/// ctx.Own(MapChecks.Registry.Register(new MapCheck("mymod.check.wells", 900, input => MyWellsCheck(input))));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapCheck(string Id, int Order, Func<MapCheckInput, IEnumerable<MapProblem>> Run) : IEditorEntry
{
    /// <summary>
    /// The format the check belongs to (the Original format's rules, map-editor.md §6.4), or null for a check of every format.
    /// </summary>
    public MapFormat? Format { get; init; }
}

/// <summary>
/// Check map (docs/remake/map-editor.md §3, Tools): the original's Validate Map and the remake's own checks.
/// <list type="bullet">
/// <item><description><b>Validate Map</b> (tool 7, <c>GameSystem_CallSub673050</c> S 006010d0, map-editor-devtools.md §2.3): the
/// original refreshes every cell's pattern bits (<c>MapModifier_RefreshPatternBitsAll</c> S 00673050,
/// <see cref="Core.Game.Editing.GridBitPasses.RefreshPatternBitsAll"/>) and checks and reports nothing. The editor runs the same
/// refresh as an undoable edit before the checks and reports the cells it changed (<see cref="EditorView.CheckMap"/>).</description></item>
/// <item><description><b>The remake's own</b> (<see cref="RegisterOwn"/>): the start positions (there are some, each inside the
/// map, on land, not blocked, with room for a building, none twice; the land masses they lie on), the map info (starting goods
/// and sacrifices for every tribe), the harbours and ship routes (each harbour with an exit and reached by a route, each route's
/// harbours there), the objects (deposits and chest places in the water; animals on cells the original's save took them off,
/// <c>NResources::System::RemoveAnimalsOnBlockedCells</c> S 0053f4a0).</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.3")]
public static class MapChecks
{
    /// <summary>
    /// The checks Check map runs, core.mapeditor's own and the mods'.
    /// </summary>
    public static EditorRegistry<MapCheck> Registry { get; } = new();

    public const string StartsId = "core.mapeditor.check.starts";
    public const string MapInfoId = "core.mapeditor.check.mapinfo";
    public const string HarboursId = "core.mapeditor.check.harbours";
    public const string ObjectsId = "core.mapeditor.check.objects";

    /// <summary>
    /// The grid bits an animal may not stand on in a saved map: blocked 0x1, cliff 0x40, building 0x100, logic object 0x400, the
    /// bits <c>NResources::System::RemoveAnimalsOnBlockedCells</c> S 0053f4a0 tests before the original writes a map
    /// (<c>GameFile_ResetWorldForMapExport</c> S 005aa150).
    /// </summary>
    public const uint AnimalBlockingBits = 0x1 | 0x40 | 0x100 | 0x400;

    /// <summary>
    /// Every registered check over the map, in their order; a check that throws is reported as an error of its own.
    /// </summary>
    public static List<MapProblem> Run(MapCheckInput input)
    {
        var problems = new List<MapProblem>();
        foreach (var check in Registry.All)
        {
            if (check.Format is { } format && format != input.Format) continue;
            try { problems.AddRange(check.Run(input)); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or IndexOutOfRangeException or KeyNotFoundException or NullReferenceException)
            {
                problems.Add(new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.failed", check.Id, e.Message), null));
            }
        }
        return problems;
    }

    /// <summary>
    /// core.mapeditor's own checks.
    /// </summary>
    internal static IDisposable RegisterOwn() => new Owned(
    [
        Registry.Register(new MapCheck(StartsId, 100, Starts)),
        Registry.Register(new MapCheck(MapInfoId, 200, MapInfo)),
        Registry.Register(new MapCheck(HarboursId, 300, Harbours)),
        Registry.Register(new MapCheck(ObjectsId, 400, Objects)),
    ]);

    // ── Start positions ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The start positions: at least one; no more than the player slots (<see cref="Core.Game.PlayerTable.SlotCount"/>, the rest
    /// get no player); each inside the map, not in the water, not blocked, with room for a building of some size (the start
    /// building stands there; <see cref="EditorOverlays.SpotFlags"/>) unless the player has a headquarters on the map, none on another's cell; and a note when the players start on
    /// different land masses (they meet only by ship).
    /// </summary>
    public static IEnumerable<MapProblem> Starts(MapCheckInput input)
    {
        var map = input.Grid;
        var starts = input.Map.Info.StartPositions.Select(MapDataLayers.Pos).ToList();
        if (starts.Count == 0)
        {
            yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.nostarts"), null);
            yield break;
        }
        if (starts.Count > Core.Game.PlayerTable.SlotCount)
            yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.toomanystarts", starts.Count, Core.Game.PlayerTable.SlotCount), null);
        var query = GameQuery.AllOwnedBy(map, EditorOverlays.AskedPlayer);
        var lands = new SortedDictionary<int, List<int>>();
        for (int i = 0; i < starts.Count; i++)
        {
            var cell = starts[i];
            if (!map.InMap(cell))
            {
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.startoutside", i + 1, cell.X, cell.Y), null);
                continue;
            }
            int same = starts.FindIndex(s => s == cell);
            if (same < i) yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.startsame", i + 1, same + 1), cell);
            if (map.HasBits(cell, GridBits.Water))
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.startwater", i + 1), cell);
            else if (PlacedChecks.HasHeadquarters(input.World, i)) { }
            else if (map.HasBits(cell, GridBits.Blocked))
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.startblocked", i + 1), cell);
            else if ((EditorOverlays.SpotFlags(query, cell) & 0x1f) is 0 or 0x10)
                yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.startnospot", i + 1), cell);
            int continent = map.ContinentAt(cell);
            if (!lands.TryGetValue(continent, out var players)) lands[continent] = players = [];
            players.Add(i + 1);
        }
        if (lands.Count > 1)
            yield return new MapProblem(ProblemLevel.Note, T("!core.mapeditor.check.startlands",
                string.Join(" · ", lands.Values.Select(p => string.Join(", ", p)))), null);
    }

    // ── Map info ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The map info: starting goods for every tribe (a player of a tribe without them starts with an empty store,
    /// <see cref="MapInfoState.InitialGoodsFor"/>) and sacrifices for every tribe (a note: the map's own list of what the tribe's
    /// temple takes; the original's new map fills both from the tribes, <c>MapInfo::Reset</c> S 0052b8d0).
    /// </summary>
    public static IEnumerable<MapProblem> MapInfo(MapCheckInput input)
    {
        // the Original format's rules say it as an error (OriginalChecks.MapInfo: the original reads them as written)
        if (input.Format == MapFormat.Original) yield break;
        var info = input.Map.Info;
        foreach (var tribe in input.Registry.EntriesById(BaseKinds.Tribe).Where(e => e.Definition is TribeDef))
        {
            string name = ((TribeDef)tribe.Definition!).Name is { Length: > 0 } n ? n : tribe.Key;
            if (!info.InitialGoods.TryGetValue(tribe.Id, out var goods) || goods.Count == 0)
                yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.nogoods", name), null);
            if (!info.Sacrifices.TryGetValue(tribe.Id, out var sacrifices) || sacrifices.Count == 0)
                yield return new MapProblem(ProblemLevel.Note, T("!core.mapeditor.check.nosacrifices", name), null);
        }
    }

    // ── Harbours and ship routes ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The harbours and the stored ship routes (map-format.md §6.1: routes are stored, never computed): a harbour without an exit
    /// (no ship reaches it), a harbour no route reaches (with more than one harbour on the map), a route whose harbours are not on
    /// the map, an exit that names a route the map does not have.
    /// </summary>
    public static IEnumerable<MapProblem> Harbours(MapCheckInput input)
    {
        var m = input.Map;
        var harbours = m.Harbors.Where(h => h.Id is not null).Select(h => h.Id!.Value).ToHashSet();
        var routes = m.Routes.Where(r => r.Id is not null).Select(r => r.Id!.Value).ToHashSet();
        var reached = new HashSet<long>();
        foreach (var r in m.Routes)
        {
            var at = r.Path.Count > 0 ? MapDataLayers.Pos(r.Path[0]) : (MapPos?)null;
            foreach (var h in new[] { r.HarborA, r.HarborB })
            {
                if (h is { } id && harbours.Contains(id)) reached.Add(id);
                else yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.routeharbour", r.Id, h), at);
            }
        }
        foreach (var h in m.Harbors)
        {
            var cell = MapDataLayers.Pos(h.Cell);
            string name = MapDataLayers.Name(input.Registry, BaseKinds.Harbour, unchecked((int)h.PropertyId));
            if (h.Exits.Count == 0) yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.harbournoexit", name, cell.X, cell.Y), cell);
            else if (m.Harbors.Count > 1 && h.Id is { } id && !reached.Contains(id))
                yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.harbournoroute", name, cell.X, cell.Y), cell);
            foreach (var e in h.Exits)
                if (e.Route is { } route && !routes.Contains(route))
                    yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.exitroute", name, cell.X, cell.Y, route), MapDataLayers.Pos(e.Cell));
        }
    }

    // ── Objects ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The objects: a deposit or a chest place in the water; an animal on a cell the original's save took animals off
    /// (<see cref="AnimalBlockingBits"/>; the remake's save keeps them, so they are listed here to be moved or removed).
    /// </summary>
    public static IEnumerable<MapProblem> Objects(MapCheckInput input)
    {
        var map = input.Grid;
        foreach (var d in input.Map.Deposits)
        {
            var cell = MapDataLayers.Pos(d.Cell);
            if (map.InMap(cell) && map.HasBits(cell, GridBits.Water))
                yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.depositwater",
                    MapDataLayers.Name(input.Registry, BaseKinds.Deposit, d.PropertyId), cell.X, cell.Y), cell);
        }
        foreach (var a in input.Map.Animals)
        {
            var cell = MapDataLayers.Pos(a.CurrentCell.X >= 0 ? a.CurrentCell : a.Home);
            if (map.InMap(cell) && (map.GridStateAt(cell) & AnimalBlockingBits) != 0)
                yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.animalblocked",
                    MapDataLayers.Name(input.Registry, BaseKinds.Animal, a.PropertyId), cell.X, cell.Y), cell);
        }
        foreach (var c in input.Map.Info.ChestPositions.Distinct())
        {
            var cell = MapDataLayers.Pos(c);
            if (map.InMap(cell) && map.HasBits(cell, GridBits.Water))
                yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.chestwater", cell.X, cell.Y), cell);
        }
    }

    static string T(string key, params object?[] args) => string.Format(Locale.Fetch(key), args);

    sealed class Owned(IDisposable[] parts) : IDisposable
    {
        public void Dispose()
        {
            foreach (var p in parts) p.Dispose();
        }
    }
}
