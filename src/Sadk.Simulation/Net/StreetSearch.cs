using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// <c>NLogic::AStarStreet</c> (streets-transport.md §3.2; the virtual slots of <c>NMap::AStar</c>, vtable S 007f89c8): the
/// street search over the map's <see cref="AStar"/> for the street under construction, its endpoint test and step costs those
/// of the search its kind names (<see cref="IStreetKind.Search"/>, <see cref="IStreetSearchRule"/>: the original's land, water
/// and sea searches, <c>CanSearch</c> S 00776180, <c>GetStepCost</c> S 00776500, <c>GetStepCostMode2</c> S 00776330,
/// <c>GetStepCostMode3</c> S 007761f0 with <c>PrepareSearch</c> S 00776260). Its search parameters are set from the street
/// under construction (<c>SetFromStreet</c>: player, type as the mode, the street's path as the cells not to enter again, its
/// id as the one street whose cells may be entered) and cleared on cancel (<c>ClearSearchParams</c>). The planner's search and
/// the placement preview each have their own.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class StreetSearch : IAStarStepCost
{
    readonly FreeWalkStepCost baseCost;
    IStreetSearchRule rule = null!;
    // the base game's searches called directly (their classes are sealed), a mod's through its interface
    CoreGameLandStreetSearch? land;
    CoreGameWaterStreetSearch? water;
    CoreGameSeaStreetSearch? sea;

    /// <summary>
    /// A search over the net's map.
    /// </summary>
    public StreetSearch(StreetNetSystem net)
    {
        Net = net;
        baseCost = new FreeWalkStepCost(net.Map.Grid, net.Map.Grid);
        SetKind(net.StreetKinds.Of(StreetType.Land));
    }

    /// <summary>
    /// The street net the search is over.
    /// </summary>
    public StreetNetSystem Net { get; }

    /// <summary>
    /// +0x4c: the player.
    /// </summary>
    public int Player { get; private set; } = -1;

    /// <summary>
    /// +0x50: the street type the search is for.
    /// </summary>
    public StreetType Mode { get; private set; }

    /// <summary>
    /// The kind of <see cref="Mode"/>, whose search answers.
    /// </summary>
    public StreetKind Kind { get; private set; } = null!;

    /// <summary>
    /// +0x54: the cells of the street so far (never entered again), or null.
    /// </summary>
    public IReadOnlyList<MapPos>? PathSoFar { get; private set; }

    /// <summary>
    /// +0x58: the street whose cells may carry the street bit (the one being built), or none.
    /// </summary>
    public EntityId AllowedStreet { get; private set; } = EntityId.None;

    /// <summary>
    /// What the search remembers between its questions, its search's own (the sea search's state of <c>PrepareSearch</c>
    /// S 00776260); kept from one search to the next as the original keeps it.
    /// </summary>
    public int State { get; set; }

    /// <summary>
    /// <c>AStarStreet::SetFromStreet</c>: the parameters of a street under construction.
    /// </summary>
    public void SetFrom(int player, StreetType mode, IReadOnlyList<MapPos>? pathSoFar, EntityId allowedStreet)
    {
        Player = player;
        Mode = mode;
        SetKind(Net.StreetKinds.Of(mode));
        PathSoFar = pathSoFar;
        AllowedStreet = allowedStreet;
        ForgetPathCells();
    }

    void SetKind(StreetKind kind)
    {
        Kind = kind;
        rule = kind.Search;
        land = rule as CoreGameLandStreetSearch;
        water = rule as CoreGameWaterStreetSearch;
        sea = rule as CoreGameSeaStreetSearch;
    }

    /// <summary>
    /// <c>AStarStreet::ClearSearchParams</c>.
    /// </summary>
    public void Clear()
    {
        PathSoFar = null;
        AllowedStreet = EntityId.None;
        ForgetPathCells();
    }

    // the search FindPath runs, made on its first use
    AStar? search;

    /// <summary>
    /// The street search from one cell to another with the parameters set (<see cref="SetFrom"/>): <c>NMap::AStar::FindPath</c>
    /// <c>(from, to, 0)</c> with these costs and, when it finds a route, <c>BuildPath(randomize = false)</c>, as
    /// <c>StreetPlanner::ExtendTo</c> S 00663bf0 runs them, over a search of its own: no random draw, no id taken, no street
    /// made. <paramref name="path"/> gets the route's cells <c>[from, …, to]</c>; false and empty when none is found. A remake
    /// addition: the original's callers hold the search object themselves.
    /// </summary>
    public bool FindPath(MapPos from, MapPos to, List<MapPos> path)
    {
        path.Clear();
        search ??= new AStar(Map.Grid);
        if (search.FindPath(MapGrid.Of(from), MapGrid.Of(to), this, 0) != AStarState.Found) return false;
        var cells = new List<GridCell>();
        search.BuildPath(cells, false, Net.World.Random);
        foreach (var c in cells) path.Add(MapGrid.Of(c));
        return true;
    }

    MapSystem Map => Net.Map;

    /// <inheritdoc/>
    public bool CanSearch(AStarQuery query, int arg)
    {
        ForgetPathCells();
        return rule.CanSearch(this, query);
    }

    /// <inheritdoc/>
    public void PrepareSearch(AStarQuery query) => rule.PrepareSearch(this, query);

    /// <inheritdoc/>
    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        if (land is not null) return land.StepCost(this, query, a, b, arg);
        if (water is not null) return water.StepCost(this, query, a, b, arg);
        if (sea is not null) return sea.StepCost(this, query, a, b, arg);
        return rule.StepCost(this, query, a, b, arg);
    }

    /// <summary>
    /// The free walkers' base cost of the step from <paramref name="a"/> to <paramref name="b"/> (<see cref="FreeWalkStepCost"/>,
    /// S 00676840), −1 when it is not taken.
    /// </summary>
    public int FreeWalkCost(AStarQuery query, GridCell a, GridCell b, int arg) => baseCost.GetStepCost(query, a, b, arg);

    // the path's cells as stamps per map cell, made at the first question of a search (CanSearch begins every search, and
    // the path does not change during one) and for another list or length; a cell off the map is looked for in the path
    uint[] inPath = Array.Empty<uint>();
    uint inPathStamp;
    IReadOnlyList<MapPos>? inPathOf;
    int inPathCount = -1;

    void ForgetPathCells() => inPathOf = null;

    /// <summary>
    /// The cell is one of <see cref="PathSoFar"/>.
    /// </summary>
    public bool InPath(MapPos cell)
    {
        var path = PathSoFar;
        if (path is null) return false;
        if (!Map.InMap(cell))
        {
            for (int i = 0; i < path.Count; i++)
                if (path[i] == cell) return true;
            return false;
        }
        int width = Map.Width;
        if (!ReferenceEquals(inPathOf, path) || inPathCount != path.Count) StampPathCells(path, width);
        return inPath[cell.Y * width + cell.X] == inPathStamp;
    }

    void StampPathCells(IReadOnlyList<MapPos> path, int width)
    {
        int size = width * Map.Height;
        if (inPath.Length != size)
        {
            inPath = new uint[size];
            inPathStamp = 0;
        }
        if (++inPathStamp == 0)
        {
            Array.Clear(inPath);
            inPathStamp = 1;
        }
        for (int i = 0; i < path.Count; i++)
            if (Map.InMap(path[i])) inPath[path[i].Y * width + path[i].X] = inPathStamp;
        inPathOf = path;
        inPathCount = path.Count;
    }
}
