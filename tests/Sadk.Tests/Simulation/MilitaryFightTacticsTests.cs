using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The piece <c>military.fight</c> (<see cref="IFightTactics"/>, docs/remake/mod-api.md api-30): core.game's is the original's
/// fight and records nothing; a mod's layer over it is asked at every decision of a battle (the target kind and the scores and
/// the group plans of the assignment pass S 00577ec0, the cells S 00572810, S 00572ab0, S 005728e0, S 00572130, leaving
/// S 0065b780) and decides: a group plan of one soldier against one target keeps every group at one member.
/// </summary>
public sealed class MilitaryFightTacticsTests(ITestOutputHelper output)
{
    internal static SimulationSource Mod(params Type[] types) => SimulationSource.Of("test", types);

    [Fact]
    public void CoreGameRegistersTheFightAndRecordsNothing()
    {
        var c = SimKit.Catalog(SimKit.CoreGame);
        var (only, implementation) = Assert.Single(c.Named.Registry(MilitaryNames.FightRegistry)!.Entries);
        Assert.Equal(MilitaryNames.Fight, only);
        Assert.Equal("core.game", implementation.Owner);
        Assert.Equal(typeof(FightTactics), implementation.Type);
        Assert.Null(c.Named.Record);
        var military = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<MilitarySystem>();
        Assert.IsType<FightTactics>(military.Tactics);
    }

    [Fact]
    public void AModsFightStacksOverTheBaseAndTheMatchRecordsIt()
    {
        var c = SimKit.Catalog(SimKit.CoreGame, Mod(typeof(ProbeFightTactics), typeof(FightTacticsProbe)));
        Assert.Empty(c.Diagnostics.Errors);
        var military = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<MilitarySystem>();
        Assert.IsType<ProbeFightTactics>(military.Tactics);
        Assert.Contains(c.Named.Record!, r => r.Name == $"{MilitaryNames.FightRegistry}:{MilitaryNames.Fight}"
            && r.Implementation.Contains(typeof(ProbeFightTactics).FullName!) && r.Implementation.Contains(typeof(FightTactics).FullName!));
    }

    /// <summary>
    /// Player 1's guard house of swords at (62, 56), player 0's two at (52, 56) and (53, 60), each on a street to its castle, both
    /// players gods, run until all three are garrisoned; the test mod's types loaded. Null without the converted data.
    /// </summary>
    internal static (World World, Building Target, List<Building> Own)? Garrisoned(params Type[] types)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0, 1 } },
            MatchKit.Catalog(Mod(types)));
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var net = world.System<StreetNetSystem>();
        Building Place(int player, MapPos centre, Func<MapPos, bool>? accept = null)
        {
            var entry = world.Registry!.Get(BaseKinds.Building, "guardHouse");
            var q = world.System<MapSystem>().Query;
            foreach (var cell in Enumerable.Range(0, 5).SelectMany(d => d == 0 ? new[] { centre } : HexGrid.Ring(centre, d)))
                if ((accept is null || accept(cell)) && q.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, cell, player)
                    && world.Execute(new PlaceBuilding(entry.OriginalId!.Value, cell.X, cell.Y), player).Accepted)
                {
                    var b = village.Buildings.Last(b => b.Owner == player);
                    var flag = net.FlagById(b.EntranceFlag)!.Cell;
                    var castle = net.FlagById(village.Buildings.First(c => c.Owner == player).EntranceFlag)!.Cell;
                    Assert.True(world.Execute(new StartStreet(flag.X, flag.Y, false), player).Accepted);
                    Assert.True(world.Execute(new ExtendStreet(castle.X, castle.Y), player).Accepted);
                    return b;
                }
            throw new InvalidOperationException($"no guard house of player {player} near {centre}");
        }
        var target = Place(1, new MapPos(62, 56));
        var own = new List<Building>();
        foreach (var centre in new[] { new MapPos(52, 56), new MapPos(53, 60) })
            own.Add(Place(0, centre, c => own.All(o => HexGrid.Distance(o.Cell, c) >= 3)));
        bool Full(Building b) => b.Military.Garrison.Count == military.Garrisons.WantedGarrison(b)
            && b.Military.Garrison.All(id => military.SoldierById(id) is { } s && military.IsPresentInBuilding(s, true));
        for (int i = 0; i < 8000 && !(own.All(Full) && Full(target)); i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        Assert.True(own.All(Full) && Full(target), "the guard houses did not fill");
        return (world, target, own);
    }

    // the scene, then player 0's attack with every soldier; returns the world after the first strike, with the largest attacker
    // group seen
    (World World, int LargestGroup, FightTacticsProbe Probe)? Battle(bool singles)
    {
        if (Garrisoned(typeof(ProbeFightTactics), typeof(FightTacticsProbe)) is not { } scene) return null;
        var (world, target, _) = scene;
        var probe = world.System<FightTacticsProbe>();
        probe.Singles = singles;
        var military = world.System<MilitarySystem>();
        bool strike = false;
        void Run(int ticks, Func<bool>? until = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                foreach (var e in world.TakeEvents())
                    if (e is StrikeLanded) strike = true;
                if (until?.Invoke() == true) return;
            }
        }
        Assert.Equal(0, military.AttackDispatch.Availability(0, target, true));
        Assert.True(world.Execute(new StartAttack(target.Id.Value, 1f), 0).Accepted);
        int largest = 0;
        Run(4000, () =>
        {
            foreach (var g in military.Groups)
                if (g.Side == 0) largest = Math.Max(largest, g.Members.Count);
            return strike;
        });
        Assert.True(strike, "no strike landed");
        return (world, largest, probe);
    }

    [Heavy]
    [Fact]
    public void AModsFightIsAskedInABattleAndItsGroupPlanDecides()
    {
        if (Battle(false) is not { } plain || Battle(true) is not { } singles) return;
        output.WriteLine($"asked: {string.Join(", ", plain.Probe.Asked.Select(kv => $"{kv.Key} {kv.Value}"))}; largest group {plain.LargestGroup}");
        output.WriteLine($"singles asked: {string.Join(", ", singles.Probe.Asked.Select(kv => $"{kv.Key} {kv.Value}"))}; largest group {singles.LargestGroup}");
        foreach (var step in new[] { nameof(IFightTactics.TargetKind), nameof(IFightTactics.Score), nameof(IFightTactics.GroupPlan),
                     nameof(IFightTactics.GroupCell), nameof(IFightTactics.FightCell), nameof(IFightTactics.ShouldLeave) })
            Assert.True(plain.Probe.Asked.GetValueOrDefault(step) > 0, $"{step} was not asked");
        // four swordsmen against two: the original's plan makes groups of two; the mod's plan keeps them at one
        Assert.Equal(2, plain.LargestGroup);
        Assert.Equal(1, singles.LargestGroup);
    }
}
