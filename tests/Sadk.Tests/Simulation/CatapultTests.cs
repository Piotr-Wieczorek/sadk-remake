using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The catapult (military.md §3.10): the rotation and flight numbers, then a match on MP_2P_steinfjord where player 0's catapult
/// near the border selects player 1's buildings in the original's candidate order, fires, rests and damages them; with its
/// production off it never fires.
/// </summary>
public sealed class CatapultTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(1, 2, 1)]
    [InlineData(0, 3, 3)]
    [InlineData(0, 4, 2)]
    [InlineData(5, 0, 1)]
    [InlineData(1, 5, 2)]
    [InlineData(2, 5, 3)]
    public void TheCatapultTurnsTheShorterWayRound(int current, int target, int turns) =>
        Assert.Equal(turns, Catapults.CatapultTurns(current, target));

    [Fact]
    public void AStoneOverTwelveCellsFliesSixtyTicks() => Assert.Equal(60, ProjectileList.BowFlightTicks(12, 5f));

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

    static IEnumerable<MapPos> Around(MapPos centre, int max) => Enumerable.Range(0, max + 1).SelectMany(d => d == 0 ? new[] { centre } : HexGrid.Ring(centre, d));

    /// <summary>
    /// Player 0 builds a guard house and a catapult near the border, player 1 a guard house and a catapult across it; player 1's
    /// catapult is switched off when it is finished. Player 0's catapult attacks player 1's guard house (player 1's catapult lies
    /// outside player 0's explored land) until it falls: the rotation of <c>(turns + 1) × 5</c> ticks, the shot at its start
    /// with the stone in the air <c>trunc(11 × 5) = 55</c> ticks, the 25-tick shot, the rotation back, the rest of 55 ticks in
    /// state 0x1e; every hit 10 hit points; the last one removes the house as destroyed. Player 1's catapult, switched off once it
    /// has its worker and stones, never fires; its candidate list holds player 0's catapult twice.
    /// </summary>
    [Heavy]
    [Fact]
    public void ACatapultNearTheBorderAttacksTheEnemysBuildings()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var m = new Match(MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded)));
        m.World.TakeEvents();
        var net = m.World.System<StreetNetSystem>();
        var castle0 = m.Village.Buildings.First(b => b.Owner == 0);
        var castle1 = m.Village.Buildings.First(b => b.Owner == 1);
        var guard0 = m.Place(0, "guardHouse", new[] { new MapPos(52, 56) })!;
        Assert.True(m.Connect(0, guard0, net.FlagById(castle0.EntranceFlag)!.Cell));
        var guard1 = m.Place(1, "guardHouse", Around(new MapPos(62, 56), 2))!;
        Assert.True(m.Connect(1, guard1, net.FlagById(castle1.EntranceFlag)!.Cell));
        m.Run(2000, () => guard0.TerritoryActive && guard1.TerritoryActive);
        Assert.True(guard0.TerritoryActive && guard1.TerritoryActive);
        var cat1 = m.Place(1, "catapult", Around(new MapPos(61, 56), 6), c => HexGrid.Distance(c, guard0.Cell) <= 14)!;
        Assert.True(m.Connect(1, cat1, net.FlagById(guard1.EntranceFlag)!.Cell));
        var cat0 = m.Place(0, "catapult", Around(new MapPos(57, 56), 8),
            c => HexGrid.Distance(c, cat1.Cell) <= 12 && HexGrid.Distance(c, guard1.Cell) <= 12)!;
        Assert.True(m.Connect(0, cat0, net.FlagById(guard0.EntranceFlag)!.Cell));
        m.Run(4000, () => cat1.Finished && cat1.WorkerCount >= 1 && Catapults.HasCatapultAmmo(cat1) || cat0.Finished);
        output.WriteLine($"player 1's catapult switched off at {m.World.Tick}: finished {cat1.Finished}, workers {cat1.WorkerCount}, ammunition {Catapults.HasCatapultAmmo(cat1)}; player 0's finished {cat0.Finished}");
        Assert.True(cat1.Finished && cat1.WorkerCount >= 1 && Catapults.HasCatapultAmmo(cat1));
        Assert.DoesNotContain(m.Events, e => e.Event is ProjectileAdded);
        Assert.True(m.World.Execute(new ToggleProduction(cat1.Id.Value), 1).Accepted);
        var hitpoints = new Dictionary<int, int>();
        var incoming = new Dictionary<int, EntityId[]>();
        m.Run(8000, () =>
        {
            hitpoints[m.World.Tick] = guard1.Hitpoints;
            incoming[m.World.Tick] = guard1.IncomingProjectiles.ToArray();
            return m.Village.ById(guard1.Id) is null;
        });
        Assert.Null(m.Village.ById(guard1.Id));
        output.WriteLine($"catapults {cat0}, {cat1}; guard houses {guard0}, {guard1}; guard house 1 removed by {m.World.Tick}");

        // player 1's catapult, switched off with its worker and stones, never selected a target (ChooseNextWork step 2) and never
        // aimed, though player 0's catapult was a valid target from its completion on
        Assert.True(cat1.WorkerCount >= 1);
        Assert.Equal(MapPos.None, cat1.Military.Catapult.Target);
        Assert.Equal(0, cat1.Military.Catapult.TargetSeed);
        Assert.DoesNotContain(m.Events, e => e.Event is CatapultChanged c && c.Building == cat1.Id);

        // the candidates: player 0 sees only the guard house; player 1 sees player 0's catapult twice
        var map = m.World.System<MapSystem>();
        Assert.False(map.IsExplored(cat1.Cell, 0));
        var p1 = m.Military.Catapults.CatapultTargetCandidates(1, cat1.Cell, cat1.Definition.Production.WorkingRadius);
        output.WriteLine($"player 1's candidates: {string.Join(", ", p1)}");
        var expected = new List<Building> { cat0 };
        if (HexGrid.Distance(guard0.Cell, cat1.Cell) <= 12 && map.IsExplored(guard0.Cell, 1)) expected.Add(guard0);
        expected.Add(cat0);
        Assert.Equal(expected, p1);
        for (int seed = 0; seed < 4; seed++)
        {
            cat1.Military.Catapult.TargetSeed = seed;
            Assert.Same(expected[seed % expected.Count], m.Military.Catapults.SelectCatapultTarget(cat1));
            Assert.Equal(expected[seed % expected.Count].Cell, cat1.Military.Catapult.Target);
        }

        // the attacks
        var launches = m.Events.Where(e => e.Event is ProjectileAdded).Select(e => (e.Tick, P: (ProjectileAdded)e.Event)).ToList();
        Assert.All(launches, l => Assert.Equal(cat0.Id, l.P.Source));
        Assert.All(launches, l => Assert.Equal(guard1.Id, l.P.Target));
        int distance = HexGrid.Distance(cat0.Cell, guard1.Cell);
        int flight = ProjectileList.BowFlightTicks(distance, 5f);
        int direction = HexGrid.DirectionTo(cat0.Cell, guard1.Cell);
        int there = (Catapults.CatapultTurns(1, direction) + 1) * 5, back = (Catapults.CatapultTurns(direction, 1) + 1) * 5;
        output.WriteLine($"distance {distance}, flight {flight}, direction {direction}, rotation {there} there and {back} back; launches at {string.Join(", ", launches.Select(l => l.Tick))}");
        var changes = m.Events.Where(e => e.Event is CatapultChanged c && c.Building == cat0.Id).Select(e => (e.Tick, C: (CatapultChanged)e.Event)).ToList();
        var worker = cat0.WorkerSlots.First(w => w.IsValid);
        var states = m.Events.Where(e => e.Event is EntityStateChanged s && s.Entity == worker).Select(e => (e.Tick, ((EntityStateChanged)e.Event).State)).ToList();
        var ends = m.Events.Where(e => e.Event is ProjectileEnded).Select(e => (e.Tick, P: (ProjectileEnded)e.Event)).ToList();
        int hits = 0;
        foreach (var (launch, p) in launches)
        {
            int aim = changes.Last(c => c.Tick <= launch && c.C.Aim != MapPos.None && c.C.Direction == 1 && c.C.PendingDirection != direction).Tick;
            Assert.Equal(aim + there, launch);
            Assert.Equal(flight, p.ImpactTick - p.LaunchTick);
            var end = ends.Single(e => e.P.Id == p.Id);
            Assert.Equal(launch + flight - 1, end.Tick);      // elapsed counts from the military step of the launch tick
            Assert.True(end.P.Hit);
            // the guard house's projectile references (+0x110): linked at the shot (S 0053ce00), gone with the projectile (S 0053ce30)
            Assert.Contains(p.Id, incoming[launch]);
            Assert.DoesNotContain(p.Id, incoming[end.Tick]);
            int cleared = changes.First(c => c.Tick > launch && c.C.Aim == MapPos.None).Tick;
            Assert.Equal(launch + 25, cleared);
            int home = changes.First(c => c.Tick > cleared && c.C.Direction == 1 && c.C.PendingDirection == 1).Tick;
            Assert.Equal(cleared + back, home);
            // the rest: state 0x1e from the end of the attack for 55 ticks
            Assert.Contains((home, SettlerStates.SecondWork), states);
            if (states.FirstOrDefault(s => s.Tick > home) is { Tick: > 0 } next) Assert.Equal(home + 55, next.Tick);
            int before = hitpoints[end.Tick - 1], after = hitpoints[end.Tick];
            if (hits == 0) Assert.Equal(guard1.Definition.Health, before);
            if (hits == 0) Assert.Equal(before - 10, after);
            else Assert.InRange(before - after, 9, 10);           // a regeneration step (+1) may fall in the same tick
            hits++;
        }
        // Building::OnCatapultHit S 0055e080: the hit message (type 1, the hit type's name) to the owner at the projectile's source
        // cell, posted or refreshed with distance 1 (FindNearWithArgForPlayer + Timer_ResetTo600AndRegister): one row per catapult
        var hitPosts = m.Events.Select(e => e.Event).OfType<MessagePosted>().Where(p => p.MessageKey == "!Building hit by Catapult").ToList();
        Assert.Equal(launches.Count, hitPosts.Count);
        Assert.All(hitPosts, p => Assert.Equal((1, 1, cat0.Cell, guard1.Definition.Name, true, 1),
            (p.Player, p.Type, p.Cell, p.Args.Single(), p.Refresh, p.RefreshDistance)));
        var store = new Core.Game.Rendering.Messages.MessageStore();
        foreach (var p in hitPosts) store.Post(p);
        Assert.Equal(1, store.Count);
        // the destroyed message to the owner at the source cell, the enemy message to the attacker at the hit building's anchor
        var destroyed = m.Events.Select(e => e.Event).OfType<MessagePosted>().Single(p => p.MessageKey == "!Building destroyed by Catapult");
        Assert.Equal((1, cat0.Cell, guard1.Definition.Name, false), (destroyed.Player, destroyed.Cell, destroyed.Args.Single(), destroyed.Refresh));
        var enemy = m.Events.Select(e => e.Event).OfType<MessagePosted>().Single(p => p.MessageKey == "!Enemy Building destroyed by Catapult");
        Assert.Equal((0, guard1.Cell, guard1.Definition.Name, false), (enemy.Player, enemy.Cell, enemy.Args.Single(), enemy.Refresh));
        var removed = m.Events.Select(e => e.Event).OfType<BuildingRemoved>().Single(r => r.Id == guard1.Id);
        Assert.Equal(RemoveReason.Destroyed, removed.Reason);
        // BuildingHit (military.catapult's hit): one per stone, before the damage, the last one destroying the house
        var buildingHits = m.Events.Select(e => e.Event).OfType<BuildingHit>().ToList();
        Assert.Equal(launches.Count, buildingHits.Count);
        Assert.All(buildingHits, h => Assert.Equal((guard1.Id, 1, cat0.Id, 0, 10), (h.Building, h.Owner, h.Catapult, h.Attacker, h.Damage)));
        Assert.Equal(new[] { true }, buildingHits.Where(h => h.Destroyed).Select(h => h.Destroyed));
        Assert.True(buildingHits[^1].Destroyed);
        int hitAt = m.Events.FindIndex(e => e.Event == buildingHits[^1]);
        Assert.True(hitAt < m.Events.FindIndex(e => e.Event == removed), "the last hit's event comes before the removal");
        Assert.Equal(launches.Count, hits);
        Assert.Equal(EntityId.None, cat1.Military.Catapult.Projectile);
        output.WriteLine($"{launches.Count} shots, guard house hit points after each hit {string.Join(" ", launches.Select(l => hitpoints[l.P.ImpactTick - 1]))}");
    }

    /// <summary>
    /// The piece <c>military.catapult</c> (<see cref="ICatapultPolicy"/>, docs/remake/mod-api.md api-30): core.game's is the
    /// original's and records nothing; a mod's layer that refuses every target (S 0055fff0) leaves a ready catapult idle, as the
    /// base game's candidates (S 00567be0) ask the top; once it accepts them the catapult fires, and a hit the layer takes over
    /// (S 0055e080) leaves the building whole and emits no <see cref="BuildingHit"/>; the base hit takes 10 hit points.
    /// </summary>
    [Heavy]
    [Fact]
    public void AModsCatapultDecidesTheTargetsAndTheHit()
    {
        var core = SimKit.Catalog(SimKit.CoreGame);
        Assert.Equal(MilitaryNames.Catapult, Assert.Single(core.Named.Registry(MilitaryNames.CatapultRegistry)!.Entries).Name);
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var m = new Match(MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded),
            MatchKit.Catalog(SimulationSource.Of("test", typeof(ProbeCatapultPolicy), typeof(CatapultPolicyProbe)))));
        Assert.IsType<ProbeCatapultPolicy>(m.Military.Catapult);
        var probe = m.World.System<CatapultPolicyProbe>();
        probe.Answers[nameof(ICatapultPolicy.IsValidTarget)] = false;
        m.World.TakeEvents();
        var net = m.World.System<StreetNetSystem>();
        var castle0 = m.Village.Buildings.First(b => b.Owner == 0);
        var castle1 = m.Village.Buildings.First(b => b.Owner == 1);
        var guard0 = m.Place(0, "guardHouse", new[] { new MapPos(52, 56) })!;
        Assert.True(m.Connect(0, guard0, net.FlagById(castle0.EntranceFlag)!.Cell));
        var guard1 = m.Place(1, "guardHouse", Around(new MapPos(62, 56), 2))!;
        Assert.True(m.Connect(1, guard1, net.FlagById(castle1.EntranceFlag)!.Cell));
        m.Run(2000, () => guard0.TerritoryActive && guard1.TerritoryActive);
        var cat0 = m.Place(0, "catapult", Around(new MapPos(57, 56), 8), c => HexGrid.Distance(c, guard1.Cell) <= 12)!;
        Assert.True(m.Connect(0, cat0, net.FlagById(guard0.EntranceFlag)!.Cell));
        m.Run(6000, () => cat0.Finished && cat0.WorkerCount >= 1 && Catapults.HasCatapultAmmo(cat0));
        Assert.True(cat0.Finished && cat0.WorkerCount >= 1 && Catapults.HasCatapultAmmo(cat0));
        m.Run(1000);
        Assert.Empty(m.Military.Catapults.CatapultTargetCandidates(0, cat0.Cell, cat0.Definition.Production.WorkingRadius));
        Assert.DoesNotContain(m.Events, e => e.Event is ProjectileAdded);
        Assert.True(probe.Asked.GetValueOrDefault(nameof(ICatapultPolicy.Candidates)) > 0);

        // targets again; the layer takes the first hit over: the stone lands, the house keeps its hit points
        probe.Answers.Remove(nameof(ICatapultPolicy.IsValidTarget));
        probe.Answers[nameof(ICatapultPolicy.OnHit)] = true;
        int health = guard1.Hitpoints;
        m.Run(3000, () => m.Events.Any(e => e.Event is ProjectileEnded { Hit: true }));
        Assert.Contains(m.Events, e => e.Event is ProjectileEnded { Hit: true });
        Assert.Equal(health, guard1.Hitpoints);
        Assert.DoesNotContain(m.Events, e => e.Event is BuildingHit);

        // the base game's hit
        probe.Answers.Remove(nameof(ICatapultPolicy.OnHit));
        m.Run(3000, () => m.Events.Any(e => e.Event is BuildingHit));
        var hit = m.Events.Select(e => e.Event).OfType<BuildingHit>().First();
        Assert.Equal((guard1.Id, cat0.Id, 10, false), (hit.Building, hit.Catapult, hit.Damage, hit.Destroyed));
        output.WriteLine($"asked: {string.Join(", ", probe.Asked.Select(kv => $"{kv.Key} {kv.Value}"))}");
    }
}
