using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Streets;

/// <summary>
/// <c>NAI::StreetOptimizer</c> (<c>Store</c> S 005a43f0; ai-player.md §3.7): every 67 ticks, with the profile's
/// <c>streetOptimizing</c> (+0x2c), one street of the player gets a flag on its first cell that can take one.
/// </summary>
public sealed class StreetOptimizer
{
    readonly AiPlayer player;

    internal StreetOptimizer(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x0c: the cursor into the player's street list (u32).
    /// </summary>
    public uint StreetCursor { get; private set; }

    /// <summary>
    /// <c>StreetOptimizer::Activate</c> S 005a43e0.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        StreetCursor = 0;
        Active = true;
    }

    /// <summary>
    /// <c>StreetOptimizer::Update</c> S 005a4550 (read 2026-10-16): with the profile switch and at least one street, the cursor
    /// wraps to 0 at the end of the player's street list (the street net's list, creation order); unless the street at the
    /// cursor is a water (2) or sea (3) street, <c>TryPlaceFlagOnStreet</c> S 005a44b0 places a flag (<c>Logic_PlaceFlag</c>,
    /// which splits the street) on the first cell of its path, in path order, where <c>CanPlaceFlagAt</c> holds; the cursor
    /// moves on. [deviation: crash] S 005a4550: the original reads the profile unguarded; without one the switch counts as on
    /// (the profile default).
    /// </summary>
    public void Update()
    {
        if (!(player.Profile?.StreetOptimizing ?? true)) return;
        var net = player.World.System<StreetNetSystem>();
        int owner = player.GamePlayer.Index;
        var streets = net.Streets(owner);
        if (streets.Count == 0) return;
        if ((uint)streets.Count <= StreetCursor) StreetCursor = 0;
        var street = streets[(int)StreetCursor];
        if (street.StreetKind is { OnWater: false, IsRoute: false })
        {
            var q = player.Map.Query;
            // over the live path: the loop ends at the flag it places
            var cells = street.Path;
            for (int i = 0; i < cells.Count; i++)
                if (q.CanPlaceFlagAt(cells[i], owner, false))
                {
                    net.LogicPlaceFlag(owner, cells[i]);
                    break;
                }
        }
        StreetCursor++;
    }

    /// <summary>
    /// <c>StreetOptimizer::Store</c> S 005a43f0: the tag <c>AI StreetOptimizer</c> v1, active, the cursor (u32).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI StreetOptimizer", 1);
        w.Bool(Active);
        w.UInt32(StreetCursor);
    }

    /// <summary>
    /// <c>StreetOptimizer::Load</c> S 005a4430: version 0 holds a 64-bit value instead (read and dropped, cursor 0).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("AI StreetOptimizer", 0, 1);
        Active = r.Bool();
        if (v >= 1) StreetCursor = r.UInt32();
        else
        {
            r.Int64();
            StreetCursor = 0;
        }
    }
}

/// <summary>
/// <c>NAI::StreetRouteOptimizer</c> (<c>Store</c> S 005a4680; ai-player.md §3.7): every 37 ticks, with the profile's
/// <c>routeOptimizing</c> (+0x2d), one step of shortening the road routes between an own building and its partners (depots,
/// suppliers, consumers): a new street from a flag near the current route to a route flag, when it saves more than 2 of
/// the route's cost.
/// </summary>
public sealed class StreetRouteOptimizer
{
    readonly AiPlayer player;
    readonly List<MapPos> path = new();

    internal StreetRouteOptimizer(AiPlayer player) => this.player = player;

    ComputerPlayerSystem System => player.System;

    StreetNetSystem Net => player.World.System<StreetNetSystem>();

    public bool Active { get; private set; }

    /// <summary>
    /// +0x10: the key (64-bit Unique) of the building being worked on, −1 before the first.
    /// </summary>
    public long CurrentKey { get; private set; } = -1;

    /// <summary>
    /// +0x18: the cells of the flags tried near the current route position (or, in the map-path mode, the last flag found).
    /// </summary>
    public IReadOnlyList<MapPos> Path => path;

