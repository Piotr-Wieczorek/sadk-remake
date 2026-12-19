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
        // walked by index: a foreach over the interface makes an enumerator object per flag and read
        var links = f.Links;
        for (int i = 0; i < links.Count; i++) into.Add(new FlagLinkView(links[i].Other.Id, links[i].Street.Id));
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
        // the overflow place (remake addition, IFlagOverflowRule) as one more stack without a filter while it holds a package
        if (f.Stacks.Overflow is { Count: > 0 } overflow)
        {
            var ids = new EntityId[overflow.Count];
            for (int k = 0; k < ids.Length; k++) ids[k] = overflow[k].Id;
            into.Add(new FlagStackView(null, overflow.Count, f.Stacks.OverflowCapacity) { Packages = ids });
        }
        return true;
    }

    /// <summary>
    /// The street net's other entities (streets) for <see cref="TryGetEntity"/>.
    /// </summary>
    Street? FindOtherEntity(EntityId id) => FindStreet(id);

    /// <summary>
    /// The street net's other entities for <see cref="Query"/>.
    /// </summary>
    void QueryOther(EntityKind kind, GridRect cells, ICollection<EntityId> into)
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
        previewSearch ??= new AStar(Map.Grid, Map.SearchNodes);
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

    bool IStreetNetQueries.CanStreetStepTo(MapPos from, MapPos to, int player, IReadOnlyList<MapPos>? pathSoFar, EntityId street) =>
        CanStreetStepTo(from, to, player, pathSoFar, street);

    // GameQuery::IsPlayerUnlinkedShoreFlagAt S 0052daa0: the player's own flag at the cell, CanConnectWaterStreet (block reason 0)
    bool IStreetNetQueries.IsPlayerUnlinkedShoreFlagAt(int player, MapPos cell) =>
        FindFlagAt(player, cell) is { } f && f.WaterStreetBlockReason(Map) == 0;

    EntityId IStreetNetQueries.ConstructionStreetOf(int player) => PlannerOf(player) is { IsActive: true } p ? p.StreetId : EntityId.None;

    bool IStreetNetQueries.IsPlannerPathValid(int player) => PlannerOf(player)?.IsPathValid() ?? false;

    StreetPlanner? PlannerOf(int player) =>
        PlayerTable.IsSlot(player) && World.TryGetSystem<StreetPlannerSystem>(out var planners) ? planners[player] : null;

    int IStreetNetQueries.GetRemoveBlockReason(EntityId flag) => FlagById(flag) is { } f ? RemoveBlockReason(f) : -1;

    int IStreetNetQueries.GetWaterStreetBlockReason(EntityId flag) => FlagById(flag) is { } f ? f.WaterStreetBlockReason(Map) : -1;

}
