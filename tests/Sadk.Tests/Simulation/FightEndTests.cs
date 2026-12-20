using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Fights run to their end (military.md §3.6.1): a fight is deleted when its side lists and ship list are empty
/// (<c>Fight::IsActive</c> S 00571090, <c>MilitaryFightList_Update</c> S 00573a20), so every soldier bound to one must leave its
/// side list (<c>SoldierFightState::ReleaseAll</c> S 0065bfe0) on every path: death, entering a building, losing its home, the
/// soldier's destruction (<c>SoldierFightState::Destruct</c> S 0065c080).
/// </summary>
public sealed class FightEndTests(ITestOutputHelper output)
{
    sealed class Match(World world)
    {
        public World World { get; } = world;
        public VillageSystem Village => World.System<VillageSystem>();
        public MilitarySystem Military => World.System<MilitarySystem>();
        public readonly List<(int Tick, SimEvent Event)> Events = new();

        public void Run(int ticks, Func<bool>? until = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
                if (until?.Invoke() == true) return;
            }
        }

        public Building? Place(int player, string type, IEnumerable<MapPos> cells, Func<MapPos, bool>? accept = null)
        {
            var entry = World.Registry!.Get(BaseKinds.Building, type);
            var q = World.System<MapSystem>().Query;
            foreach (var cell in cells)
            {
                if (accept is not null && !accept(cell)) continue;
                if (!q.CanPlaceBuildingTypeAt((BuildingDef)entry.Definition!, cell, player)) continue;
                if (!World.Execute(new PlaceBuilding(entry.OriginalId!.Value, cell.X, cell.Y), player).Accepted) continue;
                return Village.BuildingAt(cell);
            }
            return null;
        }

