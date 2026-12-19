using Core.Game;
using Core.Game.MapScript;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Values the original's save and lockstep checksum carry that no rule of the simulation reads, kept as the original keeps
/// them: a player stock's load flag, a building's list of the projectiles flying at it, the map script's path.
/// </summary>
public sealed class SaveFidelityTests
{
    static World Steinfjord()
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        world.TakeEvents();
        return world;
    }

    static World SavedAndLoaded(World world) =>
        World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(MatchKit.Host(world).Save(), MatchKit.Registry));

    // GoodStock.LoadFlag's setter is core.game's (a state no play reaches)
    static void SetLoadFlag(GoodStock stock, bool value) =>
        typeof(GoodStock).GetProperty(nameof(GoodStock.LoadFlag))!.SetValue(stock, value);

    /// <summary>
    /// <c>Player::Init</c> S 005bea90 sets the load flag of both stocks of an active player (<c>Player::Reset</c> S 005bea50
    /// leaves an inactive one's clear); <c>Stock::Store</c> S 00539850 saves it and <c>Player::StoreChecksum</c> S 005be6e0 hashes
    /// the goods stock's; <c>Stock::Load</c> S 00539fa0 takes the stored value, so a save written with the flag clear loads clear.
    /// </summary>
    [Fact]
    public void APlayersStocksKeepTheLoadFlagInitSetsThroughTheSaveAndTheChecksum()
    {
        if (!MatchKit.Available) return;
        var world = Steinfjord();
        var players = world.System<PlayerTable>();
        Assert.True(players[0].Active && players[0].Stock.LoadFlag && players[0].MobileStock.LoadFlag);
        var inactive = Enumerable.Range(0, PlayerTable.SlotCount).Select(i => players[i]).First(p => !p.Active);
        Assert.False(inactive.Stock.LoadFlag || inactive.MobileStock.LoadFlag);

        uint checksum = world.ComputeStateHash();
        var loaded = SavedAndLoaded(world);
        var p0 = loaded.System<PlayerTable>()[0];
        Assert.True(p0.Stock.LoadFlag && p0.MobileStock.LoadFlag);
        Assert.Equal(checksum, loaded.ComputeStateHash());

        SetLoadFlag(p0.Stock, false);
        Assert.NotEqual(checksum, loaded.ComputeStateHash());
        Assert.False(SavedAndLoaded(loaded).System<PlayerTable>()[0].Stock.LoadFlag);
    }

    /// <summary>
    /// A building's projectile references (+0x110): <c>Building::StoreForChecksum</c> S 0055c690 hashes them, the save keeps
    /// their order, and <c>ReferencesProjectile::Remove</c> S 0053dff0 erases the first match by moving the last entry into its
    /// place.
    /// </summary>
    [Fact]
    public void ABuildingsIncomingProjectilesAreHashedSavedInOrderAndErasedByMovingTheLast()
    {
        if (!MatchKit.Available) return;
        var world = Steinfjord();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 1);
        uint checksum = world.ComputeStateHash();
        castle.IncomingProjectiles.AddRange(new[] { new EntityId(9001), new EntityId(9002), new EntityId(9003) });
        Assert.NotEqual(checksum, world.ComputeStateHash());
        ProjectileList.RemoveReference(castle.IncomingProjectiles, new EntityId(9001));
        Assert.Equal(new[] { new EntityId(9003), new EntityId(9002) }, castle.IncomingProjectiles);
        ProjectileList.RemoveReference(castle.IncomingProjectiles, new EntityId(4711));
        Assert.Equal(2, castle.IncomingProjectiles.Count);

        uint withRefs = world.ComputeStateHash();
        var loaded = SavedAndLoaded(world);
        var again = loaded.System<VillageSystem>().ById(castle.Id)!;
        Assert.Equal(new[] { new EntityId(9003), new EntityId(9002) }, again.IncomingProjectiles);
        Assert.Equal(withRefs, loaded.ComputeStateHash());
    }

    /// <summary>
    /// <c>GameFile_LoadMap</c> S 005aa7b0: the map path of the stored type (the request's for a save's stored type, or a
    /// campaign request) and the map's name, its extension replaced by <c>.lua</c>; as the original's saves carry it
    /// (<c>[data]\maps\campaignMaps\C01.lua</c>, <c>[data]\maps\freeGameMaps\Gold Henge.lua</c>).
    /// </summary>
    [Theory]
    [InlineData(MapTypes.Campaign, MapTypes.Campaign, "C01", @"[data]\maps\campaignMaps\C01.lua")]
    [InlineData(MapTypes.FreeGame, MapTypes.FreeGame, "Gold Henge", @"[data]\maps\freeGameMaps\Gold Henge.lua")]
    [InlineData(MapTypes.Campaign, MapTypes.Save, "C06", @"[data]\maps\campaignMaps\C06.lua")]
    [InlineData(MapTypes.FreeGame, MapTypes.Campaign, "C02", @"[data]\maps\campaignMaps\C02.lua")]
    [InlineData(MapTypes.CampaignA2m, MapTypes.CampaignA2m, "C11", @"[data]\maps\campaignMaps\C11.lua")]
    [InlineData(MapTypes.Tutorial, MapTypes.Tutorial, "t.1", @"[data]\maps\tutorialMaps\t.1.lua")]
    [InlineData(MapTypes.Save, MapTypes.Save, "x", @"\SAdK\saves\x.lua")]
    public void TheMapScriptsPathIsTheOriginalsMapPathWithTheLuaExtension(int stored, int request, string name, string path) =>
        Assert.Equal(path, MapScriptSystem.OriginalScriptPath(stored, request, name));
}
