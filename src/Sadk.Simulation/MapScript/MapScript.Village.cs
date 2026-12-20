using Core.Game.Statistics;
using Core.Game.Transport;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// Buildings, streets and goods. A building is the simulation's own (<see cref="Building"/>): what the functions here do not offer, its
/// members and the village's do. One kept over several ticks is kept by its <c>Id</c> (<c>World.Building(id)</c>): it may be gone.
/// </para>
/// </remarks>
public abstract partial class MapScript
{
    VillageSystem? Village => System<VillageSystem>();

    /// <summary>
    /// The building that stands on the cell (its own cell, not one of those it covers), or null.
    /// </summary>
    public Building? BuildingAt(MapPos cell) => World.BuildingAt(OnMap(cell));

    /// <summary>
    /// The player's finished buildings, oldest first; of one type when <paramref name="type"/> names it.
    /// </summary>
    public IReadOnlyList<Building> Buildings(int player, string? type = null)
    {
        int? id = type is null ? null : BuildingEntry(type).Id;
        return PlayerOf(player) is null || Village is not { } village ? Array.Empty<Building>()
            : village.Buildings.Where(b => b.Owner == player && b.Finished && (id is null || b.Type?.Id == id)).ToList();
    }

    /// <summary>
    /// The player's buildings that still are built, oldest first; of one type when <paramref name="type"/> names it.
    /// </summary>
    public IReadOnlyList<Building> BuildingSites(int player, string? type = null)
    {
        int? id = type is null ? null : BuildingEntry(type).Id;
        return PlayerOf(player) is null || Village is not { } village ? Array.Empty<Building>()
            : village.Buildings.Where(b => b.Owner == player && !b.Finished && (id is null || b.Type?.Id == id)).ToList();
    }

    /// <summary>
    /// How many finished buildings the player has; of one type when <paramref name="type"/> names it.
    /// </summary>
    public int CountBuildings(int player, string? type = null) => Buildings(player, type).Count;

    /// <summary>
    /// How many buildings that claim land the player has, finished or not: the castle, the guard houses, the harbours with soldiers.
    /// A player without one is beaten.
    /// </summary>
    public int CountMilitaryBuildings(int player) => PlayerOf(player) is null ? 0 : Village?.TerritoryBuildings.Count(b => b.Owner == player) ?? 0;

    /// <summary>
    /// The player still has a headquarters.
    /// </summary>
    public bool HasCastle(int player) => PlayerOf(player) is not null && System<VictorySystem>()?.FindHeadquarters(player) is not null;

    /// <summary>
    /// The mean productivity of the player's buildings of a type, 0 to 100.
    /// </summary>
    public int Productivity(int player, string type) =>
        PlayerOf(player) is null ? 0 : (int)(Village?.AverageProductivity(player, BuildingEntry(type)) ?? 0f);

    /// <summary>
    /// Whether the player holds land on the continent the cell lies on: a manned building that claims it.
    /// </summary>
    public bool IsMilitaryOnContinent(int player, MapPos cell) =>
        PlayerOf(player) is not null && MapOperations.MilitaryBuildingOn(World, player, Continent(cell));

    /// <summary>
    /// Sets a finished building on the map without asking whether there is room: nobody works in it, and no soldiers claim its land
    /// (<see cref="BuildManned"/>). Null where the game could not set it.
    /// </summary>
    public Building? Build(int player, string type, MapPos at)
    {
        var entry = BuildingEntry(type);
        return PlayerOf(player) is { } owner ? MapOperations.CreateBuilding(World, owner, entry, OnMap(at)) : null;
    }

