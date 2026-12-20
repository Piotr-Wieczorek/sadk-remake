using Core.Game;
using Core.Game.Logic;
using Core.Game.MapScript;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A map script's job locks (<c>menu.lockJob</c>, lock map 3 of the player entry; players-victory.md §3.10): the soldier
/// training asks them for the building's owner (<c>Player::IsLocked(owner, 3, good)</c> S 005be970) when a slot would start
/// (<c>VillageSoldierTrainingSlot_CanStart</c> S 00569cb0) and when the promotion looks for a soldier
/// (<c>SoldierUpgrade::FindUpgradableSoldier</c> S 005698a0).
/// </summary>
public sealed class JobLockTests
{
    [Fact]
    public void ALockedSoldierIsNeitherTrainedNorPromotedForItsOwner()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var village = world.System<VillageSystem>();
        var config = village.MilitaryConfig;
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        var level0 = SoldierTable.GetSoldier(config, tribe, 0, 0)!.Entry!;

        var locks = new PlayerLocks();
        var owner = new JobLocks(locks, 0);
        var training = new SoldierTraining(castle, config, tribe);
        var input = new Stock();
        input.AddList(((GoodDef)level0.Definition!).Costs);
        var output = new Stock();
        output.AddOne(level0);
        Assert.True(training.Slots[0].CanStart(input, owner));
        Assert.Same(level0, SoldierUpgrade.FindUpgradableSoldier(config, tribe, output, 0, owner));

        locks.Lock(0, PlayerLocks.Jobs, level0.Id);
        Assert.False(training.Slots[0].CanStart(input, owner));
        Assert.Null(SoldierUpgrade.FindUpgradableSoldier(config, tribe, output, 0, owner));
        // another player's lock map, and the building lock category, are not asked
        Assert.True(training.Slots[0].CanStart(input, new JobLocks(locks, 1)));
        locks.Unlock(0, PlayerLocks.Jobs, level0.Id);
        locks.Lock(0, PlayerLocks.Buildings, level0.Id);
        Assert.True(training.Slots[0].CanStart(input, owner));
        // no lock maps at all: nothing is locked
        Assert.True(training.Slots[0].CanStart(input, default));
    }

    [Fact]
    public void TheVillageAsksTheMapScriptsLocksForTheBuildingsOwner()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var locks = village.JobLocksOf(castle);
        Assert.Equal(0, locks.Player);
        if (world.TryGetSystem<MapScriptSystem>(out var script)) Assert.Same(script.Locks, locks.Locks);
        else Assert.Null(locks.Locks);
    }

    /// <summary>
    /// A mod's locks are saved with the players (the player's tail, only while the player has a lock) and are in the state hash:
    /// a load has them back without announcing them, the reloaded save is byte-equal, and the hash of a world whose locks were all
    /// lifted again equals the hash of one that never had one; a save without locks (as from before they were saved) loads with
    /// none.
    /// </summary>
    [Fact]
    public void AModsLocksAreSavedWithThePlayersAndHashed()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var plain = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var table = world.System<PlayerTable>();
        var village = world.System<VillageSystem>();
        var tower = village.Buildings.First(b => b.Owner == 0).Type!;
        var soldier = SoldierTable.GetSoldier(village.MilitaryConfig, table[1].Tribe!, 0, 0)!.Entry!;
        Assert.Equal(plain.ComputeStateHashes(), world.ComputeStateHashes());
        byte[] unlocked = world.Save(world.CurrentClock);

        table.Locks.Lock(0, PlayerLocks.Buildings, tower.Id);
        table.Locks.Lock(1, PlayerLocks.Jobs, soldier.Id);
        table.Locks.Lock(1, PlayerLocks.Buildings, tower.Id);
        if (world.TryGetSystem<MapScriptSystem>(out var script)) Assert.Same(table.Locks, script.Locks);
        Assert.NotEqual(plain.ComputeStateHashes(), world.ComputeStateHashes());

        byte[] save = world.Save(world.CurrentClock);
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));
        var locks = loaded.System<PlayerTable>().Locks;
        Assert.True(locks.IsLocked(0, PlayerLocks.Buildings, tower.Id));
        Assert.True(locks.IsLocked(1, PlayerLocks.Jobs, soldier.Id));
        Assert.True(locks.IsLocked(1, PlayerLocks.Buildings, tower.Id));
        Assert.False(locks.IsLocked(0, PlayerLocks.Jobs, soldier.Id));
        Assert.DoesNotContain(loaded.TakeEvents(), e => e is PlayerLockChanged);
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());

        // every lock lifted: the world hashes and saves as one that never had a lock
        locks.Unlock(0, PlayerLocks.Buildings, tower.Id);
        locks.Unlock(1, PlayerLocks.Jobs, soldier.Id);
        locks.Unlock(1, PlayerLocks.Buildings, tower.Id);
        Assert.Equal(plain.ComputeStateHashes(), loaded.ComputeStateHashes());
        Assert.Equal(unlocked, loaded.Save(loaded.CurrentClock));

        // a save without locks loads with none
        var none = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(unlocked, MatchKit.Registry));
        Assert.Empty(none.System<PlayerTable>().Locks.Locked(0, PlayerLocks.Buildings));
        Assert.Empty(none.System<PlayerTable>().Locks.Locked(1, PlayerLocks.Jobs));
    }
}
