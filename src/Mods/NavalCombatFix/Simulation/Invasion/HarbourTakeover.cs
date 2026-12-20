using Core.Game;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Invasion;

/// <summary>
/// A set of cells given to one player, and what they held before (<c>takeover.cpp</c> <c>Claim</c>): every cell lies within
/// <see cref="Radius"/> of <see cref="Centre"/>.
/// </summary>
internal sealed class Claim(MapPos centre)
{
    readonly HashSet<MapPos> set = new();

    /// <summary>The cell the radius is measured from (the harbour).</summary>
    public MapPos Centre { get; } = centre;

    /// <summary>The cells, in the order they were added.</summary>
    public List<MapPos> Cells { get; } = new();

    /// <summary>Each cell's owner before the last <see cref="HarbourTakeover.Write"/>.</summary>
    public List<int> Before { get; } = new();

    /// <summary>The largest hex distance of a cell from <see cref="Centre"/>.</summary>
    public int Radius { get; private set; }

    /// <summary>
    /// <c>takeover.cpp</c> <c>add</c>: an in-map cell not yet in the claim.
    /// </summary>
    public void Add(MapSystem map, MapPos c)
    {
        if (!map.InMap(c) || !set.Add(c)) return;
        Cells.Add(c);
        Radius = Math.Max(Radius, HexGrid.Distance(Centre, c));
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>add_with_ring</c>: the cell and its 6 neighbours (a street cell that is not a border cell).
    /// </summary>
    public void AddWithRing(MapSystem map, MapPos c)
    {
        Add(map, c);
        for (int dir = 0; dir < 6; dir++) Add(map, HexGrid.Step(c, dir));
    }
}

/// <summary>
/// The founding at one harbour, as <c>takeover.cpp</c> <c>Colony</c> reads it: the harbour, the colonist, the expedition
/// building and its size mask, <see cref="SearchRadius"/> (<c>territoryRange − 1</c>, the rings of
/// <c>Expedition::FindBuildingPosition</c> S 005b7e50) and the harbour's landmass.
/// </summary>
internal sealed record Colony(Harbour Harbour, int Player, BuildingDef Type, int SearchRadius, int Landmass);

/// <summary>
/// A position for the colony and the land it needs (<c>takeover.cpp</c> <c>Plan</c>): the enemy territory buildings within 4
/// cells of the position to destroy first, for the harbour and the colonist it was made for.
/// </summary>
internal sealed record TakeoverPlan(EntityId Harbour, int Player, MapPos Position, Claim Land, IReadOnlyList<Building> Blockers);

/// <summary>
/// The harbour takeover (<c>takeover.cpp</c>, <c>HarborMustHaveGarrison</c>; sadk-resurrected docs/navy-and-military.md §7):
/// whether an enemy harbour is guarded, where a colony goes when the colonist takes the land it needs, and the steps that take
/// it (the claim, the blockers' destruction, the harbour freed). The founding itself stays the game's
/// (<see cref="InvasionExpedition"/> runs it with the plan).
/// <para>
/// The tests write the territory grid and refresh the border bits around what they wrote, then restore both. The original
/// also recomputes the construction map each time (<c>MapModifier::RecomputeConstructionMapRadius</c>); the remake's
/// placement test (<c>GameQuery.CanPlaceBuildingAt</c>) reads the territory grid and the border bits, not the construction
/// flags, so the tests leave them alone, and the real claim invalidates them through
/// <see cref="MapSystem.OnTerritoryChangedAt"/>.
/// </para>
/// </summary>
internal sealed class HarbourTakeover
{
    /// <summary><c>kKeepClearOfTerritory</c>: the size bit that keeps a building 4 cells from any territory building.</summary>
    const int KeepClearOfTerritory = 0x40;

    /// <summary><c>kKeepClearRadius</c>.</summary>
    const int KeepClearRadius = 4;