    /// <summary>
    /// +0x28 (u32): the partner of the building being worked on.
    /// </summary>
    public uint Stage { get; private set; }

    /// <summary>
    /// +0x2c: the index into the route's flags.
    /// </summary>
    public int PathIndex { get; private set; }

    /// <summary>
    /// +0x30 (u32).
    /// </summary>
    public uint FailCount { get; private set; }

    /// <summary>
    /// +0x34 (u32): the index into the map path of <see cref="OptimizeViaMapPath"/>.
    /// </summary>
    public uint AStarStep { get; private set; }

    /// <summary>
    /// <c>StreetRouteOptimizer::Activate</c> S 005a45e0.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        CurrentKey = -1;
        Stage = 0;
        PathIndex = 0;
        FailCount = 0;
        AStarStep = 0;
        Active = true;
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::Update</c> S 005a5730 (read 2026-10-16): with the profile switch, the first AI building whose key
    /// is not below the current one (the building map, ascending Unique): a consumer (§2.4) is skipped (its key adopted, then
    /// the next); the current key is processed (<see cref="ProcessEntry"/>) and, when that building is done, the next one
    /// follows; a higher key is adopted and processed on the next update. Past the end the key restarts at −1 and moves on.
    /// </summary>
    public void Update()
    {
        if (!(player.Profile?.RouteOptimizing ?? true)) return;
        AiBuilding? entry = null;
        foreach (var b in player.Buildings.Values)
            if (b.Id.Value >= CurrentKey)
            {
                entry = b;
                break;
            }
        if (entry is not null)
        {
            long key = entry.Id.Value;
            if (entry.IsConsumer)
            {
                CurrentKey = key;
                AdvanceToNextEntry();
                return;
            }
            if (key == CurrentKey)
            {
                if (!ProcessEntry(entry)) return;
                AdvanceToNextEntry();
                return;
            }
            if (key > CurrentKey)
            {
                CurrentKey = key;
                return;
            }
        }
        CurrentKey = -1;
        AdvanceToNextEntry();
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::AdvanceToNextEntry</c> S 005a47e0: the key + 1 (64-bit), the path state and the stage cleared.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void AdvanceToNextEntry()
    {
        CurrentKey++;
        path.Clear();
        Stage = 0;
        PathIndex = 0;
        FailCount = 0;
        AStarStep = 0;
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::AdvancePathIndex</c> S 005a4790: the tried flags cleared, no failures, the next route index.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void AdvancePathIndex()
    {
        FailCount = 0;
        path.Clear();
        PathIndex++;
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::ProcessEntry</c> S 005a52c0 (read 2026-10-16): the partner of the stage, then
    /// <see cref="OptimizeRouteBetween"/>; true when the building has no partner left. Partners:
    /// <list type="bullet">
    /// <item>a construction site (either remaining construction float above 0), stage 0 only: for the input goods of the tribe's
    /// construction good (+0xb4), in list order, the nearest finished depot connected by road (goods net) to the site's flag
    /// that holds the good (<c>FindNearestConnectedWithGood</c>, good flags ignored), the first good that has one;</item>
    /// <item>a depot (flag +0x41): the first depot of an AI cell around its own (x −1..+1 outer, y −1..+1 inner, its own cell
    /// excluded); the candidates are numbered 0, 1, 2, 4, 5, 6, 8, 9, 10 (the numbering skips one after each column) and the
    /// first with a number at or above the stage becomes the partner and sets the stage to its number;</item>
    /// <item>any other building: stage 0 the nearest finished depot connected by road (goods net) to its flag (none: stage 1);
    /// stage 1 the nearest reachable own finished depot at any distance (<c>FindNearestReachable</c> mode 1, goods net; none:
    /// stage 2); from stage 2 on one per stage, numbered from 2: the building of the production linked to each of its needs
    /// (suppliers), then the building of the need served by each of its productions (consumers).</item>
    /// </list>
    /// A finished pair raises the stage and clears the path state (the tried flags, index, failures, map step).
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    bool ProcessEntry(AiBuilding entry)
    {
        // [deviation: crash] S 005a52c0: the original dereferences the building unguarded; a mirror always has one while it is
        // in the map
        if (entry.Village is not { } building) return true;
        var village = player.Village;
        Building? partner = null;
        if (building.Construction.IsUnderConstruction)
        {
            if (Stage != 0) return true;
            var inputs = player.Tribe is { } tribe ? player.System.TribeData(tribe).ConstructionInputs : Array.Empty<int>();
            if (inputs.Count < 1) return true;
            if (Net.FlagById(building.EntranceFlag) is not { } siteFlag) return true;
            for (int i = 0; i < inputs.Count && partner is null; i++)
                partner = FindNearestConnectedWithGood(siteFlag, inputs[i]);
        }
        else if (!entry.IsDepot)
        {
            var flag = Net.FlagById(building.EntranceFlag);
            if (Stage == 0)
            {
                partner = flag is null ? null : village.FindNearestConnected(village.DepotBuildings, flag, 0);
                if (partner is null) Stage = 1;
            }
            if (Stage == 1)
            {
                partner = FindNearestReachableDepot(building.Cell);
                if (partner is null) Stage = 2;
            }
            if (Stage > 1)
            {
                uint index = 2;
                bool matched = false;
                foreach (var need in entry.Needs)
                {
                    if (need.Production?.Building is not { } supplier) continue;
                    if (index == Stage)
                    {
                        partner = supplier.Village;
                        matched = true;
                        break;
                    }
                    index++;
                }
                if (!matched || partner is null)
                {
                    matched = false;
                    foreach (var production in entry.Productions)
                    {
                        if (production.ServedNeed?.Building is not { } consumer) continue;
                        if (index == Stage)
                        {
                            partner = consumer.Village;
                            matched = true;
                            break;
                        }
                        index++;
                    }
                    if (!matched) return true;
                }
            }
        }
        else
        {
            // [deviation: crash] S 005a52c0: the original reads the building's cell unguarded
            if (entry.Cell is not { } cell) return true;
            uint index = 0;
            for (int dx = -1; dx < 2 && partner is null; dx++)
            {
                for (int dy = -1; dy < 2 && partner is null; dy++)
                {
                    if (Stage <= index && player.Cells.At(new GridPos(cell.Pos.X + dx, cell.Pos.Y + dy)) is { } n && n.Id != cell.Id && n.Depots.Count != 0)
                    {
                        Stage = index;
                        partner = n.Depots[0].Village;
                    }
                    index++;
                }
                index++;
            }
        }
        if (partner is null) return true;
        if (OptimizeRouteBetween(building, partner))
        {
            Stage++;
            path.Clear();
            PathIndex = 0;
            FailCount = 0;
            AStarStep = 0;
        }
        return false;
    }

    /// <summary>
    /// <c>BuildingList_FindNearestConnectedWithGood(depots, player, flag cell, good, kind 0, none, ignoreGoodFlags)</c>
    /// S 00557da0 through S 005581f0: of the village's depots in list order, finished, whose entrance flag is in the goods net
    /// of <paramref name="from"/> and whose output stock holds the good, the lowest path cost; the first on a tie.
    /// </summary>
    public Building? FindNearestConnectedWithGood(Flag from, int good)
    {
        var village = player.Village;
        var entry = player.Data.GoodEntry(good);
        Building? best = null;
        int bestCost = -1;
        foreach (var b in village.DepotBuildings)
        {
            if (!b.Finished || Net.FlagById(b.EntranceFlag) is not { } to || to.NetContinent(0) != from.NetContinent(0)) continue;
            if (good != -1 && (entry is null || !b.OutputStock.HasGood(entry))) continue;
            int cost = Net.GetFlagPathCost(from, to, 0);
            if (cost < bestCost || bestCost == -1) (best, bestCost) = (b, cost);
        }
        return best;
    }

    /// <summary>
    /// <c>BuildingList_FindNearestReachable(depots, player, pos, −2, mode 1, kind 0)</c> S 00557fe0 through S 005586d0: of the
    /// player's finished depots in list order whose continent is connected to the position's for the player (the navy's
    /// <c>Navy_AreContinentsConnectedForPlayer</c>) or whose flag's goods net stands on the position's continent, the nearest
    /// by hex distance, the first on a tie.
    /// </summary>
    public Building? FindNearestReachableDepot(MapPos pos)
    {
        var map = player.Map;
        if (!map.InMap(pos)) return null;
        int owner = player.GamePlayer.Index;
        int continent = map.ContinentAt(pos);
        player.World.TryGetSystem<NavySystem>(out var navy);
        Building? best = null;
        int bestDistance = -1;
        foreach (var b in player.Village.DepotBuildings)
        {
            if (b.Owner != owner || !b.Finished || !map.InMap(b.Cell)) continue;
            int other = map.ContinentAt(b.Cell);
            bool connected = navy?.AreContinentsConnectedForPlayer(owner, continent, other) ?? continent == other;
            if (!connected && !(Net.FlagById(b.EntranceFlag) is { } flag && Net.NetContinents.Contains(continent, flag.NetContinent(0)))) continue;
            int d = HexGrid.Distance(b.Cell, pos);
            if (d < bestDistance || bestDistance == -1) (best, bestDistance) = (b, d);
        }
        return best;
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::OptimizeRouteBetween(a, b)</c> S 005a4f30 (read 2026-10-16); true when the pair is done. Flags
    /// of the two buildings not in one goods net: done. <c>oldCost</c> = the goods-net path cost between them; above 4 · their
    /// hex distance: <see cref="OptimizeViaMapPath"/>. Otherwise the route's flags (a goods-net search from b's flag to a's,
    /// no carrier penalty; a's flag first), cut to <see cref="PathIndex"/> + 2 flags; when the index is below the route's flag
    /// count − 1: the tried flags appended, the flag at the index is the route cell, and an own flag near it
    /// (<see cref="FindFlagNear"/>, excluding the cut route and the tried flags) is tried: none moves to the next index; found,
    /// it joins the tried flags and, when it is in b's goods net, a plan from it to the route cell
    /// (<see cref="AiStreetPlan.PlanPath"/>, bound to the route flag) whose travel cost
    /// (<see cref="AiStreetPlan.PathTravelCost"/>) plus the path costs near flag → b's flag and route flag → a's flag is
    /// below <c>oldCost − 2</c> is built (<see cref="ComputerPlayerSystem.BuildStreetTo"/>): done; otherwise a failure, and
    /// more than 2 move to the next index. An index past the route: done.
    /// </summary>
    public bool OptimizeRouteBetween(Building a, Building b)
    {
        var net = Net;
        if (net.FlagById(a.EntranceFlag) is not { } target || net.FlagById(b.EntranceFlag) is not { } start) return true;
        if (target.NetContinent(0) != start.NetContinent(0)) return true;
        int oldCost = net.GetFlagPathCost(target, start, 0);
        if (HexGrid.Distance(target.Cell, start.Cell) * 4 < oldCost) return OptimizeViaMapPath(target, start);
        var finder = System.FlagPathFinder;
        if (!finder.Search(start, target, 0, false)) return true;
        var route = finder.CollectPath().Select(f => f.Cell).ToList();
        int count = route.Count;
        for (int k = count - PathIndex - 2; k > 0; k--)
            if (route.Count != 0) route.RemoveAt(route.Count - 1);
        if (PathIndex >= count - 1) return true;
        route.AddRange(path);
        var cell = route[PathIndex];
        if (FindFlagNear(cell, route) is not { } near)
        {
            AdvancePathIndex();
            return false;
        }
        path.Add(near.Cell);
        if (near.NetContinent(0) != start.NetContinent(0)) return false;
        var routeFlag = net.FlagAt(cell);
        var plan = new AiStreetPlan(System, routeFlag);
        plan.PlanPath(near.Cell, cell, false);
        if (plan.Valid && routeFlag is not null)
        {
            int length = plan.PathTravelCost();
            int c1 = net.GetFlagPathCost(near, start, 0);
            int c2 = net.GetFlagPathCost(routeFlag, target, 0);
            if (c1 + length + c2 < oldCost - 2)
            {
                System.BuildStreetTo(near, cell, StreetType.Land);
                return true;
            }
        }
        FailCount++;
        if (FailCount > 2) AdvancePathIndex();
        return false;
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::OptimizeViaMapPath(a, b)</c> S 005a4cc0 [known; <c>map-&gt;pAStar</c> is the base
    /// <c>NMap::AStar</c> (S 00672180), so the cost is <c>GetStepCost</c> S 00676840]: the map's
    /// walking search between the two flags (<c>FindPath(a, b, 0)</c>, <c>BuildPath(randomize = false)</c>: no draw); no path,
    /// or the map step past the path's end: done. Otherwise an own flag near the path cell at <see cref="AStarStep"/>
    /// (<see cref="FindFlagNear"/>, nothing excluded); when one is found and differs from the last one kept: if the last kept
    /// flag (any owner's flag on that cell) is more than 4 · their hex distance away by the goods net, a street from the new
    /// flag to it is built (<see cref="ComputerPlayerSystem.BuildStreetTo"/>): done; else the kept flag is replaced by the new
    /// one. The map step moves on.
    /// </summary>
    public bool OptimizeViaMapPath(Flag from, Flag to)
    {
        var map = player.Map;
        var search = System.MapSearch;
        var cost = new FreeWalkStepCost(map.Grid, map.Grid);
        if (search.FindPath(MapGrid.Of(from.Cell), MapGrid.Of(to.Cell), cost, 0) != AStarState.Found) return true;
        var cells = new List<GridCell>();
        search.BuildPath(cells, false, player.World.Random);
        if (AStarStep >= (uint)cells.Count) return true;
        var near = FindFlagNear(MapGrid.Of(cells[(int)AStarStep]), Array.Empty<MapPos>());
        if (near is not null)
        {
            if (path.Count != 0)
            {
                var back = path[^1];
                if (back == near.Cell)
                {
                    AStarStep++;
                    return false;
                }
                if (Net.FlagAt(back) is { } kept)
                {
                    int roadCost = Net.GetFlagPathCost(kept, near, 0);
                    if (HexGrid.Distance(back, near.Cell) * 4 < roadCost)
                    {
                        System.BuildStreetTo(near, back, StreetType.Land);
                        return true;
                    }
                }
                path.Clear();
            }
            path.Add(near.Cell);
        }
        AStarStep++;
        return false;
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::FindFlagNear(pos, excluded)</c> S 005a4b60: the flood fill of <see cref="AiFlagSearch"/> from the
    /// cell, without shallow water, for the nearest own flag whose cell is not excluded. Its source continent is a local
    /// Unique that the search structure overlays (the deque's map pointer lands in its high dword), so the continent test can
    /// match no flag and is left out here [known: S 0053f080 writes +0xc of the overlay].
    /// </summary>
    public Flag? FindFlagNear(MapPos pos, IReadOnlyList<MapPos> excluded)
    {
        var query = System.FlagSearch(pos, player.GamePlayer.Index, excluded, EntityId.None, false, player.Limits.FlagSearchRadius);
        return System.FindStreetFlag(query);
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::Store</c> S 005a4680: the tag <c>AI StreetRouteOptimizer</c> v1; active; the key (one 64-bit
    /// write); the cells; the stage (u32); the path index; the failures (u32); the map-path step (u32).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI StreetRouteOptimizer", 1);
        w.Bool(Active);
        w.Int64(CurrentKey);
        w.Cells(path);
        w.UInt32(Stage);
        w.Int32(PathIndex);
        w.UInt32(FailCount);
        w.UInt32(AStarStep);
    }

    /// <summary>
    /// <c>StreetRouteOptimizer::Load</c> S 005a4eb0: the map-path step only from version 1 (else 0).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("AI StreetRouteOptimizer", 0, 1);
        Active = r.Bool();
        CurrentKey = r.Int64();
        path.Clear();
        path.AddRange(r.Cells());
        Stage = r.UInt32();
        PathIndex = r.Int32();
        FailCount = r.UInt32();
        AStarStep = v >= 1 ? r.UInt32() : 0;
    }
}
