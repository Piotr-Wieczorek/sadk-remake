using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// <c>NLogic::AStarStreet</c> (streets-transport.md §3.2; the virtual slots of <c>NMap::AStar</c>, vtable S 007f89c8): the
/// street search's endpoint test and step costs for the four street types over the map's <see cref="AStar"/>. Its search
/// parameters are set from the street under construction (<c>SetFromStreet</c>: player, type as the mode, the street's path
/// as the cells not to enter again, its id as the one street whose cells may be entered) and cleared on cancel
/// (<c>ClearSearchParams</c>). The planner's search and the placement preview each have their own.
/// <list type="bullet">
/// <item><c>CanSearch</c> S 00776180: type 3 <see cref="StreetRules.IsHarborExitTransition"/>; type 2
/// <see cref="StreetNetSystem.CanStreetStepTo"/>; else <see cref="StreetNetSystem.CanStreetPassCell"/> of the target.</item>
/// <item><c>GetStepCost</c> S 00776500 (types 0, 1): <c>b</c> a free owned cell; unless <c>b</c> is the search's
/// <c>from</c>: a street bit on <c>b</c> needs the allowed street in layer 2, and <c>b</c> must not be in the path so far; no
/// flag in layer 0 on <c>b</c> unless it is <c>from</c>; cost <c>base(a→b) + base(b→a)</c> with the free walkers' base
/// cost (<see cref="FreeWalkStepCost"/>, S 00676840), −1 when the first term is −1.</item>
/// <item><c>GetStepCostMode2</c> S 00776330 (water streets) and <c>GetStepCostMode3</c> S 007761f0 (sea streets, with the
/// state of <c>PrepareSearch</c> S 00776260).</item>
/// </list>
/// </summary>
public sealed class StreetSearch : IAStarStepCost
{
    readonly StreetNetSystem net;
    readonly FreeWalkStepCost baseCost;
    int mode3State;

    public StreetSearch(StreetNetSystem net)
    {
        this.net = net;
        baseCost = new FreeWalkStepCost(net.Map.Grid, net.Map.Grid);
    }

    /// <summary>
    /// +0x4c: the player.
    /// </summary>
    public int Player { get; private set; } = -1;

    /// <summary>
    /// +0x50: the street type the search is for.
    /// </summary>
    public StreetType Mode { get; private set; }

    /// <summary>
    /// +0x54: the cells of the street so far (never entered again), or null.
    /// </summary>
    public IReadOnlyList<MapPos>? PathSoFar { get; private set; }

    /// <summary>
    /// +0x58: the street whose cells may carry the street bit (the one being built), or none.
    /// </summary>
    public EntityId AllowedStreet { get; private set; } = EntityId.None;

    /// <summary>
    /// <c>AStarStreet::SetFromStreet</c>: the parameters of a street under construction.
    /// </summary>
    public void SetFrom(int player, StreetType mode, IReadOnlyList<MapPos>? pathSoFar, EntityId allowedStreet)
    {
        Player = player;
        Mode = mode;
        PathSoFar = pathSoFar;
        AllowedStreet = allowedStreet;
        ForgetPathCells();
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

    MapSystem Map => net.Map;

    public bool CanSearch(AStarQuery query, int arg)
    {
        ForgetPathCells();
        var from = MapGrid.Of(query.From);
        var to = MapGrid.Of(query.To);
        return Mode switch
        {
            StreetType.Sea => StreetRules.IsHarborExitTransition(Map, from, to),
            StreetType.Water => net.CanStreetStepTo(from, to, Player, PathSoFar, AllowedStreet),
            _ => net.CanStreetPassCell(to, Player, Mode, AllowedStreet),
        };
    }

    public void PrepareSearch(AStarQuery query)
    {
        if (Mode != StreetType.Sea) return;
        uint to = Map.GridStateAt(MapGrid.Of(query.To));
        if ((to & GridBits.HarbourExit) != 0) mode3State = (Map.GridStateAt(MapGrid.Of(query.From)) & GridBits.HarbourExit) != 0 ? 1 : 0;
        else if ((to & GridBits.Harbour) != 0) mode3State = 2;
    }

    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        if (Mode == StreetType.Sea) return StepCostSea(b);
        if (Mode == StreetType.Water) return StepCostWater(query, a, b);
        var cell = MapGrid.Of(b);
        if (!Map.Query.IsOwnedCellFree(cell, Player, false)) return -1;
        bool isFrom = b == query.From;
        if (!isFrom)
        {
            if (Map.HasBits(cell, GridBits.Street))
            {
                var id = Map.ObjectAt(cell, CellLayer.Street);
                if (!id.IsValid || id != AllowedStreet) return -1;
            }
            if (InPath(cell)) return -1;
        }
        if (Map.ObjectAt(cell, CellLayer.Flag).IsValid && !isFrom) return -1;
        int cost = baseCost.GetStepCost(query, a, b, arg);
        if (cost != -1) cost += baseCost.GetStepCost(query, b, a, arg);
        return cost;
    }

    // the path's cells as stamps per map cell, made at the first question of a search (CanSearch begins every search, and
    // the path does not change during one) and for another list or length; a cell off the map is looked for in the path
    uint[] inPath = Array.Empty<uint>();
    uint inPathStamp;
    IReadOnlyList<MapPos>? inPathOf;
    int inPathCount = -1;

    void ForgetPathCells() => inPathOf = null;

    bool InPath(MapPos cell)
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

    // GetStepCostMode2 S 00776330
    int StepCostWater(AStarQuery query, GridCell a, GridCell b)
    {
        var to = MapGrid.Of(b);
        var from = MapGrid.Of(a);
        uint bits = Map.GridStateAt(to);
        bool isFrom = b == query.From;
        if (!isFrom)
        {
            if ((bits & GridBits.Street) != 0)
            {
                var id = Map.ObjectAt(to, CellLayer.Street);
                if (!id.IsValid || id != AllowedStreet) return -1;
            }
            if (InPath(to)) return -1;
        }
        if (Map.ObjectAt(to, CellLayer.Flag).IsValid && !isFrom) return -1;
        uint fromBits = Map.GridStateAt(from);
        bool toWater = (bits & GridBits.Water) != 0, fromWater = (fromBits & GridBits.Water) != 0;
        if (!(isFrom || (toWater && (a == query.To || fromWater)))) return -1;
        if (!toWater && !fromWater) return -1;
        if ((bits & (GridBits.Border | GridBits.LogicObject | GridBits.ShipTile)) != 0) return -1;
        if (Map.TerritoryAt(to) != Player) return -1;
        if ((bits & GridBits.Shore) != 0) return 2;
        return net.IsWaterStreetCell(to, Player) ? 1 : -1;   // Map_IsShallowWaterCell S 0052e550 as net.waterStreet asks it
    }

    // GetStepCostMode3 S 007761f0
    int StepCostSea(GridCell b)
    {
        if (mode3State != 0 && mode3State != 2) return Map.HasBits(MapGrid.Of(b), GridBits.ShipRoute) ? 1 : -1;
        return 1;
    }
}