    /// <summary>
    /// <see cref="Build"/> with the people in it: its worker, or three soldiers for a building that claims land, which it does at once.
    /// </summary>
    /// <param name="player">the owner</param>
    /// <param name="type">the building's type</param>
    /// <param name="at">its cell</param>
    /// <param name="soldier">the soldiers of a building that claims land, a good of the player's tribe; needed for such a building only</param>
    public Building? BuildManned(int player, string type, MapPos at, string? soldier = null)
    {
        var entry = BuildingEntry(type);
        if (entry.Definition is BuildingDef { Military.TerritoryBuilding: true } && soldier is null)
            throw new ArgumentException($"\"{type}\" claims land: name the soldiers that hold it, BuildManned(player, \"{type}\", cell, soldier)");
        var good = soldier is null ? null : GoodEntry(soldier);
        return PlayerOf(player) is { } owner ? MapOperations.CreateMannedBuilding(World, owner, entry, OnMap(at), () => good!) : null;
    }

    /// <summary>
    /// Takes a building away; what it holds lies about for a while, as after a fire.
    /// </summary>
    public void Destroy(Building building)
    {
        if (Village is { } village && village.ById(building.Id) == building) village.RemoveBuilding(building, true);
    }

    /// <summary>
    /// <see cref="Destroy(Building)"/> for every building of the player in the rectangle of two corners.
    /// </summary>
    public void DestroyBuildings(int player, MapPos corner, MapPos opposite)
    {
        if (PlayerOf(player) is null || Village is not { } village) return;
        foreach (var c in MapOperations.Rectangle(OnMap(corner), OnMap(opposite)))
            if (village.BuildingAt(c) is { } b && b.Owner == player) village.RemoveBuilding(b, true);
    }

    /// <summary>
    /// Hands a finished building to another player, as if it had been conquered.
    /// </summary>
    public void GiveBuilding(Building building, int toPlayer)
    {
        if (PlayerOf(toPlayer) is not null && building.Finished && Village is { } village && village.ById(building.Id) == building)
            village.ConquerBuilding(building, toPlayer);
    }

    /// <summary>
    /// Switches the production of a building on or off, as its player can; nothing for a building that produces no goods.
    /// </summary>
    public void SetProduction(Building building, bool on)
    {
        if (!building.Finished || building.Definition.Production.Product.Good?.Entry is null || building.Definition.Military.Catapult) return;
        if (building.ProductionEnabled != on) Village?.SetProductionEnabled(building, on);
    }

    /// <summary>
    /// A land street between two flags of the player; the game finds its way. False when there is none.
    /// </summary>
    public bool BuildStreet(int player, MapPos from, MapPos to) =>
        PlayerOf(player) is not null && MapOperations.CreateStreet(World, player, OnMap(from), OnMap(to)) is not null;

    /// <summary>
    /// How many pieces of street the player has, from flag to flag.
    /// </summary>
    public int CountStreets(int player) => PlayerOf(player) is null ? 0 : System<Net.StreetNetSystem>()?.Streets(player).Count ?? 0;

    /// <summary>
    /// The building type may not be built by the player until <see cref="AllowBuilding"/>. Saved with the match.
    /// </summary>
    public void ForbidBuilding(int player, string type) => SetLock(player, PlayerLocks.Buildings, BuildingEntry(type).Id, true);

    /// <summary>
    /// Ends <see cref="ForbidBuilding"/>.
    /// </summary>
    public void AllowBuilding(int player, string type) => SetLock(player, PlayerLocks.Buildings, BuildingEntry(type).Id, false);

    /// <summary>
    /// The player trains no soldiers of this kind until <see cref="AllowSoldier"/>. Saved with the match.
    /// </summary>
    public void ForbidSoldier(int player, string soldier) => SetLock(player, PlayerLocks.Jobs, GoodEntry(soldier).Id, true);

    /// <summary>
    /// Ends <see cref="ForbidSoldier"/>.
    /// </summary>
    public void AllowSoldier(int player, string soldier) => SetLock(player, PlayerLocks.Jobs, GoodEntry(soldier).Id, false);

    /// <summary>
    /// The locks the script set: the player entries' own maps (<see cref="PlayerLocks"/>) are not saved, which the original's scripts
    /// answer by setting them again in <c>onLoaded</c>; here the script's state brings them back.
    /// </summary>
    [Saved(Name = "core.locks")]
    List<MapScriptLock> locks = new();

