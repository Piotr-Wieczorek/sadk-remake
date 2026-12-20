using Core.Game.Map;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Net;

/// <summary>
/// The street placement predicates that read the net (<c>ai::game::GameQuery</c>; streets-transport.md §3.2).
/// </summary>
public sealed partial class StreetNetSystem
{
    /// <summary>
    /// <c>GameQuery::CanStreetPassCell(cell, player, type, street)</c> S 0052fb10, the endpoint test of land streets: a free
    /// owned cell (no border); when it carries the street bit, no flag and another street than <paramref name="street"/> in
    /// layer 2, only where a flag may split that street.
    /// </summary>
    [ModApi]
    public bool CanStreetPassCell(MapPos cell, int player, StreetType type, EntityId street)
    {
        if (!Map.Query.IsOwnedCellFree(cell, player, false)) return false;
        if (Map.HasBits(cell, GridBits.Street) && !Map.ObjectAt(cell, EntityKind.Flag).IsValid && Map.ObjectAt(cell, EntityKind.Street) != street)
            return CanSplitStreetWithFlagAt(cell, type, player);
        return true;
    }

    /// <summary>
    /// <c>GameQuery_CanSplitStreetWithFlagAt(cell, type, player)</c> S 0052f980: a type whose kind takes flags
    /// (<see cref="StreetKind.TakesFlags"/>: the original's land types 0 and 1), an attached street in layer 2 of the cell, and
    /// <see cref="GameQuery.CanPlaceFlagAt"/> without border.
    /// </summary>
    [ModApi]
    public bool CanSplitStreetWithFlagAt(MapPos cell, StreetType type, int player)
    {
        if (StreetKinds.Find(type) is not { TakesFlags: true } || !Map.InMap(cell)) return false;
        return FindStreet(Map.ObjectAt(cell, EntityKind.Street)) is { Attached: true } && Map.Query.CanPlaceFlagAt(cell, player, false);
    }

    /// <summary>
    /// <c>GameQuery::CanCompleteStreet(player, type, path)</c> S 005300e0: a flag (anyone's) in layer 0 of the first cell; on
    /// the last cell a flag or a possible split; the two layer-0 ids differ.
    /// </summary>
    [ModApi]
    public bool CanCompleteStreet(int player, StreetType type, IReadOnlyList<MapPos> path)
    {
        if (path.Count == 0 || !Map.InMap(path[0]) || !Map.InMap(path[^1])) return false;
        var first = Map.ObjectAt(path[0], EntityKind.Flag);
        var last = Map.ObjectAt(path[^1], EntityKind.Flag);
        if (!first.IsValid) return false;
        if (!last.IsValid && !CanSplitStreetWithFlagAt(path[^1], type, player)) return false;
        return first != last;
    }

    /// <summary>
    /// <c>GameQuery::CanStreetStepTo(from, to, player, pathSoFar, street)</c> S 0052f5c0, the endpoint test of water streets:
    /// both cells in the map; <c>to</c> without logic object, border or ship tile; <c>from</c> not border; from the path's
    /// second cell on, <c>from</c> must be water; a step that does not end in water and is not water-to-free-land needs hex
    /// distance ≥ 2 and a flag on <c>from</c>; <c>to</c> shallow water (the match's <c>net.waterStreet</c>,
    /// <see cref="IsWaterStreetCell"/>) or shore; both cells the player's; a street bit on
    /// <c>to</c> passes with a flag that may take a water street, or without one when layer 2 holds <paramref name="street"/>.
    /// </summary>
    [ModApi]
    public bool CanStreetStepTo(MapPos from, MapPos to, int player, IReadOnlyList<MapPos>? pathSoFar, EntityId street)
    {
        if (!Map.InMap(to) || !Map.InMap(from)) return false;
        uint t = Map.GridStateAt(to), f = Map.GridStateAt(from);
        if ((t & (GridBits.LogicObject | GridBits.Border | GridBits.ShipTile)) != 0 || (f & GridBits.Border) != 0) return false;
        bool fromWater = (f & GridBits.Water) != 0;
        if (pathSoFar is { Count: >= 2 } && !fromWater) return false;
        if ((t & GridBits.Water) == 0 && (!fromWater || !Map.Query.IsOwnedCellFree(to, player, false)))
        {
            if (HexGrid.Distance(from, to) < 2) return false;
            if (!Map.ObjectAt(from, EntityKind.Flag).IsValid) return false;
        }
        if ((t & GridBits.Shore) == 0 && !IsWaterStreetCell(to, player)) return false;
        if (Map.TerritoryAt(to) != player || Map.TerritoryAt(from) != player) return false;
        if ((t & GridBits.Street) != 0)
        {
            if (Map.ObjectAt(to, EntityKind.Flag) is { IsValid: true } flagId)
                return FlagById(flagId) is { } flag && flag.WaterStreetBlockReason(Map) == 0;
            return Map.ObjectAt(to, EntityKind.Street) == street;
        }
        return true;
    }
}
