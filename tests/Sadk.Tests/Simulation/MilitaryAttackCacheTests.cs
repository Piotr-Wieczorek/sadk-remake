using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The transient path cache of the attack menu's queries (<c>MilitaryAttack_GetCachedPathLength</c> S 00575b70 with
/// persistent = 0: <c>GetAttackAvailability</c> S 005759f0, the slider's counts S 00575fd0 and its minimum S 00575f00) is filled
/// only by the questions one machine's interface asks for its own player: it is in neither the checksum nor the state hash, so a
/// query changes neither the state hash nor the military's part of the lockstep check (<see cref="World.ComputeNetTickCheck"/>).
/// MP_2P_steinfjord: a garrisoned guard house of player 0 at (52, 56) in reach of the enemy castle at (68, 56).
/// </summary>
public sealed class MilitaryAttackCacheTests(ITestOutputHelper output)
{
    static readonly MapPos GuardHouse = new(52, 56), EnemyCastle = new(68, 56);

    static World? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var guardHouse = world.Registry!.Get(Sadk.Engine.Content.BaseKinds.Building, "guardHouse");
        Assert.True(world.Execute(new PlaceBuilding(guardHouse.OriginalId!.Value, GuardHouse.X, GuardHouse.Y), 0).Accepted);
        Assert.True(world.Execute(new StartStreet(52, 55, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(46, 55), 0).Accepted);
        for (int i = 0; i < 1500; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        Assert.Equal(2, world.System<VillageSystem>().BuildingAt(GuardHouse)!.Military.Garrison.Count);
        return world;
    }

    static uint Checksum(SimSystem system)
    {
        var w = new ChecksumWriter();
        system.WriteChecksum(w);
        return w.Value;
    }

    [Fact]
    public void TheMenusAttackQueriesLeaveTheStateHashAndTheLockstepCheckAsTheyWere()
    {
        if (Open() is not { } world) return;
        var military = world.System<MilitarySystem>();
        var castle = world.System<VillageSystem>().BuildingAt(EnemyCastle)!;
        int part = world.CheckParts.ToList().IndexOf(military.Id);
        Assert.True(part >= 0);
        var (state, partHash, checksum) = (world.ComputeStateHash(), world.ComputePartHash(part), Checksum(military));
        Assert.Empty(military.AttackDispatch.TransientCache.Lengths);

        // the attack button, the slider's minimum and its counts, as the menu asks them
        Assert.Equal(0, military.Availability(0, castle.Id));
        float min = military.MinAttackerFraction(0, castle.Id);
        var (sword, bow) = military.CountAttackersByKind(0, castle.Id, 1f, true);
        output.WriteLine($"min fraction {min}, sword {sword}, bow {bow}; {military.AttackDispatch.TransientCache.Lengths.Count} path lengths cached");
        Assert.True(sword + bow > 0);
        Assert.NotEmpty(military.AttackDispatch.TransientCache.Lengths);

        Assert.Equal(state, world.ComputeStateHash());
        Assert.Equal(partHash, world.ComputePartHash(part));
        Assert.Equal(checksum, Checksum(military));
    }
}
