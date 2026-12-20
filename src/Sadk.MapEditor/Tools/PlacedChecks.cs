using Core.Game.Chests;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Village;
using Core.MapEditor.Objects;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// Check map's part for the buildings, ships and chests of the map (docs/remake/map-editor.md §3, §6): a player with some and without a
/// start position; a building outside its player's land, on ground later edits took from it, or where a player's headquarters
/// comes; a ship that does not lie on water or finds no coast of its player's; a chest on a cell nobody can walk on; and the types of
/// mods that are not loaded.
/// </summary>
[ModApi(Since = "0.3")]
public static class PlacedChecks
{
    public const string Id = "core.mapeditor.check.placed";

    internal static void Register(Sadk.Engine.Mods.Registrar to) => to.Register(MapChecks.Registry, new MapCheck(Id, 450, Run));

    public static IEnumerable<MapProblem> Run(MapCheckInput input)
    {
        var edit = new MapEditing(input.World);
        return [.. Players(edit), .. Buildings(edit, input.Registry), .. Ships(edit), .. Chests(edit), .. Unknown(input)];
    }

    /// <summary>
    /// Whether a player slot has a headquarters on the map, which a match starts it with instead of one at its start position.
    /// </summary>
    internal static bool HasHeadquarters(World world, int slot) =>
        world.System<VillageSystem>().Buildings.Any(b => b.Owner == slot && VillageSystem.IsHeadquartersType(b.Definition));

    static IEnumerable<MapProblem> Players(MapEditing edit)
    {
        var counts = new SortedDictionary<int, (int Buildings, int Ships, MapPos At)>();
        foreach (var b in edit.Buildings) counts[b.Owner] = counts.TryGetValue(b.Owner, out var n) ? n with { Buildings = n.Buildings + 1 } : (1, 0, b.Cell);
        foreach (var s in edit.Ships) counts[s.Owner] = counts.TryGetValue(s.Owner, out var n) ? n with { Ships = n.Ships + 1 } : (0, 1, s.Cell);
        foreach (var (slot, n) in counts)
            if (slot >= edit.StartPositions.Count)
                yield return new MapProblem(ProblemLevel.Error, T("nostart", slot + 1, n.Buildings, n.Ships), n.At);
    }

    static IEnumerable<MapProblem> Buildings(MapEditing edit, Registry registry)
    {
        var map = edit.Map;
        foreach (var b in edit.Buildings)
        {
            if (b.Type is not { } type) continue;
            string name = BuildingSection.NameOf(type);
            if (b.FootprintCells.Any(c => !map.InMap(c) || map.HasBits(c, GridBits.Water | GridBits.Cliff)))
                yield return new MapProblem(ProblemLevel.Error, T("ground", name, b.Cell.X, b.Cell.Y), b.Cell);
            else if (Steepest(map, b) > MostSlope)
                yield return new MapProblem(ProblemLevel.Warning, T("uneven", name, b.Cell.X, b.Cell.Y), b.Cell);
            if (map.TerritoryAt(b.Cell) != b.Owner)
                yield return new MapProblem(ProblemLevel.Error, T("land", name, b.Cell.X, b.Cell.Y, b.Owner + 1), b.Cell);
        }
        // a player without a headquarters on the map gets one at the start position
        for (int i = 0; i < edit.StartPositions.Count; i++)
        {
            var start = edit.StartPositions[i];
            if (HasHeadquarters(edit.World, i)) continue;
            var cells = edit.Map.PlacementClasses.Footprint(start, HeadquartersSize(edit, registry, i)).Append(HexGrid.Step(start, 1)).ToHashSet();
            foreach (var b in edit.Buildings)
                if (b.FootprintCells.Any(cells.Contains))
                    yield return new MapProblem(ProblemLevel.Error, T("onstart", b.Type is { } t ? BuildingSection.NameOf(t) : "?", b.Cell.X, b.Cell.Y, i + 1), b.Cell);
            foreach (var c in edit.Chests)
                if (cells.Contains(c.Cell)) yield return new MapProblem(ProblemLevel.Error, T("chestonstart", c.Cell.X, c.Cell.Y, i + 1), c.Cell);
        }
    }

    // the size of the headquarters a player gets: the tribe's, or without one any tribe's
    static int HeadquartersSize(MapEditing edit, Registry registry, int slot) =>
        (edit.TribeOf(slot) is { } own ? [own] : registry.EntriesById(BaseKinds.Tribe).Select(e => e.Definition).OfType<TribeDef>())
        .SelectMany(t => MapEditing.BuildingTypes(t, edit.Map.PlacementClasses)).Select(e => e.Definition).OfType<BuildingDef>()
        .Where(VillageSystem.IsHeadquartersType).Select(d => d.Size).FirstOrDefault();

