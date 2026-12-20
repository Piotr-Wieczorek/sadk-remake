using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// Placing a flag, which splits a street that passes the cell (streets-transport.md §3.1).
/// </summary>
public sealed partial class StreetNetSystem
{
    /// <summary>
    /// The street part of <c>NNet::System::PlaceFlag(player, cell)</c> S 00666900 (<see cref="PlaceFlag"/>), for the street in
    /// object layer 2 of the cell, whoever owns it:
    /// <list type="bullet">
    /// <item>an attached street is split: its path copied; its first carrier unlinked without discarding his package (not in
    /// batch editing); the street removed (<see cref="RemoveStreet"/>); path A = the old path up to and including the cell,
    /// path B = the old path from its end backwards down to the cell; the flag made and registered; <see cref="BuildStreet"/>
    /// of A, then of B, both of the type <c>net.streetSplit</c> gives (<see cref="StreetSplit"/>, asked with the street's kind;
    /// the original's literal 0, land streets) with fresh traffic; the carrier linked to A or B
    /// (<see cref="AssignCarrierToSplitStreet"/>);</item>
    /// <item>a street under construction is taken off the map, the flag made and registered, the street put back on the map
    /// (so the cell's bit and layer are decided again).</item>
    /// </list>
    /// Returns the flag; null without a street (the flag is then left to <see cref="PlaceFlag"/>).
    /// [decision: closed — a step of PlaceFlag, which a mod calls]
    /// </summary>
    Flag? PlaceFlagOnStreet(int player, MapPos cell)
    {
        if (!Map.InMap(cell) || FindStreet(Map.ObjectAt(cell, EntityKind.Street)) is not { } street) return null;
        if (!street.Attached)
        {
            RemoveFromMap(street);
            var made = CreateFlag(cell, player);
            RegisterFlag(made);
            AddToMap(street);
            return made;
        }
        var path = street.Path.ToList();
        var halves = StreetSplit.HalfType(new StreetSplitQuery(street.Owner, street.StreetType, street.Traffic.AvgTraffic)
        {
            Kind = street.StreetKind,
        });
        var carrier = BatchEditing ? EntityId.None : street.Carrier;
        if (carrier.IsValid) UnlinkCarrier(street, 1, discardPackage: false);
        RemoveStreet(street.Id);
        var pathB = new List<MapPos>();
        while (path.Count > 1 && path[^1] != cell)
        {
            pathB.Add(path[^1]);
            path.RemoveAt(path.Count - 1);
        }
        pathB.Add(cell);
        var flag = CreateFlag(cell, player);
        RegisterFlag(flag);
        var a = BuildStreet(player, path, halves);
        var b = BuildStreet(player, pathB, halves);
        if (carrier.IsValid) AssignCarrierToSplitStreet(a, b, carrier);
        return flag;
    }

    /// <summary>
    /// <c>StreetNet_AssignCarrierToSplitStreet</c> S 00664fb0: the carrier goes to street A's first slot when his cell
    /// (<see cref="IStreetNetHooks.CarrierCell"/>) is on A's path, or when A's start flag has a building whose cell is his;
    /// otherwise to B's. [known] S 00664fb0 has no null test on either half (A's start flag is read unconditionally, B is passed
    /// straight to <c>LinkCarrierSlot78</c>), and <c>BuildStreet</c> S 00666d00 can return null (an end flag not of the placing
    /// player, or both ends the same flag; <c>PlaceFlag</c> S 00666900 passes the results straight in). [deviation: crash]
    /// S 00664fb0: the fallback to the other half, and a carrier without a cell, are the remake's own (the original would
    /// crash).
    /// [decision: closed — a step of the split under PlaceFlag, which a mod calls]
    /// </summary>
    void AssignCarrierToSplitStreet(Street? a, Street? b, EntityId carrier)
    {
        MapPos? at = null;
        foreach (var h in hooks)
            if (h.CarrierCell(carrier) is { } c) { at = c; break; }
        bool onA = false;
        if (a is not null && at is { } cell)
        {
            onA = a.Path.Contains(cell);
            if (!onA && a.Start is { Building.IsValid: true } start)
                foreach (var h in hooks)
                    if (h.BuildingCell(start.Building) is { } bc) { onA = bc == cell; break; }
        }
        var target = onA ? a : b ?? a;
        if (target is not null) LinkCarrier(target, carrier, 1);
    }
}
