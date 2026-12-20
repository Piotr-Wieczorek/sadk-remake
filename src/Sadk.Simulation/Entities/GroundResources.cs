using Sadk.Engine;
using Core.Game.Logic;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <summary>
/// The ground resources (map-resources.md §2.3, §3.8): per cell <c>{amount, good id}</c>, empty <c>{0, −1}</c>, an amount of 1..7
/// or 1000 for unlimited, written only through these operations of the original's <c>MapModifier</c>. Each change is
/// announced as <see cref="MapChanged"/> with <see cref="MapLayer.GroundResources"/> for the cell (the original has no event:
/// its geologist signs and resource hints read the grid).
/// </summary>
public static class GroundResources
{
    /// <summary>
    /// The marker of an unlimited cell (S 00674650).
    /// </summary>
    [ModApi]
    public static int Unlimited => 1000;

    /// <summary>
    /// The highest amount a cell holds (S 006745e0).
    /// </summary>
    [ModApi]
    public static int Cap => 7;

    /// <summary>
    /// <c>MapModifier::CanHoldResourceAtCell</c> S 00674210: a water cell (0x4) holds only a good that lies on water
    /// (<see cref="GoodRulesDef.GroundResourceOnWater"/>, the original's <c>fish</c>), and only when one of its six neighbours
    /// is a shore cell (0x8); a land cell never holds such a good, any other only with the mining bit (0x10).
    /// </summary>
    [ModApi]
    public static bool CanHoldResourceAt(this MapSystem map, MapPos cell, int type)
    {
        uint bits = map.GridStateAt(cell);
        bool onWater = OnWater(map, type);
        if ((bits & GridBits.Water) == 0) return !onWater && (bits & GridBits.Mining) != 0;
        if (!onWater) return false;
        foreach (var n in HexGrid.Ring(cell, 1))
            if (map.InMap(n) && map.HasBits(n, GridBits.Shore)) return true;
        return false;
    }

    static bool OnWater(MapSystem map, int type) =>
        map.World.Registry is { } r && r.TryGetById(BaseKinds.Good, type, out var e) && GoodRulesDef.Of(e)?.GroundResourceOnWater == true;

    /// <summary>
    /// <c>MapModifier::AddResourceAtCell</c> S 006745e0: when the cell may hold the type, an empty cell takes it; a cell of that
    /// type gets <c>min(7, amount + n)</c>, an unlimited one counting as 7 (so it becomes limited); a cell of another type
    /// stays as it is.
    /// </summary>
    [ModApi]
    public static void AddResourceAt(this MapSystem map, MapPos cell, int type, int n)
    {
        if (!map.CanHoldResourceAt(cell, type)) return;
        var r = map.ResourceAt(cell);
        if (r.Type != -1 && r.Type != type) return;
        int amount = r.Amount == Unlimited ? Cap : r.Amount;
        Set(map, cell, new CellResource(Math.Min(Cap, amount + n), type));
    }

    /// <summary>
    /// <c>MapModifier::ConsumeResourceAtCell</c> S 00674650: only when the cell holds the type, one unit is taken: the cell
    /// holds what <c>map.resourceConsume</c> answers (<see cref="IResourceConsumeRule"/>; the original's: not when it is
    /// unlimited, else one unit less while the amount is positive (capped at 7), and at 0 the cell is empty).
    /// </summary>
    [ModApi]
    public static void ConsumeResourceAt(this MapSystem map, MapPos cell, int type)
    {
        var r = map.ResourceAt(cell);
        if (r.Type == -1 || r.Type != type) return;
        var slot = map.World.Rules.Slot<IResourceConsumeRule>();
        if (slot.IsBase)
        {
            if (r.Amount == Unlimited) return;
            Set(map, cell, OriginalConsume(r));
            return;
        }
        var after = slot.Top.After(new ResourceConsumeQuery(cell, r));
        bool empty = after.Amount == 0 && after.Type == -1;
        if (!empty && (after.Type == -1 || after.Amount != Unlimited && (after.Amount < 1 || after.Amount > Cap)))
            throw new InvalidOperationException($"map.resourceConsume answered {after} for cell {cell}: empty is {{0, -1}}, else an amount of 1..{Cap} or {Unlimited} with a type");
        if (after != r) Set(map, cell, after);
    }

    /// <summary>
    /// The original's consume of one unit (S 00674650, <see cref="CoreGameResourceConsume"/>): an unlimited cell unchanged;
    /// one unit less while the amount is positive (capped at <see cref="Cap"/>); at 0 the cell is empty.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static CellResource OriginalConsume(CellResource r)
    {
        if (r.Amount == Unlimited) return r;
        int amount = r.Amount > 0 ? Math.Min(Cap, r.Amount - 1) : r.Amount;
        return new CellResource(amount, amount == 0 ? -1 : r.Type);
    }

    /// <summary>
    /// <c>MapModifier::ConsumeAnyResourceAtCell</c> S 00674e70 (a mine's or a fisher's linked cell): one unit of the cell's own
    /// type; true when some remains afterwards or the cell is unlimited, false when it was or became empty. A mine whose
    /// call returns false delivers nothing, so it gets <c>min(n, 8) − 1</c> products from a cell of amount <c>n</c>
    /// (map-resources.md §3.8).
    /// </summary>
    [ModApi]
    public static bool ConsumeAnyResourceAt(this MapSystem map, MapPos cell)
    {
        var r = map.ResourceAt(cell);
        if (r.Type == -1) return false;
        map.ConsumeResourceAt(cell, r.Type);
        var after = map.ResourceAt(cell);
        return after.Amount == Unlimited || after.Amount != 0;
    }

