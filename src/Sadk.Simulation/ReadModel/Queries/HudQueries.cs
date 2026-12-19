using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.ReadModel.Queries;

// The questions of the HUD's standing figures (docs/remake/sim-boundary.md §4.4, "The interface's reads"): what a bar shows all
// the time is watched, so it is answered once per publication by the thread that holds the world and never read per frame.

/// <summary>
/// A player's stock of a good and its trend, the figures of a goods bar entry
/// (<c>GameQuery_GetPlayerGoodStockAndPending</c> S 00533c40, <see cref="IPlayerStockView.StockAndPending"/>); the default
/// (0, 0) without the view.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record PlayerGoodBalance(int Player, RegistryEntry Good) : IWorldQuery<GoodBalance>
{
    public GoodBalance Answer(IWorldView live) => live.View<IPlayerStockView>()?.StockAndPending(Player, Good) ?? default;
}

/// <summary>
/// The cell of a player's first finished storage building, null without one (<c>FocusOnLocalPlayerBuilding</c> S 007860e0 with
/// <c>NVillage::System::FindCompletedBuildingOfPlayerInList20</c> S 00558730: the first building of a storage type, <c>depot</c>,
/// whose two construction fractions are both at most 0). The list's order is the order the buildings were added in, the
/// remake's ids' order [inferred]. Asked when the camera goes home.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record HomeBuildingCell(int Player) : IWorldQuery<MapPos?>
{
    public MapPos? Answer(IWorldView live)
    {
        if (live.Map is not { } map) return null;
        var ids = new List<EntityId>();
        live.Query(EntityKind.Building, new GridRect(0, 0, map.Width - 1, map.Height - 1), ids);
        foreach (var id in ids)
            if (live.TryGet<IBuildingView>(id, out var b) && b.Owner == Player && b.Type?.Definition is Sadk.Engine.Content.BuildingDef { Depot: true }
                && b.RemainingA <= 0 && b.RemainingB <= 0)
                return b.Cell;
        return null;
    }
}

/// <summary>
/// The cell nearest to <paramref name="Around"/> (in the spiral's order, <see cref="HexGrid.Spiral(MapPos, int)"/>, up to
/// <paramref name="Rings"/> rings) where the player can place a building of the type
/// (<see cref="IBuildingPlacementQueries.CanPlaceBuildingTypeAt"/>); null for none. The remake's own, for the run parameter
/// <c>place=</c>.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record NearestPlaceableCell(int Player, Sadk.Engine.Content.BuildingDef Type, MapPos Around, int Rings) : IWorldQuery<MapPos?>
{
    public MapPos? Answer(IWorldView live)
    {
        if (live.Map is not { } map || live.View<IBuildingPlacementQueries>() is not { } placement) return null;
        foreach (var c in HexGrid.Spiral(Around, Rings))
            if (map.InMap(c) && placement.CanPlaceBuildingTypeAt(Player, Type, c)) return c;
        return null;
    }
}