        public bool Connect(int player, Building b, MapPos to)
        {
            var flag = World.System<StreetNetSystem>().FlagById(b.EntranceFlag)!;
            return World.Execute(new StartStreet(flag.Cell.X, flag.Cell.Y, false), player).Accepted
                && World.Execute(new ExtendStreet(to.X, to.Y), player).Accepted;
        }
    }

    static IEnumerable<MapPos> Around(MapPos centre, int max) =>
        Enumerable.Range(0, max + 1).SelectMany(d => d == 0 ? new[] { centre } : HexGrid.Ring(centre, d));

    string Describe(Match m, Fight f)
    {
        var lines = new List<string> { $"fight {f.Id} phase {m.Military.FightController.PhaseOf(f)} target {f.Target} ending {f.Ending} end {f.EndCountdown} start {f.StartCountdown}" };
        for (int side = 0; side < 2; side++)
            foreach (var id in f.Sides[side].Soldiers)
            {
                var s = m.Military.SoldierById(id);
                lines.Add(s is null
                    ? $"  side {side} {id}: GONE"
                    : $"  side {side} {id}: state 0x{s.State:x} hp {s.HitPoints} left {s.FightState.LeftFight} in {s.FightState.InFight} fightRef {(s.FightState.Fight == f)} home {s.Building} ship {s.Ship} cell {s.Cell} busy {s.Movement.IsBusy}");
            }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The scenarios: player 0 attacks player 1's guard house from one to three of its own; both are gods (complete buildings,
    /// garrisons from the headquarters). The variants interfere at a tick after the fight's start.
    /// </summary>
    [Heavy]
    [Fact]
    public void TwoArrowsLandingOnOneSoldierInOnePassCreditOneKill()
    {
        // MilitaryProjectile::Update S 00572fa0 lands a settler projectile on its target without asking its life points, and a
        // fallen soldier lets the projectiles flying at it go only in its own update (Soldier::Update S 0065a130 → S 00659400):
        // the second arrow of one pass hits a soldier that is down already. [original-bug] S 00659260 credits that hit a kill
        // again; core.game credits the fall once (one kill, one SoldierKilled)
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.Interest.Want<SoldierKilled>();
        void Step()
        {
            world.BeginTick();
            world.UpdateSystems();
        }
        Step();
        Step();
        var military = world.System<MilitarySystem>();
        var settlers = world.System<SettlerSystem>();
        var stats = world.System<Core.Game.Statistics.StatisticsSystem>();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var soldier = world.Registry!.Get(BaseKinds.Good, "good_soldierHalberd0");
        var victim = Assert.IsAssignableFrom<Soldier>(settlers.CreateSettler(0, castle.Entrance, soldier, false));
        var a = Assert.IsAssignableFrom<Soldier>(settlers.CreateSettler(1, castle.Entrance, soldier, false));
        var b = Assert.IsAssignableFrom<Soldier>(settlers.CreateSettler(1, castle.Entrance, soldier, false));
        victim.HitPoints = 1;
        world.TakeEvents();
        int kills = stats[1].KillCount;
        military.ProjectileList.Shoot(a, victim, false);
        military.ProjectileList.Shoot(b, victim, false);
        Step();
        var events = world.TakeEvents();
        Assert.Equal(2, events.OfType<StrikeLanded>().Count(e => e.Target == victim.Id));
        Assert.True(victim.HitPoints < 0);
        var fall = Assert.Single(events.OfType<SoldierKilled>());
        Assert.Equal((victim.Id, 1, a.Id), (fall.Victim, fall.KillerPlayer, fall.Killer));
        Assert.Equal(kills + 1, stats[1].KillCount);
    }

    [Theory]
    [InlineData("plain", 1, 0, 0)]
    [InlineData("plain", 3, 0, 0)]
    [InlineData("bowAttackers", 3, 1, 0)]
    [InlineData("bowDefenders", 3, 0, 1)]
    [InlineData("retreat", 3, 0, 0)]
    [InlineData("defenderDestroys", 3, 0, 0)]
    [InlineData("attackerHomeDestroyed", 3, 0, 0)]
    [InlineData("attackerHomeDestroyedEarly", 3, 0, 0)]
    [InlineData("defenderHelperHomeDestroyed", 3, 0, 0)]
    [InlineData("soldiersRemoved", 3, 0, 0)]
    [InlineData("attackersRemoved", 3, 0, 0)]
    [InlineData("twoFights", 3, 0, 0)]
    [InlineData("counter", 3, 0, 0)]
    [InlineData("castle", 3, 0, 0)]
    public void AFightEnds(string variant, int attackerBuildings, int attackerKind, int defenderKind)
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var m = new Match(MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = variant == "castle" ? new[] { 0 } : new[] { 0, 1 } }));
        const string type = "guardHouse";
        m.World.TakeEvents();
        // the military's moments, made while wanted (docs/remake/mod-api.md M5, api-27)
        m.World.Interest.Want<AttackStarted>();
        m.World.Interest.Want<SoldierKilled>();
        m.World.Interest.Want<BuildingConquered>();
        var net = m.World.System<StreetNetSystem>();
        var castle0 = m.Village.Buildings.First(b => b.Owner == 0);
        var castle1 = m.Village.Buildings.First(b => b.Owner == 1);
        var guard1 = variant == "castle" ? castle1 : m.Place(1, type, Around(new MapPos(62, 56), 3))!;
        if (guard1 != castle1) Assert.True(m.Connect(1, guard1, net.FlagById(castle1.EntranceFlag)!.Cell));
        var helper1 = variant == "castle" ? null : m.Place(1, type, Around(new MapPos(64, 52), 4), c => HexGrid.Distance(c, guard1.Cell) >= 4);
        if (helper1 is not null) m.Connect(1, helper1, net.FlagById(castle1.EntranceFlag)!.Cell);
        var own = new List<Building>();
        foreach (var centre in new[] { new MapPos(52, 56), new MapPos(53, 60), new MapPos(53, 52) }.Take(attackerBuildings))
        {
            var b = m.Place(0, type, Around(centre, 3), c => own.All(o => HexGrid.Distance(o.Cell, c) >= 3));
            Assert.NotNull(b);
            Assert.True(m.Connect(0, b!, net.FlagById(castle0.EntranceFlag)!.Cell));
            own.Add(b!);
        }
        bool AllKind(Building b, int kind) => b.Military.Garrison.All(id => m.Military.SoldierById(id)?.SoldierKind == kind);
        bool Full(Building b) => b.Military.Garrison.Count == m.Military.Garrisons.WantedGarrison(b)
            && b.Military.Garrison.All(id => m.Military.SoldierById(id) is { } s && m.Military.IsPresentInBuilding(s, true));
        m.Run(4000, () => own.All(Full) && (guard1 == castle1 || Full(guard1)) && (helper1 is null || Full(helper1)));
        output.WriteLine($"garrisons at {m.World.Tick}: own {string.Join(", ", own.Select(b => b.Military.Garrison.Count))}, target {guard1.Military.Garrison.Count}, helper {helper1?.Military.Garrison.Count}");
        if (attackerKind == 1)
            foreach (var b in own) m.World.Execute(new ToggleSoldierKind(b.Id.Value), 0);
        if (defenderKind == 1)
        {
            m.World.Execute(new ToggleSoldierKind(guard1.Id.Value), 1);
            if (helper1 is not null) m.World.Execute(new ToggleSoldierKind(helper1.Id.Value), 1);
        }
        if (attackerKind == 1 || defenderKind == 1)
            m.Run(6000, () => own.All(b => AllKind(b, attackerKind)) && own.All(Full) && Full(guard1) && (defenderKind == 0 || AllKind(guard1, 1)));
        output.WriteLine($"kinds at {m.World.Tick}");
        Assert.Equal(0, m.Military.AttackDispatch.AttackTargetState(guard1));
        Assert.True(m.World.Execute(new StartAttack(guard1.Id.Value, 1f), 0).Accepted);
        var fight = Assert.Single(m.Military.Fights);
        int start = m.World.Tick;
        output.WriteLine($"attack at {start}: attackers {fight.Sides[0].Soldiers.Count}");
        m.Run(60, () => m.Military.Fights.Count == 0);
        output.WriteLine($"started: attackers {fight.Sides[0].Soldiers.Count} defenders {fight.Sides[1].Soldiers.Count}");
        m.Run(2000, () => m.Military.Fights.Count == 0 || m.Events.Any(e => e.Event is StrikeLanded));
        int firstStrike = m.World.Tick;
        switch (variant)
        {
            case "retreat":
                m.Run(30);
                Assert.True(m.World.Execute(new Retreat(guard1.Id.Value), 0).Accepted);
                break;
            case "defenderDestroys":
                m.Run(30);
                if (m.Village.ById(guard1.Id) is { } t) m.Village.RemoveBuilding(t, false);
                break;
            case "attackerHomeDestroyed":
                m.Run(30);
                foreach (var b in own) m.Village.RemoveBuilding(b, false);
                break;
            case "attackerHomeDestroyedEarly":
                foreach (var b in own) m.Village.RemoveBuilding(b, false);
                break;
            case "twoFights":
                if (helper1 is not null) m.World.Execute(new StartAttack(helper1.Id.Value, 1f), 0);
                break;
            case "counter":
                m.World.Execute(new StartAttack(own[0].Id.Value, 1f), 1);
                break;
            case "soldiersRemoved":
            case "attackersRemoved":
                {
                    m.Run(30);
                    // System::RemoveSettler S 00654c20 (a ship's cargo deleted, a map script's transfer): the soldier's destructor
                    // (S 0065a4e0 → SoldierFightState::Destruct S 0065c080) takes it out of the side list
                    var settlers = m.World.System<SettlerSystem>();
                    var f = Assert.Single(m.Military.Fights);
                    var removed = (variant == "soldiersRemoved" ? f.Sides[0].Soldiers.Concat(f.Sides[1].Soldiers) : f.Sides[0].Soldiers).ToList();
                    foreach (var id in removed) Assert.True(settlers.RemoveSettler(m.Military.SoldierById(id)!));
                    Assert.Empty(f.Sides[0].Soldiers);
                    Assert.All(m.Village.Buildings, b => Assert.DoesNotContain(b.Military.Garrison, id => removed.Contains(id)));
                    Assert.All(m.Village.Buildings, b => Assert.DoesNotContain(b.Military.Attackers, id => removed.Contains(id)));
                    if (variant == "soldiersRemoved")
                    {
                        Assert.Empty(f.Sides[1].Soldiers);
                        m.Run(1);
                        Assert.Empty(m.Military.Fights);
                    }
                    break;
                }
            case "defenderHelperHomeDestroyed":
                m.Run(30);
                if (helper1 is not null) m.Village.RemoveBuilding(helper1, false);
                break;
        }
        m.Run(12000, () => m.Military.Fights.Count == 0);
        output.WriteLine($"{variant}: first strike {firstStrike}, end {m.World.Tick}, fights {m.Military.Fights.Count}, target owner {m.Village.ById(guard1.Id)?.Owner}");
        foreach (var f in m.Military.Fights) output.WriteLine(Describe(m, f));
        Assert.Empty(m.Military.Fights);

        // FightEnded (mod-surface.md N5): one for every deleted fight, right before its EntityRemoved
        var ends = EndsOf(m);
        foreach (var (tick, ended) in ends) output.WriteLine($"ended at {tick}: {ended}");
        var end = Assert.Single(ends, e => e.Ended.Fight == fight.Id).Ended;
        Assert.Equal(0, end.Attacker);
        Assert.Equal(1, end.Defender);
        Assert.Equal(guard1.Cell, end.TargetCell);
        // a captured building is replaced by the attacker's (a new id on the same cell), which the fight then targets
        var target = m.Village.Buildings.FirstOrDefault(b => b.Cell == guard1.Cell);
        var outcome = variant switch
        {
            "retreat" => FightOutcome.Cancelled,
            "defenderDestroys" => FightOutcome.NoTarget,
            _ => target is null ? FightOutcome.NoTarget : target.Owner == 0 ? FightOutcome.Won : FightOutcome.Lost,
        };
        Assert.Equal(outcome, end.Outcome);
        Assert.Equal(outcome == FightOutcome.NoTarget ? EntityId.None : target!.Id, end.Target);

        // the military's moments: the attack's start; every fall right after the life change that took the last life point; the
        // conquest of the target where the attackers won it
        var events = m.Events.Select(e => e.Event).ToList();
        Assert.Contains(events.OfType<AttackStarted>(), a => a == new AttackStarted(fight.Id, guard1.Id, 0, 1, 1f));
        Assert.All(events.OfType<AttackStarted>(), a => Assert.Contains(ends, e => e.Ended.Fight == a.Fight));
        // a fall is announced once: a later hit on the soldier down already is not (the original's double count, S 00659260)
        int falls = 0;
        var fallen = new HashSet<EntityId>();
        for (int i = 0; i < events.Count; i++)
        {
            if (events[i] is SoldierLifeChanged { LifePoints: < 1 } life && fallen.Add(life.Soldier))
            {
                falls++;
                var killed = Assert.IsType<SoldierKilled>(events.Skip(i + 1).First(e => e is SoldierKilled));
                Assert.Equal(life.Soldier, killed.Victim);
                Assert.True(killed.Killer.IsValid);
                Assert.Equal(1 - killed.VictimPlayer, killed.KillerPlayer);
            }
        }
        Assert.Equal(falls, events.OfType<SoldierKilled>().Count());
        output.WriteLine($"moments: {events.OfType<AttackStarted>().Count()} attacks, {falls} falls, {events.OfType<BuildingConquered>().Count()} conquests");
        var conquests = events.OfType<BuildingConquered>().ToList();
        if (outcome == FightOutcome.Won)
            Assert.Contains(conquests, c => (c.Old, c.New, c.OldOwner, c.NewOwner) == (guard1.Id, target!.Id, 1, 0) && c.Capturer.IsValid);
        else if (variant == "castle" && target is null)
            Assert.Equal((guard1.Id, EntityId.None, 1, 0), conquests.Select(c => (c.Old, c.New, c.OldOwner, c.NewOwner)).Single());
        else Assert.DoesNotContain(conquests, c => c.Old == guard1.Id);
    }

    // every FightEnded of the match, each checked to come right before the EntityRemoved of its fight
    static List<(int Tick, FightEnded Ended)> EndsOf(Match m)
    {
        var ends = new List<(int, FightEnded)>();
        for (int i = 0; i < m.Events.Count; i++)
        {
            if (m.Events[i].Event is EntityRemoved { Kind.Name: "fight" } removed)
                Assert.True(i > 0 && m.Events[i - 1].Event is FightEnded before && before.Fight == removed.Id, $"no FightEnded before {removed}");
            if (m.Events[i].Event is FightEnded ended)
            {
                Assert.True(i + 1 < m.Events.Count && m.Events[i + 1].Event is EntityRemoved r && r.Id == ended.Fight, $"no EntityRemoved after {ended}");
                ends.Add((m.Events[i].Tick, ended));
            }
        }
        return ends;
    }

    /// <summary>
    /// A match against the computer: player 0, a god, builds guard houses towards the enemy and attacks whatever it can, over and
    /// over; every fight must end.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", 1, 40000)]
    [InlineData("MP_4P_luscious_green", 3, 50000)]
    public void FightsAgainstTheComputerEnd(string mapName, int bowEvery, int ticks)
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map(mapName);
        var m = new Match(MatchKit.Build(loaded, MatchKit.Setup(loaded) with { GodPlayers = new[] { 0 } }));
        m.World.TakeEvents();
        var net = m.World.System<StreetNetSystem>();
        var map = m.World.System<MapSystem>();
        var guardDef = (BuildingDef)m.World.Registry!.Get(BaseKinds.Building, "guardHouse").Definition!;
        var castle0 = m.Village.Buildings.First(b => b.Owner == 0);
        var enemyCastle = m.Village.Buildings.Where(b => b.Owner > 0 && VillageSystem.IsHeadquartersType(b.Definition)).OrderBy(b => HexGrid.Distance(b.Cell, castle0.Cell)).First();
        var own = new List<Building> { castle0 };
        var born = new Dictionary<EntityId, int>();
        int placed = 0, attacks = 0, ended = 0, longest = 0;
        for (int t = 0; t < ticks; t += 100)
        {
            m.Run(100);
            foreach (var f in m.Military.Fights)
                if (!born.ContainsKey(f.Id)) born[f.Id] = m.World.Tick;
            foreach (var id in born.Keys.ToList())
                if (m.Military.FightController.FightById(id) is null)
                {
                    longest = Math.Max(longest, m.World.Tick - born[id]);
                    born.Remove(id);
                    ended++;
                }
            foreach (var f in m.Military.Fights)
                for (int side = 0; side < 2; side++)
                    foreach (var id in f.Sides[side].Soldiers)
                        if (m.Military.SoldierById(id) is null) output.WriteLine($"stale soldier {id} in fight {f.Id} side {side} at {m.World.Tick}");
            var stuck = m.Military.Fights.Where(f => m.World.Tick - born[f.Id] > 8000).ToList();
            if (stuck.Count > 0)
            {
                foreach (var f in stuck) output.WriteLine(Describe(m, f));
                Assert.Fail($"{mapName}: a fight older than 8000 ticks at {m.World.Tick}");
            }
            own.RemoveAll(b => m.Village.ById(b.Id) is null);
            if (t % 400 == 0 && own.Count < 14)
            {
                // the own territory cell nearest the enemy castle where a guard house fits
                MapPos best = MapPos.None;
                int bestD = int.MaxValue;
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                    {
                        var c = new MapPos(x, y);
                        if (map.TerritoryAt(c) != 0) continue;
                        int d = HexGrid.Distance(c, enemyCastle.Cell);
                        if (d >= bestD || own.Any(o => HexGrid.Distance(o.Cell, c) < 4)) continue;
                        if (!map.Query.CanPlaceBuildingTypeAt(guardDef, c, 0)) continue;
                        best = c;
                        bestD = d;
                    }
                if (best.X >= 0 && m.Place(0, "guardHouse", new[] { best }) is { } b)
                {
                    foreach (var o in own.OrderBy(o => HexGrid.Distance(o.Cell, b.Cell)))
                        if (m.Connect(0, b, net.FlagById(o.EntranceFlag)!.Cell)) break;
                    own.Add(b);
                    placed++;
                    if (bowEvery > 0 && placed % bowEvery == 0) m.World.Execute(new ToggleSoldierKind(b.Id.Value), 0);
                }
            }
            if (t % 100 == 0)
                foreach (var target in m.Village.Buildings.Where(b => b.Owner > 0 && b.Owner < 8).OrderBy(b => HexGrid.Distance(b.Cell, castle0.Cell)).ToList())
                    if (m.Military.Availability(0, target.Id) == 0 && m.World.Execute(new StartAttack(target.Id.Value, 1f), 0).Accepted)
                    {
                        attacks++;
                        if (attacks % 3 != 0) break;
                    }
        }
        output.WriteLine($"{mapName}: {placed} guard houses, {attacks} attacks, {ended} fights ended (longest {longest} ticks), {m.Military.Fights.Count} running, enemy buildings {m.Village.Buildings.Count(b => b.Owner > 0)}");
    }

    /// <summary>
    /// A sea attack on MP_6P_ship_ahoi (the setup of <see cref="SeaAttackTests"/>): player 0's guard house by its harbour sends
    /// its soldiers by ship against a castle of player 1 beside the far harbour; the fight must end.
    /// </summary>
    [Fact]
    public void ASeaAttackEnds()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_6P_ship_ahoi");
        var m = new Match(MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0 } }));
        m.World.TakeEvents();
        var navy = m.World.System<NavySystem>();
        var map = m.World.System<MapSystem>();
        var net = m.World.System<StreetNetSystem>();
        m.Run(1);
        var home = navy.HarbourById(new EntityId(155019))!;
        var far = navy.HarbourById(new EntityId(175051))!;
        map.AddTerritorySource(far.Cell, 4, 1, true);
        m.Run(1);
        var castle0 = m.Village.Buildings.First(b => b.Owner == 0);
        var castle1 = m.Village.Buildings.First(b => b.Owner == 1);
        var cell = far.Cell;
        for (int i = 0; i < 6; i++) cell = HexGrid.Step(cell, 3);
        var target = m.Village.PlaceBuilding(m.World.System<PlayerTable>()[1], castle1.Type!, cell);
        var guard = m.Place(0, MatchKit.GuardHouseOf(m.World, 0).Key, Around(home.Cell, 8), c => HexGrid.Distance(c, home.Cell) >= 3)!;
        Assert.NotNull(guard);
        Assert.True(m.Connect(0, guard, net.FlagById(castle0.EntranceFlag)!.Cell));
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        m.Run(3000, () => guard.Military.Garrison.Count >= 2 && guard.Military.Garrison.All(id => m.Military.SoldierById(id) is { } s && m.Military.IsPresentInBuilding(s, true))
            && !ship.Movement.MarkedTile.IsNone && ship.Movement.LyingStill);
        output.WriteLine($"ready at {m.World.Tick}: garrison {guard.Military.Garrison.Count}, ship lying {ship.Movement.LyingStill}, availability {m.Military.Availability(0, target.Id)}");
        Assert.True(m.World.Execute(new StartAttack(target.Id.Value, 1f), 0).Accepted);
        var fight = Assert.Single(m.Military.Fights);
        output.WriteLine($"attackers {fight.Sides[0].Soldiers.Count}, ships {fight.Ships.Count}");
        int start = m.World.Tick;
        for (int t = 0; t < 30 && m.Military.Fights.Count > 0; t++)
        {
            m.Run(500, () => m.Military.Fights.Count == 0);
            if (m.Military.Fights.Count > 0) output.WriteLine($"+{m.World.Tick - start}: ship state {ship.State} mission {ship.MilitaryActive}/{ship.MilitaryState}\n{Describe(m, fight)}");
        }
        output.WriteLine($"end at +{m.World.Tick - start}, fights {m.Military.Fights.Count}");
        Assert.Empty(m.Military.Fights);
        var end = Assert.Single(EndsOf(m)).Ended;
        output.WriteLine($"{end}, building on the target cell {m.Village.Buildings.FirstOrDefault(b => b.Cell == target.Cell)?.Owner}");
        Assert.Equal(fight.Id, end.Fight);
        Assert.Equal((0, 1), (end.Attacker, end.Defender));
        var held = m.Village.Buildings.FirstOrDefault(b => b.Cell == target.Cell);
        Assert.Equal(held is null ? FightOutcome.NoTarget : held.Owner == 0 ? FightOutcome.Won : FightOutcome.Lost, end.Outcome);
    }
}