    /// <summary>
    /// The fisher's search of <c>NMovie::LookForFishing::Start</c> S 0077f670 (<c>FishingSpotSearch</c>, map-resources.md §3.8
    /// "Fish", read 2026-10-16): the shore cells of <see cref="SearchShore"/> from <paramref name="start"/> (the cell north-east of
    /// the hut's anchor) within <paramref name="radius"/>, every one with a cell of a good that lies on water
    /// (<see cref="GoodRulesDef.GroundResourceOnWater"/>, the original's literal <c>fish</c>) within <paramref name="fishingDistance"/>
    /// collected in visiting order (<c>CollectCell</c> S 00780300, which never stops the search).
    /// </summary>
    public static void FindFishingSpots(this MapSystem map, MapPos start, int radius, int fishingDistance, List<MapPos> into) =>
        map.SearchShore(start, radius, cell =>
        {
            // NMap::Resources::CountCellsOfTypeInRadius: the cells of the spiral of the fishing distance that hold fish
            foreach (var n in HexGrid.SpiralWalk(cell, fishingDistance))
                if (map.InMap(n) && map.ResourceAt(n).Type is var t and not -1 && OnWater(map, t))
                {
                    into.Add(cell);
                    break;
                }
            return false;
        });

    /// <summary>
    /// The flood fill of the fisher's search (<c>NMovie::LookForFishing::Start</c> S 0077f670) without its fish test:
    /// breadth-first from <paramref name="start"/> over walkable cells within <paramref name="radius"/> of it
    /// (<c>IsCellInRange</c> S 007802c0, the start cell tested like any other); every shore cell (0x8) it enters goes to
    /// <paramref name="visit"/> in visiting order, which stops the search by returning true. Whether it was stopped.
    /// Visiting order is the walk's: a cell fewer steps away comes first.
    /// </summary>
    public static bool SearchShore(this MapSystem map, MapPos start, int radius, Func<MapPos, bool> visit) =>
        map.World.System<ResourceSystem>().Flood.Run(MapGrid.Of(start), new ShoreSearch(map, start, radius, visit));

    /// <summary>
    /// The first shore cell <see cref="SearchShore"/> enters, the nearest over walkable ground (a placement rule's site, a
    /// worker's way to the water); <see cref="MapPos.None"/> when none lies within <paramref name="radius"/>.
    /// </summary>
    public static MapPos NearestShoreCell(this MapSystem map, MapPos start, int radius)
    {
        var found = MapPos.None;
        map.SearchShore(start, radius, cell =>
        {
            found = cell;
            return true;
        });
        return found;
    }

    sealed class ShoreSearch(MapSystem map, MapPos centre, int radius, Func<MapPos, bool> visit) : Map.Kernels.IFloodFillPredicate
    {
        public bool CanExpand(Map.Kernels.GridCell from, Map.Kernels.GridCell to) =>
            map.Grid.IsWalkable(to) && HexGrid.Distance(MapGrid.Of(to), centre) <= radius;

        public bool Visit(Map.Kernels.GridCell c)
        {
            var cell = MapGrid.Of(c);
            return map.HasBits(cell, GridBits.Shore) && visit(cell);
        }
    }

    /// <summary>
    /// <c>MapModifier::ConsumeResourceNear</c> S 006746c0: the first in-map cell of the spiral of <c>radius</c> that holds the
    /// type loses one unit; whether one was found.
    /// </summary>
    public static bool ConsumeResourceNear(this MapSystem map, MapPos center, int radius, int type)
    {
        foreach (var c in HexGrid.SpiralWalk(center, radius))
            if (map.InMap(c) && map.ResourceAt(c).Type == type)
            {
                map.ConsumeResourceAt(c, type);
                return true;
            }
        return false;
    }

    /// <summary>
    /// <c>Resources_FindNearestMapResourceCell</c> S 00540660 with <c>MapResourceCellSearch</c> (S 0053f940, S 00542970,
    /// S 00542d50): breadth-first from <c>start</c> over the cells within <c>radius</c> (hex distance only, not walkability);
    /// the first cell whose resource type is <c>type</c> (the mining good of the wanted product), or none.
    /// </summary>
    [ModApi]
    public static MapPos FindNearestResourceCell(this MapSystem map, MapPos start, int type, int radius)
    {
        var search = new NearestResourceCell(map, start, type, radius);
        return map.World.System<ResourceSystem>().Flood.Run(MapGrid.Of(start), search) ? search.Found : MapPos.None;
    }

    sealed class NearestResourceCell(MapSystem map, MapPos centre, int type, int radius) : Map.Kernels.IFloodFillPredicate
    {
        public MapPos Found { get; private set; } = MapPos.None;

        public bool CanExpand(Map.Kernels.GridCell from, Map.Kernels.GridCell to) => HexGrid.Distance(MapGrid.Of(to), centre) <= radius;

        public bool Visit(Map.Kernels.GridCell c)
        {
            var cell = MapGrid.Of(c);
            if (!map.InMap(cell) || map.ResourceAt(cell).Type != type) return false;
            Found = cell;
            return true;
        }
    }

    static void Set(MapSystem map, MapPos cell, CellResource r) => map.ChangeResource(cell, r);
}
