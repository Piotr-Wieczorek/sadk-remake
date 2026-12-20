using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Transport;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// A new game's start buildings (Game_CreatePlayersFromDescriptor S 005abb60 step 7; players-victory.md §3.4).
/// </para>
/// </remarks>
public sealed partial class VillageSystem : INewPlayerHandler
{
    WorldBuild? build;

    /// <summary>
    /// Keeps the world build while it runs, for its report; reads the map's own buildings with the map and places them in a new
    /// game, after the players and their start buildings (VillageSystem.MapSection.cs).
    /// </summary>
    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        this.build = phase == WorldBuildPhase.Loaded ? null : build;
        if (phase == WorldBuildPhase.LoadMap) LoadMapBuildings(build);
        if (phase == WorldBuildPhase.NewGame) PlaceMapBuildings();
    }

    void Warn(string message) => build?.Warn(message);

    /// <summary>
    /// The start building of an active player: <c>PlaceBuilding(castle, start position)</c> without a placement test (the
    /// castle's construction time −1 completes it; its occupied territory updater adds the territory source and the sight),
    /// then <c>Depot::AddInitialStock</c> S 0055b020 (the map's goods for the tribe, then the tribe's bonus list when the player
    /// gets it, into the output stock), then <c>Player::RecountStocks</c> S 005be2f0. It runs inside the world build's open
    /// map-update batch, so its own brackets nest and the doodads and construction flags follow at the build's close. A player
    /// whose headquarters the map has already (<see cref="MapHeadquarters"/>) starts with that one and gets none here.
    /// </summary>
    void INewPlayerHandler.PlaceStart(PlayerStart start)
    {
        if (start.StartBuilding is null || MapHeadquarters(start.Player.Index) is not null) return;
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
            if (registry is not null && registry.TryGetById(BaseKinds.Good, good, out var entry)) b.OutputStock.AddEntry(entry, amount);
            else Warn($"player {start.Player.Index}: the start good {(uint)good:x8} is not in the registry");
        }
        b.OutputStock.AddList(start.Bonus);
        RecountStocks(start.Player);
    }

    /// <summary>
    /// <c>Player::RecountStocks</c> S 005be2f0 (read 2026-10-16), also phase 0 of <c>Player::Update</c> S 005bf8a0: the player's
    /// stock cleared and refilled by <c>CollectPlayerBuildingStocks</c> S 00532a30 (the output stocks of the player's depot
    /// buildings in list order, then of the player's caserns that are not depots), the mobile stock cleared and refilled by
    /// <c>CollectPlayerUnitCounts</c> S 00532ca0: one unit per package of the player (creation order), one per settler of the
    /// carrier list whose profession is the last good of the tribe's job list that is not a soldier (the second carrier, the
    /// ox), one per soldier of the player under its profession.
    /// </summary>
    public void RecountStocks(Player player)
    {
        player.Stock.Clear();
        foreach (var b in depotBuildings)
            if (b.Owner == player.Index) AddStock(player, b);
        foreach (var b in casernBuildings)
            if (b.Owner == player.Index && !b.Definition.Depot) AddStock(player, b);
        player.MobileStock.Clear();
        if (TransportSys is { } transport)
            foreach (var p in transport.PackagesOf(player.Index))
                player.MobileStock.Add(p.Good.Id);
        if (!World.TryGetSystem<SettlerSystem>(out var settlers)) return;
        int carrierGood = -1;
        if (player.TribeDef is { } tribe)
            foreach (var job in tribe.Jobs)
                if (job.Definition is { SettlerType: not SettlerType.Soldier } && job.Entry?.Id is { } id) carrierGood = id;
        if (carrierGood != -1)
            foreach (var s in settlers.Of(SettlerType.Carrier))
                if (s.Player == player.Index && s.ProfessionId == carrierGood) player.MobileStock.Add(carrierGood);
        foreach (var s in settlers.Of(SettlerType.Soldier))
            if (s.Player == player.Index) player.MobileStock.Add(s.ProfessionId);

        static void AddStock(Player player, Building b)
        {
            var stock = b.OutputStock;
            for (int i = 0; i < stock.EntryCount; i++)
            {
                var (good, n) = stock.EntryAt(i);
                player.Stock.Add(good.Id, n);
            }
        }
    }

    /// <summary>
    /// <c>GameQueryHelper::CountPlayerBuildingsOfType(player, type)</c> S 00532e70 (players-victory.md §3.9 step 4): over the
    /// village's buildings in vector order, a building of the player counts when its type is <paramref name="type"/>, or when its
    /// type is a territory building, its tribe at placement differs from the player's and its size mask equals that of
    /// <paramref name="type"/>; finished buildings (both remaining amounts at most 0) go to the first count, the others to the
    /// second.
    /// </summary>
    public (int Finished, int Unfinished) CountPlayerBuildingsOfType(Player player, RegistryEntry type)
    {
        int finished = 0, unfinished = 0;
        int size = (type.Definition as BuildingDef)?.Size ?? -1;
        foreach (var b in buildings)
        {
            if (b.Owner != player.Index) continue;
            bool counts = b.Type == type
                || b.Definition.Military.TerritoryBuilding && (b.Tribe?.Id ?? -1) != player.TribeId && b.Definition.Size == size;
            if (!counts) continue;
            if (b.Finished) finished++;
            else unfinished++;
        }
        return (finished, unfinished);
    }
}
