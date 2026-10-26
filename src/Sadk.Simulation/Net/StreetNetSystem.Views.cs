using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net.Kernels;
using Core.Game.Transport;
using Core.Game.Transport.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The street net's views, its entity lookups for streets, its pure queries (sim-boundary.md §6.1) and its checksum part
/// (streets-transport.md §7, §8).
/// </summary>
public sealed partial class StreetNetSystem : IStreetNetView, IStreetNetQueries
{
    AStar? previewSearch;
    StreetSearch? previewCosts;
    readonly List<GridCell> previewCells = new();
    readonly List<MapPos> previewPath = new();

    IReadOnlyList<IEntityView> IStreetNetView.FlagsOf(int player) => flagsByPlayer[player];

    IReadOnlyList<IStreetView> IStreetNetView.StreetsOf(int player) => streetsByPlayer[player];

    IStreetView? IStreetNetView.Street(EntityId id) => FindStreet(id);

    bool IStreetNetView.LinksOf(EntityId flag, List<FlagLinkView> into)
    {
        if (FlagById(flag) is not { } f) return false;
        foreach (var l in f.Links) into.Add(new FlagLinkView(l.Other.Id, l.Street.Id));
        return true;
    }

    bool IStreetNetView.StacksOf(EntityId flag, List<FlagStackView> into)
    {
        if (FlagById(flag) is not { } f) return false;
        for (int i = 0; i < Transport.Kernels.FlagStacks<Package>.StackCount; i++)
        {
            var s = f.Stacks[i];
            var ids = s.Count == 0 ? Array.Empty<EntityId>() : new EntityId[s.Count];
            for (int k = 0; k < ids.Length; k++) ids[k] = s.Packages[k].Id;
            into.Add(new FlagStackView(s.GoodFilter, s.Count, s.Capacity) { Packages = ids });
        }
        return true;
    }

    partial void FindOtherEntity(EntityId id, ref object? entity)
    {
        if (FindStreet(id) is { } s) entity = s;
    }