    void SetLock(int player, int category, int id, bool locked)
    {
        if (PlayerOf(player) is null) return;
        locks.RemoveAll(l => l.Player == player && l.Category == category && l.Id == id);
        if (locked) locks.Add(new MapScriptLock { Player = player, Category = category, Id = id });
        if (locked) Script.Locks.Lock(player, category, id);
        else Script.Locks.Unlock(player, category, id);
    }

    internal void RestoreLocks()
    {
        locks ??= new();
        foreach (var l in locks) Script.Locks.Restore(l.Player, l.Category, l.Id);
    }

    // ── Goods ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// How many of a good lie in the player's stores, as the game's own lists count it: about once a second. Soldiers, tools and
    /// workers are goods too.
    /// </summary>
    public int CountGoods(int player, string good)
    {
        int id = GoodEntry(good).Id;
        return PlayerOf(player)?.Stock.CountOf(id) ?? 0;
    }

    /// <summary>
    /// How many of a good are under way for the player: carried, on flags, and the soldiers outside of stores.
    /// </summary>
    public int CountGoodsUnderWay(int player, string good)
    {
        int id = GoodEntry(good).Id;
        return PlayerOf(player)?.MobileStock.CountOf(id) ?? 0;
    }

    /// <summary>
    /// How many of a good the player has produced since the match began, as the statistics show it; 0 for a good they keep no count of.
    /// </summary>
    public int CountProduced(int player, string good)
    {
        var entry = GoodEntry(good);
        return PlayerOf(player) is not null && System<StatisticsSystem>()?[player].History(entry) is { Count: > 0 } h ? h[^1] : 0;
    }

    /// <summary>
    /// Puts goods into the player's first store; false when the player has none.
    /// </summary>
    public bool GiveGoods(int player, string good, int amount)
    {
        var entry = GoodEntry(good);
        if (PlayerOf(player) is null || Village?.FirstFinishedDepot(player) is not { } depot) return false;
        depot.OutputStock.AddEntry(entry, amount);
        return true;
    }

    /// <summary>
    /// Puts goods into this store; false for a building that is none.
    /// </summary>
    public bool GiveGoods(Building store, string good, int amount)
    {
        var entry = GoodEntry(good);
        if (!store.Definition.Depot) return false;
        store.OutputStock.AddEntry(entry, amount);
        return true;
    }

    /// <summary>
    /// Takes goods out of the player's stores, one store after the other.
    /// </summary>
    /// <returns>how many there were to take, at most <paramref name="amount"/></returns>
    public int TakeGoods(int player, string good, int amount)
    {
        var entry = GoodEntry(good);
        return PlayerOf(player) is null ? 0 : MapOperations.RemoveGoods(World, player, entry, amount);
    }

    /// <summary>
    /// Empties the player's first store.
    /// </summary>
    public void ClearGoods(int player)
    {
        if (PlayerOf(player) is not null) Village?.FirstFinishedDepot(player)?.OutputStock.Clear();
    }

    /// <summary>
    /// Takes half of each good out of the player's first store.
    /// </summary>
    public void HalveGoods(int player)
    {
        if (PlayerOf(player) is null || Village?.FirstFinishedDepot(player) is not { } depot || World.Registry is not { } registry) return;
        // [original-bug] S 005b0d90: pl_halfResources halves the counts and leaves the store's unit total as it was; here the units go
        foreach (var good in registry.Entries(BaseKinds.Good))
            if (depot.OutputStock.GetCount(good) is > 0 and var n) depot.OutputStock.RemoveEntry(good, n - n / 2);
    }
}

/// <summary>
/// One lock of the script (<see cref="MapScript.ForbidBuilding"/>, <see cref="MapScript.ForbidSoldier"/>).
/// </summary>
sealed class MapScriptLock
{
    [Saved] public int Player;
    [Saved] public int Category;
    [Saved] public int Id;
}
