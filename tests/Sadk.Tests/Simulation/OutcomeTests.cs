using Core.Game;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Military.Barracks;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Base;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The barracks training (military.md §3.4), the statistics (players-victory.md §3.11) and the victory conditions (§3.6, §3.7)
/// on a flat fixture map with start castles, against the original's numbers: one soldier per cycle with alternating slots,
/// training and promotion in one cycle, the coin returned by a failed promotion, the castle that never trains; the coin and
/// kill counters, the sampling ticks, the cumulative histories, the cap, the territory share and the strength weights; the
/// eliminations, the lowest winner, the thresholds, the <c>stateTime</c> quirk replayed from the live cases of 2026-10-12, the
/// command 0x2002B in the tick it runs, and determinism.
/// </summary>
public sealed class OutcomeTests
{
    const int W = 24, H = 24;

    static PropertiesHarness Types()
    {
        var h = new PropertiesHarness();
        foreach (var (key, id) in new[] { ("halberd", "00000601"), ("weissbeer", "00000602"), ("crossbow", "00000603"), ("coinBav", "00000604") })
            h.Create(key, "gp_create", id);
        h.Create("casernGood", "gp_create", "00000605");
        h.Call("gp_addCost", G("casernGood"), G("coinBav"), 1);
        foreach (var (key, id, kind, costs) in new[]
                 {
                     ("good_soldierHalberd0", "00000611", 0, new[] { ("halberd", 1), ("weissbeer", 1) }),
                     ("good_soldierHalberd1", "00000612", 0, new[] { ("good_soldierHalberd0", 1), ("coinBav", 1) }),
                     ("good_soldierHalberd2", "00000613", 0, new[] { ("good_soldierHalberd1", 1), ("coinBav", 1) }),
                     ("good_soldierCrossbow0", "00000614", 1, new[] { ("crossbow", 1), ("weissbeer", 1) }),
                 })
        {
            h.Create(key, "gp_create", id);
            h.Call("gp_setType", G(key), 1);
            h.Call("gp_setSettlerType", G(key), 3);
            h.Call("gp_setSoldierType", G(key), kind);
            h.Call("gp_setHealth", G(key), 100);
            foreach (var (good, n) in costs) h.Call("gp_addCost", G(key), G(good), n);
        }
        foreach (var (key, id) in new[] { ("good_builder", "00000621"), ("good_trainer", "00000622") })
        {
            h.Create(key, "gp_create", id);
            h.Call("gp_setType", G(key), 1);
            h.Call("gp_setSettlerType", G(key), key == "good_builder" ? 1 : 0);
        }
        h.Create("remainsSmall", "rm_create", "00000501");
        h.Call("cfg_setConstructTime", 30.0);
        h.Call("mi_setRegenerationRate", 100);
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Call("tp_setConstructor", G("bavarians"), G("good_builder"));
        h.Call("tp_setSoldierUpgradeGoodId", G("bavarians"), G("coinBav"));
        foreach (var g in new[] { "halberd", "weissbeer", "crossbow", "coinBav" }) h.Call("tp_addGood", G("bavarians"), G(g));
        foreach (var g in new[] { "good_soldierHalberd0", "good_soldierHalberd1", "good_soldierHalberd2", "good_soldierCrossbow0" })
            h.Call("tp_addJob", G("bavarians"), G(g));
        h.Call("mi_setSoldierId", G("bavarians"), 0, 0, G("good_soldierHalberd0"));
        h.Call("mi_setSoldierId", G("bavarians"), 0, 1, G("good_soldierHalberd1"));
        h.Call("mi_setSoldierId", G("bavarians"), 0, 2, G("good_soldierHalberd2"));
        h.Call("mi_setSoldierId", G("bavarians"), 1, 0, G("good_soldierCrossbow0"));
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setSize", G("castle"), 4);
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("bp_setTerritoryRange", G("castle"), 9);
        h.Call("bp_setWorkerLimit", G("castle"), 0);
        h.Call("bp_setConstructionTime", G("castle"), -1);
        h.Create("casernNow", "bp_create", "00000202");
        h.Call("bp_setSize", G("casernNow"), 6);
        h.Call("bp_setConstructionTime", G("casernNow"), -1);
        h.Call("bp_setCasern", G("casernNow"), true);
        h.Call("bp_setGoods", G("casernNow"), G("casernGood"), 1);
        h.Call("bp_setWorkerLimit", G("casernNow"), 1);
        h.Call("bp_setStockLimit", G("casernNow"), 6);
        h.Call("bp_setProductionTime", G("casernNow"), 333.0);
        h.Call("bp_setRestTime", G("casernNow"), 55);
        h.Call("bp_setWorkingMode", G("casernNow"), 4);
        h.Call("bp_setWorker", G("casernNow"), G("good_trainer"));
        h.Call("bp_setRemains", G("casernNow"), G("remainsSmall"));
        foreach (var b in new[] { "castle", "casernNow" }) h.Call("tp_addBuilding", G("bavarians"), G(b));
        h.Registry.Freeze();
        return h;
    }