    /// <summary>
    /// The steepest slope a building of any size takes (<see cref="GameQuery.CanPlaceBuildingAt"/>: 3 classes).
    /// </summary>
    const int MostSlope = 3;

    static int Steepest(MapSystem map, Building b)
    {
        int most = 0, at = map.HeightAt(b.Cell.SampleVertex);
        foreach (var c in b.FootprintCells)
            if (map.InMap(c)) most = Math.Max(most, Math.Abs(SlopeRules.SlopeClass(map.HeightAt(c.SampleVertex) - at)));
        return most;
    }

    static IEnumerable<MapProblem> Ships(MapEditing edit)
    {
        var map = edit.Map;
        foreach (var s in edit.Ships)
            if (!map.InMap(s.Cell) || !map.HasBits(s.Cell, GridBits.Water))
                yield return new MapProblem(ProblemLevel.Error, T("shipland", s.Cell.X, s.Cell.Y, s.Owner + 1), s.Cell);
            else if (!edit.ShipFindsAnchorage(s.Owner, s.Cell))
                yield return new MapProblem(ProblemLevel.Warning, T("shipsinks", s.Cell.X, s.Cell.Y, s.Owner + 1, MapEditing.AnchorageReach), s.Cell);
    }

    static IEnumerable<MapProblem> Chests(MapEditing edit)
    {
        foreach (var c in edit.Chests)
            if (!edit.Map.InMap(c.Cell) || edit.Map.HasBits(c.Cell, GridBits.Water) || edit.Map.HasBits(c.Cell, GridBits.Cliff)
                || edit.Map.HasBits(c.Cell, GridBits.Blocked) || edit.Map.HasBits(c.Cell, GridBits.Building))
                yield return new MapProblem(ProblemLevel.Warning, T("chestground", c.Cell.X, c.Cell.Y), c.Cell);
    }

    static IEnumerable<MapProblem> Unknown(MapCheckInput input)
    {
        foreach (var g in input.World.System<VillageSystem>().UnknownMapBuildings.GroupBy(b => b.Type))
            yield return new MapProblem(ProblemLevel.Warning, T("unknownbuilding", g.Key, g.Count()), g.First().Cell);
        foreach (var g in input.World.System<ChestSystem>().UnknownMapChests.GroupBy(c => c.Good))
            yield return new MapProblem(ProblemLevel.Warning, T("unknowngood", g.Key, g.Count()), g.First().Cell);
    }

    static string T(string key, params object?[] args) => string.Format(Locale.Fetch("!core.mapeditor.placed.check." + key), args);
}

/// <summary>
/// The buildings, ships and chests for the status bar and the statistics.
/// </summary>
static class PlacedNames
{
    /// <summary>
    /// What of them is on a cell, named with the player or the content; a building on every cell it covers.
    /// </summary>
    internal static IEnumerable<string> At(EditorContext c, MapPos cell)
    {
        if (c.Edit.BuildingAt(cell) is { Type: { } type } b) yield return T("ofplayer", BuildingSection.NameOf(type), b.Owner + 1);
        if (c.Edit.ShipAt(cell) is { } s) yield return T("ofplayer", Locale.Fetch("!core.mapeditor.objects.ship"), s.Owner + 1);
        if (c.Edit.ChestAt(cell) is { } chest) yield return T("chest", ChestSection.ContentOf(c, chest));
    }

    /// <summary>
    /// The statistics' rows of them, from the map as Save writes it: the group, the name, the cell.
    /// </summary>
    internal static IEnumerable<(string Group, string Name, MapPos Cell)> Count(S2mMap m, Registry registry)
    {
        foreach (var b in MapBuildings.Of(m))
            yield return ("buildings", registry.TryGet(BaseKinds.Building, b.Type, out var type) ? BuildingSection.NameOf(type) : b.Type, b.Cell);
        foreach (var s in Core.Game.Navy.MapShips.Of(m)) yield return ("objects", "ship", s.Cell);
        foreach (var c in MapChests.Of(m)) yield return ("objects", "goodschest", c.Cell);
    }

    static string T(string key, params object?[] args) => string.Format(Locale.Fetch("!core.mapeditor.placed." + key), args);
}
