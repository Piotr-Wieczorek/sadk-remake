using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The sacrifices on a shipped map with the shipped data (MP_2P_steinfjord; quests-sacrifices-stats.md §3.2): sacrifices ordered
/// by command at olympic flames (<c>sacrificeOlympicFlame</c>: construction time −1, so it stands finished at once and starts an
/// ordered sacrifice by itself, §3.2.2), the cost goods put into the input stock as the carriers would; the modifier values of
/// properties-data.md §3.9 while they run, their end on the tick <c>start + duration</c>, the one-shot good exchange, the
/// cool-down, research, the cinematic pause, the territory toggle, a workshop's cycle under a production-speed sacrifice, and
/// determinism.
/// </summary>
public sealed class SacrificeTests(ITestOutputHelper output)
{
    sealed class Run(World world)
    {
        public World World { get; } = world;
        public List<(int Tick, SimEvent Event)> Events { get; } = new();
        /// <summary>
        /// Whether every tick's state hash is kept in <see cref="Checksums"/>: only for a test that compares them. The hash of
        /// the whole world costs several times the tick it follows.
        /// </summary>
        public bool HashTicks { get; set; }
        public List<uint> Checksums { get; } = new();
        public SacrificeSystem Sacrifices => World.System<SacrificeSystem>();
        public VillageSystem Village => World.System<VillageSystem>();

