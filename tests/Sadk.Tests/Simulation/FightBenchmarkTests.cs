using System.Diagnostics;
using System.Reflection;
using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A measurement, not a check: the cost of a battle's ticks and of the fight's assignment pass (<c>FightAssigner::Update</c>
/// S 00577ec0) on a fixed scene, for comparing two builds of the military (docs/remake/mod-api.md §7, hot paths). Player 0
/// attacks player 1's tower and its helper on MP_2P_steinfjord from three towers or guard houses, one of them and the helper of
/// bowmen, both players gods; from the first strike the next <see cref="Ticks"/> ticks are timed (the whole tick, the military's
/// and the settlers' update) and before them the assignment pass of the fight is run <see cref="AssignCalls"/> times on the
/// scene of the first strike. It appends one line to the file <c>SADK_FIGHT_BENCH</c> names and does nothing without it. Run it in Release,
/// one build after the other, several times each, and compare the ratios of runs next to each other.
/// </summary>
public sealed class FightBenchmarkTests(ITestOutputHelper output)
{
    const int Ticks = 600, AssignCalls = 4000;

    [Heavy]
    [Fact]
    public void ABattlesTicksAndItsAssignmentPass()
    {
        if (Environment.GetEnvironmentVariable("SADK_FIGHT_BENCH") is not { Length: > 0 } file || !MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0, 1 } });
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var net = world.System<StreetNetSystem>();
        world.TakeEvents();
        // a tower where one fits, else a guard house
        Building Place(int player, MapPos centre, int max, Func<MapPos, bool>? accept = null)
        {
            var q = world.System<MapSystem>().Query;
            foreach (var type in new[] { "tower", "guardHouse" })
            {
                var entry = world.Registry!.Get(BaseKinds.Building, type);
                foreach (var cell in Enumerable.Range(0, max + 1).SelectMany(d => d == 0 ? new[] { centre } : HexGrid.Ring(centre, d)))
                {
                    if (accept is not null && !accept(cell)) continue;
                    if (!q.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, cell, player)) continue;
                    if (!world.Execute(new PlaceBuilding(entry.OriginalId!.Value, cell.X, cell.Y), player).Accepted) continue;
                    return village.Buildings.Last(b => b.Owner == player);
                }
            }
            throw new InvalidOperationException($"no military building of player {player} near {centre}");
        }
        void Connect(int player, Building b, Building to)
        {
            var flag = net.FlagById(b.EntranceFlag)!;
            Assert.True(world.Execute(new StartStreet(flag.Cell.X, flag.Cell.Y, false), player).Accepted);
            var target = net.FlagById(to.EntranceFlag)!.Cell;
            Assert.True(world.Execute(new ExtendStreet(target.X, target.Y), player).Accepted);
        }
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
        var castle0 = village.Buildings.First(b => b.Owner == 0);
        var castle1 = village.Buildings.First(b => b.Owner == 1);
        var guard = Place(1, new MapPos(62, 56), 6);
        Connect(1, guard, castle1);
        var helper = Place(1, new MapPos(64, 52), 5, c => HexGrid.Distance(c, guard.Cell) >= 4);
        Connect(1, helper, castle1);
        var own = new List<Building>();
        foreach (var centre in new[] { new MapPos(52, 56), new MapPos(53, 60), new MapPos(53, 52) })
        {
            var b = Place(0, centre, 4, c => own.All(o => HexGrid.Distance(o.Cell, c) >= 3));
            Connect(0, b, castle0);
            own.Add(b);
        }
        bool Full(Building b) => b.Military.Garrison.Count == military.Garrisons.WantedGarrison(b)
            && b.Military.Garrison.All(id => military.SoldierById(id) is { } s && military.IsPresentInBuilding(s, true));
        bool AllKind(Building b, int kind) => b.Military.Garrison.All(id => military.SoldierById(id)?.SoldierKind == kind);
        Run(4000, () => own.All(Full) && Full(guard) && Full(helper));
        Assert.True(world.Execute(new ToggleSoldierKind(own[2].Id.Value), 0).Accepted);
        Assert.True(world.Execute(new ToggleSoldierKind(helper.Id.Value), 1).Accepted);
        Run(6000, () => own.All(Full) && Full(guard) && Full(helper) && AllKind(own[2], 1) && AllKind(helper, 1));
        Assert.True(world.Execute(new StartAttack(guard.Id.Value, 1f), 0).Accepted);
        Run(3000, () => strike);
        Assert.True(strike, "no strike landed");
        int startTick = world.Tick;

        // the assignment pass on the scene at the first strike: FightAssigner.Assign(Fight), bound once
        var fight = military.Fights[0];
        int soldiers = fight.Sides[0].Soldiers.Count + fight.Sides[1].Soldiers.Count, groups = military.Groups.Count;
        var assign = (Action<Fight>)typeof(FightAssigner).GetMethod("Assign", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, new[] { typeof(Fight) })!
            .CreateDelegate(typeof(Action<Fight>), military.FightAssigner);
        for (int i = 0; i < 200; i++) assign(fight);
        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var assignClock = Stopwatch.StartNew();
        for (int i = 0; i < AssignCalls; i++) assign(fight);
        assignClock.Stop();
        long assignBytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;

        // the battle's next ticks
        world.MeasureSystems = true;
        int militaryIndex = IndexOf(world, typeof(MilitarySystem)), settlersIndex = IndexOf(world, typeof(SettlerSystem));
        long militaryTicks = 0, settlersTicks = 0;
        bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < Ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
            militaryTicks += world.SystemTimes[militaryIndex];
            settlersTicks += world.SystemTimes[settlersIndex];
        }
        clock.Stop();
        long tickBytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        world.MeasureSystems = false;

        double ms(long t) => t * 1000.0 / Stopwatch.Frequency;
        string line = FormattableString.Invariant(
            $"from {startTick} {Ticks} ticks {clock.Elapsed.TotalMilliseconds:F1} ms, military {ms(militaryTicks):F1} ms, settlers {ms(settlersTicks):F1} ms, {tickBytes / Ticks} B/tick; left {military.Fights.Sum(f => f.Sides[0].Soldiers.Count + f.Sides[1].Soldiers.Count)}; assign at {soldiers} soldiers, {groups} groups {AssignCalls} x {assignClock.Elapsed.TotalMilliseconds * 1000 / AssignCalls:F2} us, {assignBytes / AssignCalls} B/call; state {world.ComputeStateHash():x8}");
        output.WriteLine(line);
        File.AppendAllText(file, line + Environment.NewLine);
    }

    static int IndexOf(World world, Type type)
    {
        for (int i = 0; i < world.Systems.Count; i++)
            if (world.Systems[i].GetType() == type) return i;
        throw new InvalidOperationException($"no {type.Name}");
    }
}