    partial void QueryOther(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.Street) return;
        foreach (var list in streetsByPlayer)
            foreach (var s in list)
                if (s.Attached && cells.Contains(s.Cell)) into.Add(s.Id);
    }

    // ── IStreetNetQueries: own scratch, no cache, no search marks, no random draw ───────────────────────────────────

    bool IStreetNetQueries.CanPlaceFlagAt(int player, MapPos cell) => Map.Query.CanPlaceFlagAt(cell, player, false);

    bool IStreetNetQueries.PreviewStreet(int player, StreetType type, IReadOnlyList<MapPos> path, MapPos to, List<MapPos> cells, EntityId street)
    {
        cells.Clear();
        if (path.Count == 0 || !Map.InMap(to) || !Map.InMap(path[^1])) return false;
        previewSearch ??= new AStar(Map.Grid);
        previewCosts ??= new StreetSearch(this);
        previewPath.Clear();
        previewPath.AddRange(path);
        previewCosts.SetFrom(player, type, previewPath, street);
        var state = previewSearch.FindPath(MapGrid.Of(path[^1]), MapGrid.Of(to), previewCosts, 0);
        if (state != AStarState.Found) return false;
        // BuildPath without randomize draws nothing: the generator is never touched
        previewSearch.BuildPath(previewCells, false, World.Random);
        foreach (var c in previewCells) cells.Add(MapGrid.Of(c));
        return true;
    }

    bool IStreetNetQueries.CanCompleteStreet(int player, StreetType type, IReadOnlyList<MapPos> path) => CanCompleteStreet(player, type, path);

    bool IStreetNetQueries.CanStreetPassCell(MapPos cell, int player, StreetType type, EntityId street) => CanStreetPassCell(cell, player, type, street);

    bool IStreetNetQueries.CanStreetStepTo(MapPos from, MapPos to, int player, EntityId street) => CanStreetStepTo(from, to, player, null, street);

    // GameQuery::IsPlayerUnlinkedShoreFlagAt S 0052daa0: the player's own flag at the cell, CanConnectWaterStreet (block reason 0)
    bool IStreetNetQueries.IsPlayerUnlinkedShoreFlagAt(int player, MapPos cell) =>
        FindFlagAt(player, cell) is { } f && f.WaterStreetBlockReason(Map) == 0;

    EntityId IStreetNetQueries.ConstructionStreetOf(int player) => PlannerOf(player) is { IsActive: true } p ? p.StreetId : EntityId.None;

    bool IStreetNetQueries.IsPlannerPathValid(int player) => PlannerOf(player)?.IsPathValid() ?? false;

    StreetPlanner? PlannerOf(int player) =>
        PlayerTable.IsSlot(player) && World.TryGetSystem<StreetPlannerSystem>(out var planners) ? planners[player] : null;

    int IStreetNetQueries.GetRemoveBlockReason(EntityId flag) => FlagById(flag) is { } f ? RemoveBlockReason(f) : -1;

    int IStreetNetQueries.GetWaterStreetBlockReason(EntityId flag) => FlagById(flag) is { } f ? f.WaterStreetBlockReason(Map) : -1;

    // ── Checksum (streets-transport.md §7, §8) ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The street net's part after the flags' core: the byte <c>initialised</c>; per player and flag in list order the rest
    /// of <c>Flag::Store</c> S 0066a370 (links, stacks, specialists, orders, <c>lastServedTicket</c>, harbour, waiting settlers,
    /// parking); the street count and per player and street in list order the owner and <c>Street::Store</c> S 00669090; the
    /// 16 path-cost caches; the net-continent index (<c>NetContinentIds::Store</c> S 0066d8e0). The fields are the original's,
    /// in its order within each record; [TODO] S 00664550: the records are not interleaved as <c>StoreForChecksum</c> does.
    /// </summary>
    partial void WriteOtherChecksum(ChecksumWriter w)
    {
        w.Bool(Initialised);
        foreach (var list in flagsByPlayer)
            foreach (var f in list)
            {
                w.Int32(f.Links.Count);
                foreach (var l in f.Links)
                {
                    w.Int64(l.Other.Id.Value);
                    w.Int64(l.Street.Id.Value);
                }
                f.Stacks.WriteChecksum(w, pkg => unchecked((ulong)pkg.Id.Value));
                Ids(w, f.Specialists);
                Ids(w, f.Orders);
                w.Int32(f.LastServedTicket);
                w.Int64(f.Harbour.Value);
                Ids(w, f.WaitingSettlers);
                w.Int32(f.Parking.Count);
                foreach (var p in f.Parking)
                {
                    w.Int32(p.X);
                    w.Int32(p.Y);
                }
            }
        w.UInt32((uint)streetsByPlayer.Sum(l => l.Count));
        for (int p = 0; p < streetsByPlayer.Length; p++)
            foreach (var s in streetsByPlayer[p])
            {
                w.Int32(p);
                w.Int64(s.Id.Value);
                w.UInt32((uint)s.Path.Count);
                foreach (var c in s.Path)
                {
                    w.Int32(c.X);
                    w.Int32(c.Y);
                }
                w.Int32(s.Length);
                w.Int64(s.StartFlag.Value);
                w.Int64(s.EndFlag.Value);
                w.Int64(s.Carrier.Value);
                w.Int64(s.SecondCarrier.Value);
                Ids(w, s.Orders);
                w.Int32(s.Traffic.TrafficCount);
                w.Int32(s.Traffic.TickCounter);
                w.Single(s.Traffic.AvgTraffic);
                w.Bool(s.Usable[0]);
                w.Bool(s.Usable[1]);
                w.Int32((int)s.StreetType);
                if (s.StreetType == StreetType.Sea) w.Int64(s.ShipRoute.Value);
            }
        cache.WriteChecksum(w);
        NetContinents.WriteState(w);
    }

    static void Ids(ChecksumWriter w, List<EntityId> ids)
    {
        w.Int32(ids.Count);
        foreach (var id in ids) w.Int64(id.Value);
    }
}
