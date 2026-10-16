using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// A new game's start buildings (Game_CreatePlayersFromDescriptor S 005abb60 step 7; players-victory.md §3.4).
public sealed partial class VillageSystem : INewPlayerHandler
{
    WorldBuild? build;

    /// <summary>
    /// Keeps the world build while it runs, for its report.
    /// </summary>
    public override void Build(WorldBuildPhase phase, WorldBuild build) => this.build = phase == WorldBuildPhase.Loaded ? null : build;

    void Warn(string message) => build?.Warn(message);

    /// <summary>
    /// The start building of an active player: <c>PlaceBuilding(castle, start position)</c> without a placement test (the
    /// castle's construction time −1 completes it; its occupied territory updater adds the territory source and the sight),
    /// then <c>Depot::AddInitialStock</c> S 0055b020 (the map's goods for the tribe, then the tribe's bonus list when the player
    /// gets it, into the output stock), then <c>Player::RecountStocks</c> S 005be2f0. It runs inside the world build's open
    /// map-update batch, so its own brackets nest and the doodads and construction flags follow at the build's close.
    /// </summary>
    void INewPlayerHandler.PlaceStart(PlayerStart start)
    {
        if (start.StartBuilding is null) return;
        var map = World.System<MapSystem>();
        if (!map.InMap(start.Position))
        {
            Warn($"player {start.Player.Index}: the start position {start.Position} is outside the map; no start building");
            return;
        }
        var b = PlaceBuilding(start.Player, start.StartBuilding, start.Position);
        var registry = World.Registry;
        foreach (var (good, amount) in start.InitialGoods)
        {
            if (registry is not null && registry.TryGetByOriginalId(BaseKinds.Good, good, out var entry)) b.OutputStock.AddEntry(entry, amount);
            else Warn($"player {start.Player.Index}: the start good {(uint)good:x8} is not in the registry");
        }
        b.OutputStock.AddList(start.Bonus);
        RecountStocks(start.Player);
    }

    /// <summary>
    /// <c>Player::RecountStocks</c> S 005be2f0 (read 2026-10-16): the player's stock cleared and refilled by
    /// <c>CollectPlayerBuildingStocks</c> S 00532a30 (the output stocks of the player's depot buildings in list order, then of
    /// the player's caserns that are not depots), the mobile stock cleared and refilled by <c>CollectPlayerUnitCounts</c>
    /// S 00532ca0 (packages, workers, soldiers: none exist yet).
    /// </summary>
    public void RecountStocks(Player player)
    {
        player.Stock.Clear();
        foreach (var b in depotBuildings)
            if (b.Owner == player.Index) AddStock(player, b);
        foreach (var b in casernBuildings)
            if (b.Owner == player.Index && !b.Definition.Depot) AddStock(player, b);
        player.MobileStock.Clear();

        static void AddStock(Player player, Building b)
        {
            foreach (var (good, n) in b.OutputStock.Entries)
                if (good.OriginalId is { } id) player.Stock.Add(id, n);
        }
    }
}