    static readonly Lazy<PropertiesHarness> Shared = new(Types);

    static readonly MapPos[] Starts = { new(5, 5), new(18, 5), new(5, 18), new(18, 18) };

    // land continent 0 on the columns below 12, water continent 1 on the others; row 0 in no continent
    static S2mMap Fixture(int players, uint landCells = 0)
    {
        var m = new S2mMap
        {
            Width = W, Height = H, VertexWidth = 4 * W + 1, VertexHeight = 4 * H + 1, UidCounter = 1000, MinHeight = -100,
        };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        m.Patterns = new int[W * H];
        m.GridStates = Enumerable.Repeat(GridBits.Buildable, W * H).ToArray();
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), W * H).ToArray();
        m.Territory = Enumerable.Repeat(-1, W * H).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[W * H]).ToArray();
        m.Continent = Enumerable.Range(0, W * H).Select(i => i / W == 0 ? -1 : i % W < 12 ? 0 : 1).ToArray();
        m.Continents.Add(new ContinentInfo(0, false, (uint)(12 * (H - 1)), null, Array.Empty<int>()));
        m.Continents.Add(new ContinentInfo(1, true, (uint)(12 * (H - 1)), null, Array.Empty<int>()));
        m.LandCellCount = landCells == 0 ? (uint)(12 * (H - 1)) : landCells;
        m.Info.Name = "fixture";
        m.Info.Width = W;
        m.Info.Height = H;
        for (int i = 0; i < players; i++) m.Info.StartPositions.Add(new Cell(Starts[i].X, Starts[i].Y));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        return m;
    }

    sealed class Run(World world)
    {
        public World World { get; } = world;
        public List<(int Tick, SimEvent Event)> Events { get; } = new();
        public VillageSystem Village => World.System<VillageSystem>();
        public StatisticsSystem Statistics => World.System<StatisticsSystem>();
        public VictorySystem Victory => World.System<VictorySystem>();
        public RegistryEntry Good(string key) => World.Registry!.Get(BaseKinds.Good, key);

        public Building Place(string type, MapPos cell, int owner = 0) =>
            Village.PlaceBuilding(World.System<PlayerTable>()[owner], World.Registry!.Get(BaseKinds.Building, type), cell);

        // one logic tick; the commands run after the counter went up and before the systems, as the original's
        public void Tick(params (IGameCommand Command, int Sender)[] commands)
        {
            World.BeginTick();
            foreach (var (c, s) in commands) Assert.True(World.Execute(c, s).Accepted);
            World.UpdateSystems();
            foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
        }

        public void TickUntil(int tick)
        {
            while (World.Tick < tick) Tick();
        }

        public IEnumerable<int> TicksOf<T>(Func<T, bool> match) where T : SimEvent =>
            Events.Where(e => e.Event is T t && match(t)).Select(e => e.Tick);
    }

    static Run Make(int players = 1, int[]? teams = null, int win = 0, uint landCells = 0, SlotKind kind = SlotKind.LocalHuman,
        bool network = false, int local = 0)
    {
        var world = new World(MatchKit.Catalog(), new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""), WinCondition = win, Network = network,
            Slots = Enumerable.Range(0, 8).Select(i => i < players
                ? new MatchSlot(i == local ? SlotKind.LocalHuman : kind, 0x101, Colour: i, Team: teams?[i] ?? -1, Name: "p" + i)
                : new MatchSlot(Colour: i)).ToArray(),
        }, new WorldInputs(Shared.Value.Registry, Fixture(players, landCells)));
        world.TakeEvents();
        return new Run(world);
    }

    static string[] Keys(IEnumerable<RegistryEntry> goods) => goods.Select(g => g.Key).ToArray();

    // a barracks with its worker arrived, after the first tick (the first-occupancy latch files its requests)
    static Building Barracks(Run run)
    {
        var b = run.Place("casernNow", new MapPos(7, 9));
        var trainer = run.World.System<SettlerSystem>().CreateSettler(0, b.Entrance, run.Good("good_trainer"), false)!;
        run.Village.LinkWorker(b, trainer.Id);
        trainer.State = 0x23;
        run.Tick();
        return b;
    }

    static void Deliver(Run run, Building b, params string[] goods)
    {
        foreach (var g in goods) run.Village.CollectGoods(b, run.Good(g));
    }

    [Fact]
    public void ABarracksTrainsOneLevel0SoldierPerCycleAndItsSlotsAlternateFromSlot0()
    {
        var run = Make();
        var b = Barracks(run);
        var t = b.Training!;
        Assert.Equal(new[] { "good_soldierHalberd0", "good_soldierCrossbow0" }, t.Slots.Select(s => s.Good!.Key));
        Assert.True(t.Slots.All(s => s.Enabled) && t.Upgrade.Enabled);
        Assert.Equal((1, 1), (t.CurrentSlotIndex, t.Upgrade.SoldierType));
        // the latch's RequestAllInputs hands over to UpdateInputRequests: every required good up to stock limit 6 × its amount
        Assert.Equal(Enumerable.Repeat("halberd", 6).Concat(Enumerable.Repeat("weissbeer", 12)).Concat(Enumerable.Repeat("crossbow", 6))
            .Concat(Enumerable.Repeat("coinBav", 6)), Keys(b.NeedGoods));
        Assert.False(run.Village.CanStartProduction(b));
        Deliver(run, b, "halberd", "weissbeer");
        Assert.True(run.Village.CanStartProduction(b));
        run.Village.StartProductionCycle(b);
        Assert.Equal(0, t.CurrentSlotIndex);                    // advanced from 1: the sword slot goes first
        Assert.True(t.Slots[0].Running && t.Running && b.Production.CycleRunning);
        Assert.Equal(0, b.InputStock.TotalUnits);
        Assert.Equal(30, b.Requests.Count);                     // consumed and requested again at once
        Assert.Equal(333f, run.Village.ProductionDuration(b));
        run.Village.OnProductionFinished(b);
        Assert.Equal(1, b.OutputStock.GetCount(run.Good("good_soldierHalberd0")));
        Assert.False(t.Slots[0].Running || t.Running || b.Production.CycleRunning);
        Assert.Equal(1, run.Statistics[0].History(run.Good("good_soldierHalberd0"))![^1]);
        // both slots ready: the index advances to the bow slot, then back to the sword slot
        Deliver(run, b, "halberd", "weissbeer", "crossbow", "weissbeer");
        run.Village.StartProductionCycle(b);
        Assert.Equal(1, t.CurrentSlotIndex);
        run.Village.OnProductionFinished(b);
        Assert.Equal(1, b.OutputStock.GetCount(run.Good("good_soldierCrossbow0")));
        run.Village.StartProductionCycle(b);
        Assert.Equal(0, t.CurrentSlotIndex);
        run.Village.OnProductionFinished(b);
        Assert.Equal(2, b.OutputStock.GetCount(run.Good("good_soldierHalberd0")));
    }

    [Fact]
    public void WithACoinAndALevel0SoldierOneCycleTrainsAndPromotes()
    {
        var run = Make();
        var b = Barracks(run);
        var t = b.Training!;
        b.OutputStock.AddOne(run.Good("good_soldierHalberd0"));
        Deliver(run, b, "halberd", "weissbeer", "coinBav");
        int coinRequests = b.Requests.CountRequested(run.Good("coinBav"));
        run.Village.StartProductionCycle(b);
        Assert.True(t.Slots[0].Running && t.Upgrade.Active);
        Assert.Equal(1, b.InputStock.GetCount(run.Good("coinBav")));      // the promotion takes the coin only at the end
        run.Village.OnProductionFinished(b);
        // trained one level 0, promoted one level 0 with the coin to level 1 (kind 1 flipped to 0 first)
        Assert.Equal(1, b.OutputStock.GetCount(run.Good("good_soldierHalberd0")));
        Assert.Equal(1, b.OutputStock.GetCount(run.Good("good_soldierHalberd1")));
        Assert.Equal(0, b.OutputStock.GetCount(run.Good("coinBav")) + b.InputStock.GetCount(run.Good("coinBav")));
        Assert.Equal(0, t.Upgrade.SoldierType);
        Assert.False(t.Upgrade.Active);
        Assert.Equal(coinRequests + 1, b.Requests.CountRequested(run.Good("coinBav")));
        var stats = run.Statistics[0];
        Assert.Equal(1, stats.History(run.Good("good_soldierHalberd0"))![^1]);
        Assert.Equal(1, stats.History(run.Good("good_soldierHalberd1"))![^1]);
        Assert.Equal(0, stats.CoinCount);                       // no coin was produced
    }

    [Fact]
    public void AFailedPromotionReturnsTheCoinToTheInputStock()
    {
        var run = Make();
        var b = Barracks(run);
        var t = b.Training!;
        var halberd0 = run.Good("good_soldierHalberd0");
        b.OutputStock.AddOne(halberd0);
        Deliver(run, b, "coinBav");
        Assert.True(run.Village.CanStartProduction(b));          // the promotion alone can start a cycle
        run.Village.StartProductionCycle(b);
        Assert.True(t.Upgrade.Active && !t.Slots[0].Running && !t.Slots[1].Running);
        b.OutputStock.RemoveOne(halberd0);                      // the soldier leaves during the cycle
        run.Village.OnProductionFinished(b);
        Assert.Equal(1, b.InputStock.GetCount(run.Good("coinBav")));
        Assert.Equal(0, b.OutputStock.GetCount(run.Good("coinBav")));
        Assert.False(t.Upgrade.Active);
        Assert.Equal(1, t.Upgrade.SoldierType);                 // two tries: 1 → 0 → 1
    }

    [Fact]
    public void TheCastleHasItsTrainingSwitchedOffAndNeverTrains()
    {
        var run = Make();
        var castle = run.Village.Buildings.Single(b => b.Definition.Depot);
        var t = castle.Training!;
        Assert.True(t.Slots.All(s => !s.Enabled) && !t.Upgrade.Enabled && !t.IsAnyEnabled);
        Assert.False(castle.ProductionEnabled);
        Assert.Empty(castle.NeedGoods);
        castle.InputStock.AddEntry(run.Good("halberd"), 1);
        castle.InputStock.AddEntry(run.Good("weissbeer"), 1);
        Assert.False(run.Village.CanStartProduction(castle));
        // a plain building carries the component too, on as constructed
        var b = run.Place("casernNow", new MapPos(7, 9));
        Assert.True(b.Training!.IsAnyEnabled);
    }

    [Fact]
    public void TheTrainingCommandsToggleAPartAndResynchroniseTheRequests()
    {
        var run = Make();
        var b = Barracks(run);
        Deliver(run, b, "crossbow");
        run.Tick((new ToggleCasernTraining(b.Id.Value, 1), 0));
        Assert.False(b.Training!.Slots[1].Enabled);
        Assert.Equal(0, b.Requests.CountRequested(run.Good("crossbow")));       // every crossbow request cancelled
        Assert.Equal(1, b.OutputStock.GetCount(run.Good("crossbow")));          // the delivered one moved out
        Assert.Equal(12, b.Requests.CountRequested(run.Good("weissbeer")));     // still needed by slot 0: nothing cancelled
        Assert.False(run.World.Execute(new ToggleCasernTraining(b.Id.Value, 2), 0).Accepted);
        run.Tick((new ToggleCasernUpgrade(b.Id.Value), 0));
        Assert.False(b.Training.Upgrade.Enabled);
        Assert.Equal(0, b.Requests.CountRequested(run.Good("coinBav")));
        // switched on again: the crossbow comes back from the output stock and the rest is requested
        run.Tick((new ToggleCasernTraining(b.Id.Value, 1), 0));
        Assert.Equal(1, b.InputStock.GetCount(run.Good("crossbow")));
        Assert.Equal(5, b.Requests.CountRequested(run.Good("crossbow")));
        Assert.Single(run.Events, e => e.Event is TrainingChanged { } c && c.Id == b.Id && e.Tick == 1);
    }

    [Fact]
    public void TheCoinCounterCountsCallsAndTheKillCounterCreditedHits()
    {
        var run = Make();
        run.Tick();
        var s = run.Statistics;
        var coin = run.Good("coinBav");
        s.AddGoodAmount(0, coin, 5);
        s.AddGoodAmount(0, coin, 1);
        s.AddGoodAmount(0, run.Good("halberd"), 3);
        Assert.Equal(2, s[0].CoinCount);
        Assert.Equal(new[] { 0, 6 }, s[0].History(coin));        // seeded [0], committed at tick 0, then the amounts
        Assert.Equal(new[] { 0, 3 }, s[0].History(run.Good("halberd")));
        s.AddKill(0);
        s.AddKill(0);
        s.AddKill(9);                                           // outside the table: nothing
        Assert.Equal(2, s[0].KillCount);
        // the counters reach the series: coins at phase 1, kills at the period's commit
        run.TickUntil(1200);
        Assert.Equal(new[] { 2, 2 }, s[0].Series(5));        // ticks 1 and 601
        Assert.Equal(new[] { 0, 2, 2 }, s[0].Series(7));
    }

    [Fact]
    public void TheSeriesAreSampledOnTheirPhaseTicksAndTheHistoriesAreCumulative()
    {
        var run = Make();
        run.Tick();                                             // tick 0
        var s = run.Statistics;
        var halberd = run.Good("halberd");
        run.TickUntil(100);
        s.AddGoodAmount(0, halberd, 3);
        run.TickUntil(700);
        s.AddGoodAmount(0, halberd, 2);
        run.TickUntil(1205);
        for (int series = 0; series < 8; series++)
        {
            int phase = series switch { 0 or 7 => 0, 3 or 5 => 1, 1 => 2, 2 or 4 => 3, _ => 4 };
            Assert.Equal(new[] { phase, 600 + phase, 1200 + phase }, run.TicksOf<StatisticsSampled>(e => e.Player == 0 && e.Series == series));
        }
        Assert.Empty(run.TicksOf<StatisticsSampled>(e => e.Player != 0));
        Assert.Equal(new[] { 0, 3, 5, 5 }, s[0].History(halberd));
        Assert.Equal(3, s[0].Series(0).Count);
        Assert.Equal(1, s[0].Series(1)[0]);                     // the castle
        // the cap: 960 samples, the oldest dropped
        var p = new PlayerStatistics();
        for (int i = 0; i < 1000; i++) p.AddSample(4, i);
        Assert.Equal(960, p.Series(4).Count);
        Assert.Equal(40, p.Series(4)[0]);
        Assert.Equal(960, PlayerStatistics.Cap);
    }

    [Fact]
    public void TheTerritoryShareCountsOwnedLandCellsOverTheLandCellCount()
    {
        var run = Make();
        run.Tick();
        var map = run.World.System<MapSystem>();
        int owned = 0, total = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int owner = map.TerritoryAt(new MapPos(x, y));
                if (owner == 0) total++;
                if (owner == 0 && x < 12 && y > 0) owned++;
            }
        Assert.True(total > owned && owned > 0);                // the castle's territory reaches water and row 0
        var s = run.Statistics[0];
        Assert.Equal(owned, s.RegionSize);
        Assert.Equal(owned * 100 / (12 * (H - 1)), s.Series(0)[0]);
    }

    [Fact]
    public void TheMilitaryStrengthWeighsLevels1To4AsOneOneTwoThreeFour()
    {
        Assert.Equal(new[] { 1, 1, 1, 2, 3, 4 }, new[] { -1, 0, 1, 2, 3, 4 }.Select(StatisticsSystem.StrengthWeight));
        var run = Make();
        run.Tick();
        var p = run.World.System<PlayerTable>()[0];
        p.Stock.Clear();
        foreach (var (key, n) in new[] { ("good_soldierHalberd0", 2), ("good_soldierHalberd1", 3), ("good_soldierHalberd2", 4), ("good_soldierCrossbow0", 1) })
            p.Stock.Add(run.Good(key).OriginalId!.Value, n);
        Assert.Equal(2 * 1 + 3 * 1 + 4 * 2 + 1 * 1, run.Statistics.ComputeMilitaryStrengthPerPlayer()[0]);
        run.World.System<SettlerSystem>().CreateSettler(0, new MapPos(8, 8), run.Good("good_soldierHalberd2"), false);
        Assert.Equal(14 + 2, run.Statistics.ComputeMilitaryStrengthPerPlayer()[0]);
    }

    // the two machines of one network match: each with its own player as the local human, the other remote
    static (Run A, Run B) TwoMachines(int win) =>
        (Make(players: 2, win: win, kind: SlotKind.RemoteHuman, network: true, local: 0),
         Make(players: 2, win: win, kind: SlotKind.RemoteHuman, network: true, local: 1));

    [Fact]
    public void TheLocalVictoryQuestDiffersPerMachineAndStaysOutOfTheStateHash()
    {
        // mode 1: quest 0 is each machine's own player's (VictoryCond_Update S 00535d70 with FindLocalPlayer S 005bdda0)
        var (a, b) = TwoMachines(win: 1);
        Assert.Equal(LocalOutcomeWrites.VictoryQuest, a.Victory.LocalOutcome);
        a.TickUntil(40);
        b.TickUntil(40);
        a.Tick((new PlayerLeft(1), -1));
        b.Tick((new PlayerLeft(1), -1));
        a.Tick();
        b.Tick();
        var qa = a.World.System<MapScriptSystem>().Quests[0];
        var qb = b.World.System<MapScriptSystem>().Quests[0];
        // the winner's machine finishes the quest, the loser's fails it
        Assert.Equal((true, false), (qa.Finished, qa.Failed));
        Assert.Equal((false, true), (qb.Finished, qb.Failed));
        Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
        Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
    }

    [Fact]
    public void ModeFivesLocalWinnerDiffersPerMachineAndStaysOutOfTheStateHash()
    {
        // mode 5 without main quests: each machine declares its own player the winner at the first tick (S 00535990)
        var (a, b) = TwoMachines(win: 5);
        Assert.Equal(LocalOutcomeWrites.Conditions | LocalOutcomeWrites.QuestVisibility, a.Victory.LocalOutcome);
        a.Tick();
        b.Tick();
        Assert.Equal((true, false), (a.Victory.Conditions.Won[0], a.Victory.Conditions.Won[1]));
        Assert.Equal((false, true), (b.Victory.Conditions.Won[0], b.Victory.Conditions.Won[1]));
        Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
        Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
    }

    [Fact]
    public void ModeOneDeclaresTheWinnerInTheTickTheLastEnemyCastleGoesAndCommand2002BRunsBeforeIt()
    {
        var run = Make(players: 2, win: 1);
        run.Tick();
        // the unused slots are eliminated on the first tick
        Assert.Equal(Enumerable.Range(2, 6), run.Events.Select(e => e.Event).OfType<PlayerDefeated>().Select(d => d.Index));
        Assert.All(run.Events.Select(e => e.Event).OfType<PlayerDefeated>(), d => Assert.False(d.WasActive));
        Assert.Equal(new[] { 0, 0, 1, 1, 1, 1, 1, 1 }, run.Victory.Conditions.State);
        // quest 0 is the win condition, and its text the local player's progress (quests-sacrifices-stats.md §3.1.4)
        Assert.Single(run.Events, e => e.Event is QuestChanged { Slot: 0, Id: "!VictoryCond_1", Kind: 0, Visible: true, Text: "" });
        var quest0 = run.World.System<MapScriptSystem>().Quests[0];
        Assert.Equal(("!VictoryCond_1", "0/1", false), (quest0.Id, quest0.Text, quest0.Finished));
        Assert.Equal((0, 1), run.Victory.ProgressOf(0));
        run.TickUntil(40);
        run.Tick((new PlayerLeft(1), -1));                      // tick 41
        Assert.Null(run.Victory.FindHeadquarters(1));
        Assert.Equal(new[] { 41 }, run.TicksOf<PlayerDefeated>(d => d.Index == 1));
        var decided = Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        Assert.Equal((0, 41), (decided.Declared, decided.Tick));
        Assert.Equal(new[] { 0 }, decided.Winners);
        Assert.Empty(decided.Losers);                            // player 1 was eliminated, not lost
        Assert.Equal((1, 1), run.Victory.ProgressOf(0));
        Assert.Equal(new[] { 41, 41 }, run.Victory.Conditions.StateTime.Take(2));
        run.TickUntil(60);
        Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());   // declared once
        Assert.True(run.World.Execute(new PlayerLeft(5), -1).Accepted);          // no castle: nothing
    }

    [Fact]
    public void AModsSystemHasASlotWithoutACastleOutAtOnceAndOnlyOnce()
    {
        var run = Make(players: 2, win: 1);
        run.TickUntil(10);
        Assert.Equal(VictoryConditions.Playing, run.Victory.Conditions.State[1]);
        run.Victory.CheckPlayerEliminated(1);                    // it still owns its castle: nothing
        Assert.Equal(VictoryConditions.Playing, run.Victory.Conditions.State[1]);
        run.Village.RemoveBuilding(run.Victory.FindHeadquarters(1)!, true);
        run.Victory.CheckPlayerEliminated(1);
        Assert.Equal((VictoryConditions.Eliminated, 10), (run.Victory.Conditions.State[1], run.Victory.Conditions.StateTime[1]));
        var defeated = run.World.TakeEvents().OfType<PlayerDefeated>().ToList();
        Assert.Equal(1, Assert.Single(defeated).Index);
        run.Victory.CheckPlayerEliminated(1);                    // out already: no second elimination
        run.Victory.CheckPlayerEliminated(9);                    // no slot
        Assert.Empty(run.World.TakeEvents().OfType<PlayerDefeated>());
        run.Tick();
        Assert.Empty(run.Events.Where(e => e.Tick == 11).Select(e => e.Event).OfType<PlayerDefeated>());
    }

    [Theory]
    [InlineData(new[] { 0, 0, 1, 1 }, 1, 146, 0, 246, 2, new[] { 1, 1, 0, 0 }, new[] { false, false, true, true }, new[] { 246, 146, 246, 0 })]
    [InlineData(new[] { 0, 1, 0, 1 }, 2, 177, 0, 277, 1, new[] { 1, 0, 1, 0 }, new[] { false, true, false, true }, new[] { 277, 277, 177, 0 })]
    public void TheStateTimeQuirkReplaysTheLiveCases(int[] teams, int first, int firstTick, int second, int secondTick, int declared,
        int[] states, bool[] won, int[] stateTimes)
    {
        var run = Make(players: 4, teams: teams, win: 1);
        run.TickUntil(firstTick - 1);
        run.Tick((new PlayerLeft(first), -1));
        Assert.Empty(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        run.TickUntil(secondTick - 1);
        run.Tick((new PlayerLeft(second), -1));
        run.Tick();
        var decided = Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        Assert.Equal((declared, secondTick), (decided.Declared, decided.Tick));
        var c = run.Victory.Conditions;
        Assert.Equal(states, c.State.Take(4));
        Assert.Equal(won, c.Won.Take(4));
        Assert.Equal(stateTimes, c.StateTime.Take(4));
    }

    [Fact]
    public void ModeTwoDeclaresTheLowestSideAboveSeventyFourPercentAtTheSample()
    {
        // 100 land cells: each castle's territory on land is above 74 % of it
        var run = Make(players: 4, teams: new[] { 0, 1, 1, 2 }, win: 2, landCells: 100);
        run.Tick();
        var decided = Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        // players 0 and 2 stand on land (columns below 12), 1 and 3 on water; the lowest index wins at tick 0
        Assert.True(run.Statistics[0].LatestValue(0) > 74);
        Assert.Equal((0, 0), (decided.Declared, decided.Tick));
        Assert.Equal(new[] { 0 }, decided.Winners);
        Assert.Equal(new[] { 1, 2, 3 }, decided.Losers);
        Assert.Equal(new[] { 0, 2, 2, 2 }, run.Victory.Conditions.State.Take(4));
        Assert.Equal(new[] { 0, 0, 0, 0 }, run.Victory.Conditions.StateTime.Take(4));
    }

    [Fact]
    public void ModeThreeNeedsMoreThanNinetyNineCoinEventsOfASide()
    {
        var run = Make(players: 2, teams: new[] { 0, 1 }, win: 3);
        run.Tick();
        var coin = run.Good("coinBav");
        for (int i = 0; i < 99; i++) run.Statistics.AddGoodAmount(0, coin, 5);
        run.Tick();
        Assert.Empty(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        Assert.Equal((99, 100), run.Victory.ProgressOf(0));
        run.Statistics.AddGoodAmount(0, coin, 1);
        run.Tick();
        var decided = Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        Assert.Equal((0, 2), (decided.Declared, decided.Tick));
        Assert.Equal(VictoryConditions.Lost, run.Victory.Conditions.State[1]);
    }

    [Fact]
    public void ModeZeroNeverDeclaresAndTheDefeatLetterGoesToTheOtherHumansOfANetworkMatch()
    {
        var run = Make(players: 2, win: 0, kind: SlotKind.RemoteHuman, network: true);
        run.Tick();
        run.Tick((new PlayerLeft(1), -1));
        run.TickUntil(10);
        Assert.Empty(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        Assert.Equal(VictoryConditions.Eliminated, run.Victory.Conditions.State[1]);
        var letter = Assert.Single(run.Events.Select(e => e.Event).OfType<MessagePosted>(), m => m.MessageKey == "!DEFEAT");
        Assert.Equal((0, 8), (letter.Player, letter.Type));
        Assert.Equal(new[] { "p1", "1" }, letter.Args);
        // S 00535b90: GetTextCStr("!DEFEAT") + ": " + name + " (" + index + ")", stored as the message's text with no argument
        Assert.Equal(VictorySystem.DefeatLetterFormat, letter.TextFormat);
        var listed = new Core.Game.Rendering.Messages.MessageStore().Post(letter);
        Assert.Equal($"{Sadk.Engine.Text.Locale.FetchMap("!DEFEAT")}: p1 (1)", listed.Key);
        Assert.Equal(("", 8), (listed.Arg, listed.Type));
        // offline the original writes no letter (network mode 0, S 004083d0), also when the map stores a kind-3 slot (C01, C04)
        var offline = Make(players: 2, win: 0);
        offline.Tick();
        offline.Tick((new PlayerLeft(1), -1));
        Assert.DoesNotContain(offline.Events, e => e.Event is MessagePosted { MessageKey: "!DEFEAT" });
        var stored = Make(players: 2, win: 0, kind: SlotKind.RemoteHuman);
        stored.Tick();
        stored.Tick((new PlayerLeft(1), -1));
        Assert.Equal(VictoryConditions.Eliminated, stored.Victory.Conditions.State[1]);
        Assert.DoesNotContain(stored.Events, e => e.Event is MessagePosted { MessageKey: "!DEFEAT" });
    }

    [Fact]
    public void TheIgnoreDistanceToggleChangesTheSendersFlagAndRefusesAnIndexOutsideTheTable()
    {
        var run = Make(players: 2);
        run.Tick((new ToggleIgnoreDistance(1), 0));
        Assert.True(run.World.System<PlayerTable>()[0].Military.IgnoresDistanceTo(1));
        Assert.False(run.World.System<PlayerTable>()[1].Military.IgnoresDistanceTo(0));
        run.Tick((new ToggleIgnoreDistance(1), 0));
        Assert.False(run.World.System<PlayerTable>()[0].Military.IgnoresDistanceTo(1));
        Assert.False(run.World.Execute(new ToggleIgnoreDistance(8), 0).Accepted);
        Assert.False(run.World.Execute(new ToggleIgnoreDistance(-1), 0).Accepted);
    }

    [Fact]
    public void AFreeGameOnAShippedMapIsWonInTheTickTheEnemyCastleIsRemoved()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.Setup(map) with { WinCondition = 1 });
        world.TakeEvents();
        var run = new Run(world);
        run.Tick();
        // slot 0 the human, slot 1 the computer; the unused slots go on the first tick
        Assert.Equal(new[] { 0, 0, 1, 1, 1, 1, 1, 1 }, run.Victory.Conditions.State);
        Assert.Equal((0, 1), run.Victory.ProgressOf(0));
        for (int p = 0; p < 2; p++)
        {
            Assert.InRange(run.Statistics[p].Series(0)[0], 1, 74);   // both start territories on land
            Assert.True(run.Statistics[p].RegionSize > 0);
        }
        run.TickUntil(29);
        // the field military is not merged: the castle is removed as a conquest's RemoveBuilding(spill) would, between ticks
        var castle = run.Victory.FindHeadquarters(1)!;
        run.Village.RemoveBuilding(castle, true);
        Assert.Empty(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        run.Tick();
        Assert.Equal(new[] { 30 }, run.TicksOf<PlayerDefeated>(d => d.Index == 1));
        var decided = Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());
        Assert.Equal((0, 30), (decided.Declared, decided.Tick));
        Assert.Equal(new[] { 0 }, decided.Winners);
        Assert.True(run.Victory.IsVictoryReached(0));
        run.TickUntil(40);                                      // the simulation goes on
        Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());
    }

    [Heavy]
    [Fact]
    public void TheSameSessionGivesTheSameStateEveryTick()
    {
        List<uint> Session()
        {
            var run = Make(players: 4, teams: new[] { 0, 1, 0, 1 }, win: 1);
            var b = run.Place("casernNow", new MapPos(7, 9));
            var hashes = new List<uint>();
            for (int t = 0; t < 1300; t++)
            {
                if (t == 650) run.Tick((new PlayerLeft(1), -1), (new ToggleCasernTraining(b.Id.Value, 0), 0));
                else if (t == 900) run.Tick((new PlayerLeft(3), -1));
                else run.Tick();
                if (t % 50 == 0) run.Statistics.AddGoodAmount(t % 4, run.Good("coinBav"), 1);
                hashes.Add(run.World.ComputeStateHash() ^ run.World.ComputeStateHash());
            }
            Assert.Single(run.Events.Select(e => e.Event).OfType<MatchDecided>());
            return hashes;
        }
        Assert.Equal(Session(), Session());
    }
}
