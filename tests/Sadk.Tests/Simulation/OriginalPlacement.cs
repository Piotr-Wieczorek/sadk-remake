using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The placement predicates as <see cref="GameQuery"/> held them before the placement classes (S 0052fbe0, S 00675610,
/// S 0052fa00, S 0052f460, S 0055ac80 over the size mask's bits), kept unchanged but for public reads, so the generic
/// evaluator is compared with them (<see cref="PlacementClassTests"/>).
/// </summary>
sealed class OriginalPlacement(MapSystem map, int owner = -1)
{
    VillageSystem? village;
    StreetNetSystem? net;
    bool resolved;

    VillageSystem? Village { get { Resolve(); return village; } }
    StreetNetSystem? Net { get { Resolve(); return net; } }

    void Resolve()
    {
        if (resolved) return;
        village = map.World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        net = map.World.TryGetSystem<StreetNetSystem>(out var n) ? n : null;
        resolved = true;
    }

    int OwnerAt(MapPos cell) => owner >= 0 ? owner : map.TerritoryAt(cell);

    bool IsPlayerTerritoryCell(MapPos cell, int player, bool allowWater, bool allowBorder)
    {
        if (!map.InMap(cell)) return false;
        uint s = map.GridStateAt(cell);
        if (!allowBorder && (s & GridBits.Border) != 0) return false;
        if (!allowWater && (s & GridBits.Water) != 0) return false;
        if ((s & (GridBits.Cliff | GridBits.LogicObject)) != 0) return false;
        return OwnerAt(cell) == player;
    }

    bool IsOwnedCellFree(MapPos cell, int player, bool allowBorder)
    {
        if (!IsPlayerTerritoryCell(cell, player, false, allowBorder)) return false;
        return (map.GridStateAt(cell) & (GridBits.Blocked | GridBits.Deposit | GridBits.Building)) == 0;
    }

    public bool CanPlaceFlagAt(MapPos cell, int player, bool allowBorder = false)
    {
        if (!IsOwnedCellFree(cell, player, allowBorder)) return false;
        if (map.ObjectAt(cell, CellLayer.Flag).IsValid) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.ObjectAt(n, CellLayer.Flag).IsValid) return false;
        }
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.HasBits(n, GridBits.Harbour)) return false;
        }
        return true;
    }

    public bool CanUseEntranceFlagCell(MapPos cell, int player, int size, bool allowBorder) =>
        map.InMap(cell) && IsEntranceGround(map.GridStateAt(cell), size) && HasOrTakesFlag(cell, player, allowBorder);

    static bool IsEntranceGround(uint s, int size) =>
        size == 8 ? (s & GridBits.Mining) != 0 : (s & GridBits.Buildable) != 0 || (size == 0x10 && (s & GridBits.Mining) == 0);

    bool HasOrTakesFlag(MapPos cell, int player, bool allowBorder) =>
        map.ObjectAt(cell, CellLayer.Flag).IsValid ? Net?.FindFlagAt(player, cell) is not null : CanPlaceFlagAt(cell, player, allowBorder);

    public bool HasNoTerritoryBuildingWithinRadius4(MapPos cell)
    {
        for (int y = Math.Max(0, cell.Y - 4); y <= Math.Min(map.Height - 1, cell.Y + 4); y++)
        {
            var row = map.ObjectsInRow(y, CellLayer.Building);
            var (x0, x1) = HexGrid.RowWithin(cell, 4, y);
            for (int x = Math.Max(0, x0); x <= x1 && x < row.Length; x++)
                if (row[x].IsValid && BuildingTypeAt(new MapPos(x, y)) is { Military.TerritoryRange: > 0 }) return false;
        }
        return true;
    }

    BuildingDef? BuildingTypeAt(MapPos c)
    {
        var id = map.ObjectAt(c, CellLayer.Building);
        return id.IsValid ? Village?.ById(id)?.Definition : null;
    }

    public static bool IsLarge(int size) => (size & 4) != 0 && (size & 3) == 0;

    bool IsFreeMiningCell(MapPos cell, int player, bool allowBorder) =>
        IsOwnedCellFree(cell, player, allowBorder) && (map.GridStateAt(cell) & (GridBits.Street | GridBits.Mining)) == GridBits.Mining;

    public bool IsBuildingFootprintFree(int size, MapPos anchor, int player, bool ignoreCentre, int altPlayer, bool allowBorder)
    {
        bool first = true;
        foreach (var c in Footprint(anchor, size))
        {
            if (first && ignoreCentre) { first = false; continue; }
            first = false;
            if (!map.InMap(c) || map.ObjectAt(c, CellLayer.Flag).IsValid) return false;
            if (!IsOwnedCellFree(c, player, allowBorder) && (altPlayer < 0 || !IsOwnedCellFree(c, altPlayer, allowBorder))) return false;
            uint s = map.GridStateAt(c);
            if ((s & GridBits.Street) != 0) return false;
            if ((s & (size == 0x10 ? GridBits.ShipGround : GridBits.Buildable)) == 0) return false;
        }
        return true;
    }

    bool HasShoreAndFreeWaterNeighbour(MapPos cell)
    {
        bool shore = false, water = false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (!map.InMap(n)) continue;
            uint s = map.GridStateAt(n);
            if ((s & GridBits.Shore) != 0) shore = true;
            if ((s & GridBits.Water) != 0 && (s & GridBits.ShipTile) == 0) water = true;
        }
        return shore && water;
    }

    public bool CanPlaceBuildingTypeAt(BuildingDef type, MapPos cell, int player, bool ignoreCentre = false, int altPlayer = -1, bool allowBorder = false) =>
        CanPlaceBuildingAt(type.Size, cell, player, ignoreCentre, altPlayer, allowBorder) && PlacementRules.Allow(map.World, type, cell, player);

    public bool CanPlaceBuildingAt(int size, MapPos cell, int player, bool ignoreCentre = false, int altPlayer = -1, bool allowBorder = false)
    {
        if (!map.InMap(cell)) return false;
        int anchorOwner = OwnerAt(cell);
        if (anchorOwner != player && (altPlayer < 0 || anchorOwner != altPlayer)) return false;
        if ((size & 0x40) != 0 && !ignoreCentre && !HasNoTerritoryBuildingWithinRadius4(cell)) return false;
        var flagCell = HexGrid.Step(cell, 1);
        if (!CanUseEntranceFlagCell(flagCell, player, size, allowBorder) && (altPlayer < 0 || !CanUseEntranceFlagCell(flagCell, altPlayer, size, allowBorder)))
            return false;
        return IsOpenAround(cell, ignoreCentre) && FitsGround(size, cell, player, ignoreCentre, altPlayer, allowBorder);
    }

    bool IsOpenAround(MapPos cell, bool ignoreCentre)
    {
        uint closed = GridBits.Blocked | GridBits.LogicObject;
        if (!ignoreCentre && map.InMap(cell) && map.HasBits(cell, closed)) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (map.InMap(n) && map.HasBits(n, closed)) return false;
        }
        return true;
    }

    bool FitsGround(int size, MapPos cell, int player, bool ignoreCentre, int altPlayer, bool allowBorder)
    {
        if ((size & 1) != 0 || (size & 8) != 0)
        {
            int average = map.AverageHeightInRadius(cell, (size & 1) != 0 ? 2 : 1);
            for (int dir = 0; dir < 6; dir++)
            {
                var n = HexGrid.Step(cell, dir);
                if (!map.InMap(n) || map.HasBits(n, GridBits.Water)) continue;
                int slope = map.SlopeClassFrom(average, n);
                if (slope > 3 || slope < -3) return false;
            }
        }
        if ((size & 8) != 0)
            return IsFreeMiningCell(cell, player, false) || (altPlayer >= 0 && IsFreeMiningCell(cell, altPlayer, allowBorder));
        if (!IsBuildingFootprintFree(size, cell, player, ignoreCentre, altPlayer, allowBorder)) return false;
        bool level = (size & 6) != 0 && (size & 1) == 0;
        int averageOf2 = level ? map.AverageHeightInRadius(cell, 2) : 0;
        if (IsLarge(size))
        {
            bool skip = ignoreCentre;
            foreach (var c in HexGrid.SpiralWalk(cell, 2))
            {
                if (skip) { skip = false; continue; }
                if (!map.InMap(c)) return false;
                if (BuildingTypeAt(c) is { } other && IsLarge(other.Size)) return false;
            }
            if (!RingSlopeWithin(cell, averageOf2)) return false;
        }
        if (level)
        {
            bool centre = true;
            foreach (var c in HexGrid.SpiralWalk(cell, 2))
            {
                if (centre) { centre = false; continue; }
                if (!map.InMap(c)) return false;
                int slope = map.SlopeClassFrom(averageOf2, c);
                if (slope > 3 || slope < -3) return false;
            }
            return true;
        }
        if ((size & 0x10) != 0) return HasShoreAndFreeWaterNeighbour(cell);
        return true;
    }

    bool RingSlopeWithin(MapPos cell, int average)
    {
        var p = HexGrid.Step(cell, 4, 3);
        for (int step = 0; step < 17; step++)
        {
            p = HexGrid.Step(p, step / 3);
            if (!map.InMap(p)) return false;
            int slope = map.SlopeClassFrom(average, p);
            if (slope > 3 || slope < -3) return false;
        }
        return true;
    }

    public uint ComputeCellFlags(MapPos cell, int player)
    {
        if (OwnerAt(cell) != player) return 0;
        uint flags = 0;
        var flagCell = HexGrid.Step(cell, 1);
        if (map.InMap(flagCell) && IsOpenAround(cell, false) && HasOrTakesFlag(flagCell, player, false))
        {
            uint entrance = map.GridStateAt(flagCell);
            if (Fits(4)) flags = 7;
            else if (Fits(2)) flags = 3;
            else if (Fits(1)) flags = 1;
            else if (Fits(8)) flags = 8;
            else if (Fits(0x10)) flags = 0x10;
            bool Fits(int size) => IsEntranceGround(entrance, size) && FitsGround(size, cell, player, false, -1, false);
        }
        if (CanPlaceFlagAt(cell, player)) flags += 0x20;
        if ((flags & 1) != 0 && HasNoTerritoryBuildingWithinRadius4(cell)) flags += 0x40;
        return flags;
    }

    /// <summary>
    /// <c>FootprintIter::Next</c> S 0055ac80 over the mask: the anchor, then, for a size without the bits 0x1b, the steps in the
    /// directions 3, 5 and 0.
    /// </summary>
    public static FootprintCells Footprint(MapPos anchor, int size) => new(anchor, size);

    public readonly struct FootprintCells(MapPos anchor, int size)
    {
        public Enumerator GetEnumerator() => new(anchor, size);

        public List<MapPos> ToList()
        {
            var list = new List<MapPos>();
            foreach (var c in this) list.Add(c);
            return list;
        }

        public struct Enumerator(MapPos anchor, int size)
        {
            int index = -1;
            MapPos current;

            public readonly MapPos Current => current;

            public bool MoveNext()
            {
                index++;
                if (index == 0)
                {
                    current = anchor;
                    return true;
                }
                if ((size & 0x1b) != 0 || index > 3) return false;
                current = HexGrid.Step(current, index == 1 ? 3 : index == 2 ? 5 : 0);
                return true;
            }
        }
    }
}