    // the headquarters message's one empty argument (a read-only list: no post can change it)
    static readonly IReadOnlyList<string> EmptyArgument = [""];

    readonly World world;
    readonly MapSystem map;
    readonly PlayerTable players;
    readonly VillageSystem? village;
    readonly StreetNetSystem? net;
    AStar? search;
    StreetSearch? costs;

    public HarbourTakeover(World world)
    {
        this.world = world;
        map = world.System<MapSystem>();
        players = world.System<PlayerTable>();
        village = world.TryGetSystem<VillageSystem>(out var v) ? v : null;
        net = world.TryGetSystem<StreetNetSystem>(out var n) ? n : null;
    }

    // ── Garrison ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>takeover.cpp</c> <c>harbor_open_to</c>: with <paramref name="harborMustHaveGarrison"/>, a harbour of another
    /// player who is the colonist's enemy (<c>Player::IsEnemyOf</c>) and that no military building guards
    /// (<see cref="Garrisoned"/>).
    /// </summary>
    public bool OpenTo(Harbour? h, int player, bool harborMustHaveGarrison) =>
        harborMustHaveGarrison && h is not null && h.Owner != -1 && h.Owner != player && Enemies(h.Owner, player) && !Garrisoned(h);

    /// <summary>
    /// <c>takeover.cpp</c> <c>garrisoned</c>: from the harbour's flag (its owner's flag on the harbour cell,
    /// <c>NNet::System::FindFlagAt</c>), a walk over the flag links (<c>NNet_CollectConnectedFlags</c> S 00666250's way, which
    /// the network ids cannot give: both kinds count sea streets) that skips sea streets reaches the entrance flag of a
    /// territory building of the harbour's owner that is finished (both construction remainders at 0, as
    /// <c>BuildingList_FindNearestConnected</c> S 00557ef0 tests) and whose territory range
    /// (<c>NVillage::Military::GetTerritoryRange</c> S 0055fca0, <see cref="Building.TerritoryRange"/>) reaches the harbour.
    /// The garrison may be empty.
    /// </summary>
    public bool Garrisoned(Harbour h)
    {
        if (h.Owner == -1 || net is null || net.FindFlagAt(h.Owner, h.Cell) is not { } start) return false;
        var guards = new HashSet<EntityId>();
        if (village is not null)
            foreach (var b in village.TerritoryBuildings)
                if (b.Owner == h.Owner && b.Finished && HexGrid.Distance(h.Cell, b.Cell) <= b.TerritoryRange
                    && net.FlagById(b.EntranceFlag) is { } f)
                    guards.Add(f.Id);
        // the answer is whether a guard is reached, so the walk's order does not matter
        var seen = new HashSet<EntityId> { start.Id };
        var todo = new Stack<Flag>();
        todo.Push(start);
        while (todo.Count > 0)
        {
            var flag = todo.Pop();
            if (guards.Contains(flag.Id)) return true;
            foreach (var link in flag.Links)
            {
                if (link.Street is null || link.Street.StreetType == StreetType.Sea) continue;
                if (link.Other is { } next && seen.Add(next.Id)) todo.Push(next);
            }
        }
        return false;
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>enemies</c>: <c>Player::IsEnemyOf</c>; an index outside the slots is nobody's enemy.
    /// </summary>
    bool Enemies(int a, int b) => PlayerTable.IsSlot(a) && PlayerTable.IsSlot(b) && players[a].IsEnemyOf(players[b]);

    // ── The territory grid ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>takeover.cpp</c> <c>write</c>: each cell's owner recorded in <see cref="Claim.Before"/>, then set to the player.
    /// </summary>
    public void Write(Claim claim, int player)
    {
        claim.Before.Clear();
        foreach (var c in claim.Cells)
        {
            claim.Before.Add(map.TerritoryAt(c));
            map.SetTerritory(c, player);
        }
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>restore</c>: each cell's owner from before, then <see cref="Refresh"/>.
    /// </summary>
    void Restore(Claim claim)
    {
        for (int i = 0; i < claim.Cells.Count; i++) map.SetTerritory(claim.Cells[i], claim.Before[i]);
        Refresh(claim);
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>refresh</c>: the border bits around the claim (<c>MapCellUpdater::RefreshTerritoryBorderBits</c>
    /// S 0067b910, the half-open square <c>centre ± (radius + 2)</c> with the upper bounds one further).
    /// </summary>
    void Refresh(Claim claim)
    {
        int r = claim.Radius + 2;
        map.RefreshTerritoryBorderBits(claim.Centre.X - r, claim.Centre.Y - r, claim.Centre.X + r + 1, claim.Centre.Y + r + 1);
    }

    // ── The founding's tests, as the game runs them ───────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>takeover.cpp</c> <c>territory_buildings_near</c>: the buildings <c>HasNoTerritoryBuildingWithinRadius4</c>
    /// S 0052dc30 finds around the position: the building anchored on each in-map cell within 4 cells (y-major over the square
    /// of ±5, <c>FindBuildingAtOrNearest</c> radius 0) whose type gives territory, construction sites included, each once.
    /// </summary>
    List<Building> TerritoryBuildingsNear(MapPos pos)
    {
        var found = new List<Building>();
        for (int y = pos.Y - KeepClearRadius - 1; y <= pos.Y + KeepClearRadius + 1; y++)
            for (int x = pos.X - KeepClearRadius - 1; x <= pos.X + KeepClearRadius + 1; x++)
            {
                var cell = new MapPos(x, y);
                if (!map.InMap(cell) || HexGrid.Distance(pos, cell) > KeepClearRadius) continue;
                var id = map.ObjectAt(cell, EntityKind.Building);
                if (!id.IsValid || village?.ById(id) is not { } b) continue;
                if (b.Definition.Military.TerritoryRange > 0 && !found.Contains(b)) found.Add(b);
            }
        return found;
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>placement_ok</c>: the expedition's placement test at the position (its arguments:
    /// <c>GameQuery::CanPlaceBuildingTypeAt</c> for nobody with the colonist as the alternative owner, borders allowed). With
    /// <paramref name="blockers"/>, a position the test refuses only because of territory buildings within 4 cells also passes
    /// when every one of them is the colonist's enemy; they are returned in it. "Only because of": the same test with the size
    /// bit 0x40 cleared (<c>CanPlaceBuildingAt</c> S 0052fbe0: the only bit that brings in the 4-cell rule), unless that leaves
    /// 8 or 0x10, sizes the test compares for equality. The type's placement rules (<see cref="PlacementRules"/>, none in the
    /// original) hold in both tests.
    /// </summary>
    bool PlacementOk(Colony c, MapPos pos, List<Building>? blockers)
    {
        var query = map.Query;
        if (query.CanPlaceBuildingTypeAt(c.Type, pos, -1, false, c.Player, true)) return true;
        int size = c.Type.Size & ~KeepClearOfTerritory;
        if (blockers is null || (c.Type.Size & KeepClearOfTerritory) == 0 || size == 8 || size == 0x10) return false;
        if (!query.CanPlaceBuildingAt(size, pos, -1, false, c.Player, true) || !PlacementRules.Allow(world, c.Type, pos, -1)) return false;
        var nearby = TerritoryBuildingsNear(pos);
        foreach (var b in nearby)
            if (!Enemies(b.Owner, c.Player)) return false;
        blockers.Clear();
        blockers.AddRange(nearby);
        return blockers.Count > 0;
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>street_path</c>: the game's street search from the harbour cell to the colony's entrance flag
    /// (<c>StreetPlanner::ExtendTo</c> S 00663bf0: <c>NMap::AStar::FindPath</c> and <c>BuildPath</c> with
    /// <c>AStarStreet</c>'s costs for a land street of the colonist, the path so far the start, no street that may be
    /// crossed). The original borrows the navy planner's search object and restores its fields; this one has its own.
    /// <paramref name="path"/> gets the cells, both ends included.
    /// </summary>
    bool StreetPath(Colony c, MapPos to, List<MapPos> path)
    {
        path.Clear();
        if (net is null) return false;
        search ??= new AStar(map.Grid);
        costs ??= new StreetSearch(net);
        var from = c.Harbour.Cell;
        costs.SetFrom(c.Player, StreetType.Land, new[] { from }, EntityId.None);
        bool found = search.FindPath(MapGrid.Of(from), MapGrid.Of(to), costs, 0) == AStarState.Found;
        if (found)
        {
            var cells = new List<GridCell>();
            // not randomised: no draw from the world's generator
            search.BuildPath(cells, false, world.Random);
            foreach (var g in cells) path.Add(MapGrid.Of(g));
            path.Add(from);
            path.Add(to);
        }
        costs.Clear();
        return found;
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>needed_land</c>: the building's footprint (<c>FootprintIter</c> S 0055abf0 / 0055ac80,
    /// <see cref="PlacementClassSet.Footprint"/>), then every cell of the street path with its 6 neighbours (the entrance flag and the
    /// harbour cell included), around the harbour.
    /// </summary>
    Claim NeededLand(Colony c, MapPos pos, List<MapPos> path)
    {
        var claim = new Claim(c.Harbour.Cell);
        foreach (var cell in map.PlacementClasses.Footprint(pos, c.Type.Size)) claim.Add(map, cell);
        foreach (var cell in path) claim.AddWithRing(map, cell);
        return claim;
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>for_each_candidate</c>: <c>FindBuildingPosition</c>'s candidates in its order (each ring r of
    /// 1 .. <see cref="Colony.SearchRadius"/> starts r steps in direction 4 from the harbour and is walked step-then-test, r
    /// steps per direction 0..5), those on the harbour's landmass whose entrance (one step in direction 1) is more than one
    /// cell from the harbour.
    /// </summary>
    IEnumerable<MapPos> Candidates(Colony c)
    {
        var h = c.Harbour.Cell;
        var start = h;
        for (int ring = 1; ring <= c.SearchRadius; ring++)
        {
            start = HexGrid.Step(start, 4);
            var pos = start;
            for (int dir = 0; dir < 6; dir++)
                for (int s = 0; s < ring; s++)
                {
                    pos = HexGrid.Step(pos, dir);
                    if (map.InMap(pos) && map.ContinentAt(pos) == c.Landmass && HexGrid.Distance(HexGrid.Step(pos, 1), h) > 1)
                        yield return pos;
                }
        }
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>colony_of</c>: the founding of the colony building <paramref name="type"/> at the harbour for
    /// the player.
    /// </summary>
    public Colony ColonyOf(Harbour harbour, int player, BuildingDef type) =>
        new(harbour, player, type, type.Military.TerritoryRange - 1, map.InMap(harbour.Cell) ? map.ContinentAt(harbour.Cell) : -1);

    /// <summary>
    /// <c>takeover.cpp</c> <c>plan</c>: a position for the colony and the land it needs, or null. The colonist holds the
    /// search area (the cells within <c>SearchRadius + 2</c> of the harbour, y-major over the square of
    /// <c>± (SearchRadius + 3)</c>, so a path may go round the building) for a moment, and every candidate where the building
    /// may stand (<see cref="PlacementOk"/>, with <paramref name="destroy"/> also one blocked only by enemy territory
    /// buildings) and a street reaches its entrance (<see cref="StreetPath"/>) is noted; then the first of them that also works
    /// with exactly its own land (<see cref="NeededLand"/>) wins, as the game would take it.
    /// </summary>
    public TakeoverPlan? Plan(Colony c, bool destroy)
    {
        var centre = c.Harbour.Cell;
        int r = c.SearchRadius;
        var area = new Claim(centre);
        for (int y = centre.Y - r - 3; y <= centre.Y + r + 3; y++)
            for (int x = centre.X - r - 3; x <= centre.X + r + 3; x++)
            {
                var p = new MapPos(x, y);
                if (map.InMap(p) && HexGrid.Distance(centre, p) <= r + 2) area.Add(map, p);
            }
        var found = new List<(MapPos Position, List<MapPos> Path)>();
        var blockers = new List<Building>();
        Write(area, c.Player);
        Refresh(area);
        foreach (var pos in Candidates(c))
        {
            var path = new List<MapPos>();
            if (PlacementOk(c, pos, destroy ? blockers : null) && StreetPath(c, HexGrid.Step(pos, 1), path)) found.Add((pos, path));
        }
        Restore(area);
        foreach (var (pos, path) in found)
        {
            var land = NeededLand(c, pos, path);
            Write(land, c.Player);
            Refresh(land);
            var check = new List<MapPos>();
            blockers.Clear();
            bool ok = PlacementOk(c, pos, destroy ? blockers : null) && StreetPath(c, HexGrid.Step(pos, 1), check);
            Restore(land);
            if (ok) return new TakeoverPlan(c.Harbour.Id, c.Player, pos, land, blockers.ToArray());
        }
        return null;
    }

    // ── The takeover's steps ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>takeover.cpp</c> <c>claim</c>: the cells become the player's and the game's territory-change update runs
    /// (<c>MapModifier::OnTerritoryChangedAt</c> S 00673a50: border bits, construction map, foreign streets removed, buildings
    /// outside their land marked), then <see cref="Refresh"/>. Every player 0..7 who lost cells gets the game's
    /// <c>!Lost Territory.</c> at the harbour unless one is pending there (<c>TerritoryLostFlags::NotifyLostTerritory</c>
    /// S 006797f0, <see cref="MapSystem.NotifyLostTerritory"/>).
    /// </summary>
    public void Claim(Claim land, int player)
    {
        Write(land, player);
        map.OnTerritoryChangedAt(land.Centre, land.Radius);
        Refresh(land);
        Span<bool> lost = stackalloc bool[PlayerTable.SlotCount];
        foreach (int before in land.Before)
            if (PlayerTable.IsSlot(before) && before != player) lost[before] = true;
        map.NotifyLostTerritory(lost, true, land.Centre);
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>destroy</c>: an enemy territory building in the colony's way, removed the way the game removes a
    /// building that lost its hitpoints or its land (<c>NVillage::System::RemoveBuilding</c> S 00559db0 with spill, as
    /// <c>Hitpoints::OnChanged</c> S 0055b8b0 calls it): its soldiers and goods come out, its territory goes. A headquarters
    /// (a depot that gives territory, the castle) gets its owner <see cref="InvasionMessages.HeadquartersLost"/> first (the
    /// territory messages' kind, at the building, an empty argument).
    /// </summary>
    public void Destroy(Building b)
    {
        if (village is null) return;
        if (b.Definition.Depot && b.Definition.Military.TerritoryRange > 0)
            world.Emit(new MessagePosted(b.Owner, InvasionMessages.HeadquartersLost, MapSystem.LostTerritoryMessageType, b.Cell)
            {
                Args = EmptyArgument,
            });
        village.RemoveBuilding(b, true);
    }

    /// <summary>
    /// <c>takeover.cpp</c> <c>free_harbor</c>: the old owner's flag on the harbour cell, which no longer stands on its owner's
    /// land, removed as <c>NNet::System::Update</c> S 00665ef0 would on its next tick (<c>RemoveFlag</c> S 00665c10); with
    /// it the harbour's owner goes (<c>Harbor::DetachFlag</c> S 005b5370).
    /// </summary>
    public void FreeHarbour(Harbour h)
    {
        if (net?.FindFlagAt(h.Owner, h.Cell) is { } flag) net.RemoveFlag(flag.Id);
    }
}