        public void Tick(int n = 1, Func<bool>? until = null)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                Take();
                if (HashTicks) Checksums.Add(World.ComputeStateHash());
                if (until?.Invoke() == true) return;
            }
        }

        public CommandResult Do(IGameCommand command, int sender = 0)
        {
            var result = World.Execute(command, sender);
            Take();
            return result;
        }

        void Take()
        {
            foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
        }

        public IEnumerable<(int Tick, T Event)> Of<T>() where T : SimEvent =>
            Events.Where(e => e.Event is T).Select(e => (e.Tick, (T)e.Event));
    }

    static Run? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        return new Run(world);
    }

    /// <summary>
    /// An olympic flame for the player on the first cell around its castle where it may stand, or else (the large type rarely
    /// fits the hills around the start positions) on the first cell of the player's territory at least 4 from the castle whose
    /// radius-2 spiral holds no building, flag or street (<c>NVillage::System::PlaceBuilding</c> tests nothing itself, as the
    /// editor and the scripts place buildings).
    /// </summary>
    static Building PlaceFlame(Run r, int player) => PlaceFlame(r.World, player);

    /// <inheritdoc cref="PlaceFlame(Run, int)"/>
    internal static Building PlaceFlame(World world, int player)
    {
        var type = world.Registry!.Get(BaseKinds.Building, "sacrificeOlympicFlame");
        var def = (BuildingDef)type.Definition;
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == player);
        var map = world.System<MapSystem>();
        bool Free(MapPos c) => HexGrid.Distance(c, castle.Cell) >= 4 && map.InMap(c) && map.TerritoryAt(c) == player
            && HexGrid.Spiral(c, 2).All(n => map.InMap(n) && map.TerritoryAt(n) == player
                && !map.HasBits(n, GridBits.Blocked | GridBits.Building | GridBits.Water)
                && !map.ObjectAt(n, CellLayer.Flag).IsValid && !map.ObjectAt(n, CellLayer.Street).IsValid)
            && !map.ObjectAt(HexGrid.Step(c, 1), CellLayer.Flag).IsValid;
        var spiral = HexGrid.Spiral(castle.Cell, 16).ToList();
        var cell = spiral.FirstOrDefault(c => map.Query.CanPlaceBuildingTypeAt(def, c, player), MapPos.None);
        if (cell.IsNone) cell = spiral.FirstOrDefault(Free, MapPos.None);
        if (cell.IsNone) throw new InvalidOperationException($"no cell for an olympic flame of player {player}");
        var flame = village.PlaceBuilding(world.System<PlayerTable>()[player], type, cell);
        Assert.False(flame.UnderConstruction);
        return flame;
    }

    static RegistryEntry Def(Run r, string key) => r.World.Registry!.Get(BaseKinds.Sacrifice, key);

    static int Id(RegistryEntry e) => e.OriginalId!.Value;

    static SacrificeDef D(RegistryEntry e) => (SacrificeDef)e.Definition;

    /// <summary>
    /// The order (command 0x20024) and the delivery of its cost goods into the input stock, the requests closed.
    /// </summary>
    static void OrderAndDeliver(Run r, Building b, RegistryEntry def)
    {
        var result = r.Do(new OrderSacrifice(b.Id.Value, Id(def)), b.Owner);
        Assert.True(result.Accepted, $"{def.Key}: {result}");
        Assert.Equal(VillageSacrifice.Ordered, b.Sacrifice.State);
        Assert.Equal(Core.Game.Logic.GoodLists.TotalUnits(D(def).Costs), b.Requests.Count);
        b.Requests.ClearAll();
        foreach (var cost in D(def).Costs) b.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
    }

    static void MarkResearched(Run r, int player, RegistryEntry def) => r.Sacrifices.PlayerData(player).Research.Researched[Id(def)] = 0;

    [Heavy]
    [Fact]
    public void EachModifierHasItsValueWhileItRunsAndEndsAfterItsDuration()
    {
        if (Open() is not { } r) return;
        // definition, the player whose table it changes, the target for 0x20026 (−1: the flame starts it by itself), the check
        var cases = new (string Key, int Owner, int Target, Action<SacrificeSystem, int> Check)[]
        {
            ("sacrifice_carrierSpeed", 0, -1, (s, p) =>
            {
                Assert.Equal(3f, s.Modifiers(p).Effective(s.ModifierKinds.CarrierSpeed));
                Assert.Equal(3f, s.SettlerSpeedFactor(p, SettlerType.Carrier));
                Assert.Equal(1f, s.SettlerSpeedFactor(p, SettlerType.Soldier));
            }),
            ("sacrifice_prodSpeed", 0, -1, (s, p) => Assert.Equal(0.75f, s.ProductionSpeedFactor(p))),
            ("sacrifice_strongerSoldierScots", 0, -1, (s, p) =>
            {
                Assert.Equal(1.4f, s.SoldierDamageFactor(p));
                Assert.Equal(1.4f, s.Modifiers(p).Effective(s.ModifierKinds.SoldierDamage));
            }),
            ("sacrifice_minerStarve", 0, -1, (s, p) => Assert.Equal(1, s.MinerNeedNoFoodFlag(p))),
            ("sacrifice_nilflood", 1, -1, (s, p) => Assert.Equal(1, s.CornDoublingFlag(p))),     // arg1 400 has no influence
            ("sacrifice_peaceTime", 1, -1, (s, p) =>
            {
                Assert.True(s.IsPeaceTime(p));
                Assert.False(s.IsPeaceTime(1 - p));
            }),
            ("sacrifice_soldierArmorBav", 1, -1, (s, p) => Assert.Equal(1.2f, s.SoldierArmorFactor(p))),
            ("sacrifice_workerPause", 1, 0, (s, p) =>                                                // aimed at player 0
            {
                Assert.Equal(1f / (300f / 100f), s.Modifiers(0).HostileDivisor(s.ModifierKinds.WorkerPause));
                Assert.Equal(3f, s.WorkerPauseFactor(0));
                Assert.Equal(1f, s.WorkerPauseFactor(1));
            }),
        };
        var started = new Dictionary<string, (Building Flame, int Tick)>();
        foreach (var (key, owner, target, check) in cases)
        {
            var def = Def(r, key);
            var flame = PlaceFlame(r, owner);
            if (D(def).ResearchDuration > 0)
            {
                Assert.Equal("needs-research", r.Do(new OrderSacrifice(flame.Id.Value, Id(def)), owner).Reason);
                MarkResearched(r, owner, def);
            }
            OrderAndDeliver(r, flame, def);
            if (target >= 0)
            {
                Assert.True(r.Do(new StartOrderedSacrifice(flame.Id.Value, target), owner).Accepted);
                Assert.Equal(VillageSacrifice.Running, flame.Sacrifice.State);
            }
            r.Tick();                                       // the flame's update (step 6) starts the others
            Assert.Equal(VillageSacrifice.Running, flame.Sacrifice.State);
            Assert.Equal(0, flame.InputStock.TotalUnits);   // the cost is consumed at the start
            var running = Assert.Single(r.Sacrifices.RunningOf(owner), s => s.Building == flame.Id);
            started[key] = (flame, running.StartTick);
            check(r.Sacrifices, target >= 0 ? target : owner);
            output.WriteLine($"{key}: started at {running.StartTick} at {flame.Cell}, duration {D(def).Duration}");
        }
        // the 8 tables hold the effects of all of them together
        foreach (var (key, owner, target, check) in cases) check(r.Sacrifices, target >= 0 ? target : owner);
        int last = started.Max(kv => kv.Value.Tick + D(Def(r, kv.Key)).Duration);
        r.Tick(last + 1 - r.World.Tick);                 // the spent flames become ready in the next village step
        foreach (var (key, (flame, tick)) in started)
        {
            var removed = Assert.Single(r.Of<SacrificeState>(), e => e.Event.State == SacrificeStateKind.Removed && e.Event.Building == flame.Id);
            Assert.Equal(tick + D(Def(r, key)).Duration, removed.Tick);
            Assert.Equal(VillageSacrifice.Ready, flame.Sacrifice.State);      // spent, and the output stock is empty
            Assert.True(r.Sacrifices.PlayerData(flame.Owner).Regenerations.ContainsKey(Id(Def(r, key))) || D(Def(r, key)).RegenerationDelay <= last - removed.Tick);
        }
        // abortable definitions announce their end to the owner
        Assert.Contains(r.Of<MessagePosted>(), m => m.Event.MessageKey == "!Sacrifice expired!" && m.Event.Player == 0);
        for (int p = 0; p < PlayerTable.SlotCount; p++)
            for (int t = 0; t < SacrificeModifierSet.BaseCount; t++)
            {
                Assert.Equal(1f, r.Sacrifices.Modifiers(p).Effective(t));
                Assert.Equal(0, r.Sacrifices.Modifiers(p).Flag(t));
            }
    }

    [Heavy]
    [Fact]
    public void AGoodExchangeGivesItsGoodsOnItsLastTickAndCoolsDownBeforeTheNextOrder()
    {
        if (Open() is not { } r) return;
        var flame = PlaceFlame(r, 0);
        var def = Def(r, "sacrifice_GE_fishScots");
        var exchange = D(def).Effects.Single(e => e.Type == SacrificeEffectType.FunctionGoodExchange);
        var fish = exchange.Good!.Entry!;
        OrderAndDeliver(r, flame, def);
        r.Tick();
        int start = r.Sacrifices.RunningOf(0).Single().StartTick;
        Assert.Equal(r.World.Tick, start);
        r.Tick(D(def).Duration - 1);
        Assert.Equal(0, flame.OutputStock.GetCount(fish));                       // threshold 1: not before the end
        Assert.Equal(VillageSacrifice.Running, flame.Sacrifice.State);
        r.Tick();
        Assert.Equal(start + D(def).Duration, r.World.Tick);
        Assert.Equal(exchange.Arg2, flame.OutputStock.GetCount(fish));           // 3 fish on the tick of the end
        Assert.Empty(r.Sacrifices.RunningOf(0));
        Assert.Equal(VillageSacrifice.Spent, flame.Sacrifice.State);
        int end = r.World.Tick;
        Assert.Equal(end, r.Sacrifices.PlayerData(0).Regenerations[Id(def)]);
        Assert.DoesNotContain(r.Of<MessagePosted>(), m => m.Event.MessageKey == "!Sacrifice expired!"); // not abortable
        r.Tick(5);
        Assert.Equal(VillageSacrifice.Spent, flame.Sacrifice.State);             // the goods are still in the output stock
        flame.OutputStock.Clear();                                                // as the worker carries them out
        r.Tick();
        Assert.Equal(VillageSacrifice.Ready, flame.Sacrifice.State);
        Assert.Equal(-1, flame.Sacrifice.SacrificeDefId);
        int delay = D(def).RegenerationDelay;
        r.Tick(end + delay - 1 - r.World.Tick);
        Assert.Equal("regenerating", r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Reason);
        Assert.InRange(((ISacrificesView)r.Sacrifices).CooldownsOf(0).Single().Progress, 0.99f, 1f);
        r.Tick();                                                                 // erased in step 17 of tick end + delay
        Assert.Empty(r.Sacrifices.PlayerData(0).Regenerations);
        Assert.True(r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Accepted);
    }

    [Fact]
    public void ResearchTakesItsDurationAndThenAllowsTheOrder()
    {
        if (Open() is not { } r) return;
        var flame = PlaceFlame(r, 0);
        var def = Def(r, "sacrifice_expandTerritoryScots");
        Assert.Equal("needs-research", r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Reason);
        Assert.Equal(0, r.Sacrifices.ResearchState(flame, Id(def)));
        Assert.True(r.Do(new StartSacrificeResearch(flame.Id.Value, Id(def))).Accepted);
        int start = r.World.Tick;
        Assert.Equal(0, flame.Sacrifice.ResearchRef);
        Assert.Equal("research-running-here", r.Do(new StartSacrificeResearch(flame.Id.Value, Id(def))).Reason);
        Assert.Equal("research-running-here", r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Reason);
        r.Tick(D(def).ResearchDuration - 1);
        Assert.True(r.Sacrifices.PlayerData(0).Research.Running);
        r.Tick();
        Assert.Equal(start + D(def).ResearchDuration, r.World.Tick);
        Assert.False(r.Sacrifices.PlayerData(0).Research.Running);
        Assert.Equal(-1, flame.Sacrifice.ResearchRef);
        Assert.Contains(r.Of<MessagePosted>(), m => m.Event.MessageKey == "!Sacrifice Researched" && m.Event.Cell == flame.Cell);
        Assert.Contains(r.Of<SacrificeState>(), e => e.Event.State == SacrificeStateKind.ResearchEnded && e.Tick == r.World.Tick);
        Assert.Equal(3, r.Sacrifices.ResearchState(flame, Id(def)));
        Assert.True(r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Accepted);
    }

    [Fact]
    public void TerritoryExpansionGrowsTheOwnersTerritoryAndAnAbortShrinksIt()
    {
        if (Open() is not { } r) return;
        var map = r.World.System<MapSystem>();
        int Owned(int p)
        {
            int n = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (map.TerritoryAt(new MapPos(x, y)) == p) n++;
            return n;
        }
        var flame = PlaceFlame(r, 0);
        var castle = r.Village.Buildings.First(b => b.Owner == 0);
        int range = castle.TerritoryRange;
        int before = Owned(0), enemyBefore = Owned(1);
        var def = Def(r, "sacrifice_expandTerritoryScots");
        int bonus = D(def).Effects.Single(e => e.Type == SacrificeEffectType.ExpandTerritory).Arg1;
        MarkResearched(r, 0, def);
        OrderAndDeliver(r, flame, def);
        r.Tick();
        Assert.Equal(bonus, r.Sacrifices.TerritoryBonus(0));
        Assert.Equal(range + bonus, castle.TerritoryRange);
        int during = Owned(0);
        output.WriteLine($"player 0 owns {before} cells, {during} with the sacrifice (castle range {range} + {bonus})");
        Assert.True(during > before);
        Assert.Equal(enemyBefore, Owned(1));                                      // the steinfjord start positions are far apart
        Assert.Contains(r.Of<MapChanged>(), e => e.Event.Layer == MapLayer.Territory && e.Event.Rect.Width == map.Width);
        Assert.True(r.Do(new AbortSacrifice(flame.Id.Value)).Accepted);           // abortable: the building is ready at once
        Assert.Equal(VillageSacrifice.Ready, flame.Sacrifice.State);
        Assert.Equal(0, r.Sacrifices.TerritoryBonus(0));
        Assert.Equal(range, castle.TerritoryRange);
        Assert.Equal(before, Owned(0));
        Assert.True(r.Sacrifices.PlayerData(0).Regenerations.ContainsKey(Id(def)));   // the cool-down starts on an abort too
    }

    [Fact]
    public void ACinematicShiftsTheEndOfARunningSacrificeByItsLength()
    {
        if (Open() is not { } r) return;
        var flame = PlaceFlame(r, 0);
        var def = Def(r, "sacrifice_GE_fishScots");
        OrderAndDeliver(r, flame, def);
        r.Tick();
        int start = r.World.Tick;
        r.Tick(5);
        r.Sacrifices.BeginCinematic();
        int pause = r.World.Tick;
        Assert.True(r.Sacrifices.CinematicActive);
        r.Tick(40);
        Assert.Single(r.Sacrifices.RunningOf(0));                                 // nothing expires while paused
        r.Sacrifices.EndCinematic();
        int shift = r.World.Tick - pause;
        r.Tick(100, () => r.Sacrifices.RunningOf(0).Count == 0);
        Assert.Equal(start + shift + D(def).Duration, r.World.Tick);
    }

    [Fact]
    public void TheOlympicFlameCannotCancelAndANonAbortableSacrificeCannotBeAborted()
    {
        if (Open() is not { } r) return;
        var flame = PlaceFlame(r, 0);
        Assert.Equal("nothing-ordered", r.Do(new AbortSacrifice(flame.Id.Value)).Reason);
        var def = Def(r, "sacrifice_GE_fishScots");
        Assert.True(r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Accepted);
        Assert.Equal("not-abortable", r.Do(new AbortSacrifice(flame.Id.Value)).Reason);   // the automatic class cannot cancel
        Assert.Equal("goods-missing", r.Do(new StartOrderedSacrifice(flame.Id.Value, 0)).Reason);
        Assert.Equal("sacrifice-not-ready", r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Reason);
        r.Tick();
        Assert.Equal(VillageSacrifice.Ordered, flame.Sacrifice.State);            // waits for its goods
    }

    [Fact]
    public void ACancelledOrderReturnsTheDeliveredGoodsAndStartsNoCoolDown()
    {
        if (Open() is not { } r) return;
        var flame = PlaceFlame(r, 0);
        var def = Def(r, "sacrifice_carrierSpeed");
        Assert.True(r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Accepted);
        var first = D(def).Costs[0];
        flame.InputStock.AddEntry(first.Good!.Entry!, 2);                        // two units delivered so far
        Assert.Equal(2f / Core.Game.Logic.GoodLists.TotalUnits(D(def).Costs), r.Sacrifices.CostProgress(flame));
        // the olympic flame refuses the cancel (automatic class, code 3); CancelOrder S 00560e80 itself, as a temple's command runs it
        r.Sacrifices.CancelOrder(flame);
        Assert.Equal(VillageSacrifice.Spent, flame.Sacrifice.State);
        Assert.Equal(Id(def), flame.Sacrifice.SacrificeDefId);
        Assert.Empty(flame.NeedGoods);
        Assert.Equal(0, flame.InputStock.TotalUnits);
        Assert.Equal(2, flame.OutputStock.GetCount(first.Good!.Entry!));
        Assert.Empty(r.Sacrifices.PlayerData(0).Regenerations);
        r.Tick();
        Assert.Equal(VillageSacrifice.Spent, flame.Sacrifice.State);
        flame.OutputStock.Clear();
        r.Tick();
        Assert.Equal(VillageSacrifice.Ready, flame.Sacrifice.State);
        Assert.True(r.Do(new OrderSacrifice(flame.Id.Value, Id(def))).Accepted);
    }

    [Heavy]
    [Fact]
    public void AProductionSpeedSacrificeShortensAWorkshopsCycle()
    {
        if (!MatchKit.Available) return;
        var plain = WorkshopCycles(false);
        var faster = WorkshopCycles(true);
        if (plain is null || faster is null) return;
        output.WriteLine($"production time {plain.Value.ProductionTime}: cycles {string.Join(", ", plain.Value.Lengths)} without, " +
                         $"{string.Join(", ", faster.Value.Lengths)} with the sacrifice");
        Assert.All(plain.Value.Lengths, l => Assert.Equal((int)MathF.Ceiling(plain.Value.ProductionTime), l));
        Assert.All(faster.Value.Lengths, l => Assert.Equal((int)MathF.Ceiling(plain.Value.ProductionTime * 0.75f), l));
    }

    /// <summary>
    /// The workshop of <see cref="VillageMatchTests"/> (the player's first small or medium producing type with inputs, built next to the
    /// castle and connected by a street), and an olympic flame running <c>sacrifice_prodSpeed</c> for its owner from the start
    /// when asked: the lengths of its first two production cycles in ticks.
    /// </summary>
    (float ProductionTime, List<int> Lengths)? WorkshopCycles(bool sacrifice)
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map);
        world.TakeEvents();
        var r = new Run(world);
        var village = r.Village;
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(x => x.Entry!).First(e => e.Definition is BuildingDef { Construction: { ConstructionTime: > 0 } c } d
            && d.Size is 7 or 6 && c.FrameCost.Count > 0 && c.Cost.Count > 0 && d.Production.WorkingMode == BuildingWorkingMode.Producing
            && d.Production.WorkerLimit > 0 && d.Production.Product.Good?.Entry?.Definition is GoodDef { Costs.Count: > 0 });
        var def = (BuildingDef)type.Definition;
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        MapPos cell = MapPos.None;
        foreach (var c in HexGrid.Spiral(castle.Cell, 7))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
            if (queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2)
            {
                cell = c;
                break;
            }
        }
        if (cell.IsNone) return null;
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var flame = PlaceFlame(r, 0);
        if (sacrifice)
        {
            OrderAndDeliver(r, flame, Def(r, "sacrifice_prodSpeed"));
            r.Tick();
            Assert.Equal(0.75f, r.Sacrifices.ProductionSpeedFactor(0));
        }
        var lengths = new List<int>();
        int? began = null;
        r.Tick(7000, () => r.Of<ProductionChanged>().Count(p => p.Event.Id == site.Id && !p.Event.Running) >= 2);
        foreach (var (tick, p) in r.Of<ProductionChanged>().Where(p => p.Event.Id == site.Id))
        {
            if (p.Running) began = tick;
            else if (began is { } b)
            {
                lengths.Add(tick - b);
                began = null;
            }
        }
        Assert.Equal(2, lengths.Count);
        Assert.True(r.Sacrifices.RunningOf(0).Count == (sacrifice ? 1 : 0));
        return (def.Production.ProductionTime, lengths);
    }

    [Heavy]
    [Fact]
    public void TheSameSacrificeSessionTwiceGivesTheSameChecksumsAndState()
    {
        Run? Session()
        {
            if (Open() is not { } r) return null;
            r.HashTicks = true;
            var a = PlaceFlame(r, 0);
            var b = PlaceFlame(r, 1);
            OrderAndDeliver(r, a, Def(r, "sacrifice_carrierSpeed"));
            OrderAndDeliver(r, b, Def(r, "sacrifice_workerPause"));
            Assert.True(r.Do(new StartOrderedSacrifice(b.Id.Value, 0), 1).Accepted);
            r.Tick(300);
            r.Do(new AbortSacrifice(a.Id.Value));
            r.Tick(300);
            return r;
        }
        if (Session() is not { } x || Session() is not { } y) return;
        Assert.Equal(x.Checksums, y.Checksums);
        Assert.Equal(x.World.ComputeStateHash(), y.World.ComputeStateHash());
        Assert.Equal(x.Events.Count, y.Events.Count);
        Assert.True(x.Checksums.Distinct().Count() > 100);
    }
}
