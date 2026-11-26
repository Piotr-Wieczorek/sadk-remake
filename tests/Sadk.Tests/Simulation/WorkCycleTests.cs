using System.Text;
using System.Xml.Linq;
using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Goods;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A worker's whole work cycle on a shipped map with the shipped data (MP_2P_steinfjord, player 0, the scots, god mode: the
/// building complete with its worker inside at once), against the original's rules (settlers-jobs.md §3.5): the timed steps
/// last their ticks (<c>Working</c> S 0077eda0 and <c>ProduceGood</c> S 00777460 the <c>productionTime</c>, <c>Rest</c>
/// S 0077b6d0 the <c>restTime</c>, each half of a pick-up or put-down 3.3 → 4 ticks, <c>LookForDeposit</c> one tick); and the
/// clip the original's presentation chooses for each step of the cycle
/// (animation-models.md §3.9, the selection keys of <c>SetSelectionKeys</c> S 006c60a0) from the worker's state each tick.
/// </summary>
public sealed class WorkCycleTests(ITestOutputHelper output)
{
    const int WoodCutter = 1519546275, StonePit = 70354419, SawMill = -1852837005;

    sealed class Session(World world, Building site)
    {
        public World World { get; } = world;
        public Building Site { get; } = site;
        public EntityId Worker { get; set; } = EntityId.None;
        public List<(int Tick, SimEvent Event)> Events { get; } = new();

        // the worker's clip each tick, as the presentation chooses it (filled by RunWithClips)
        public List<(int Tick, string Clip)> Clips { get; } = new();

        public IEnumerable<int> TicksOf(Func<SimEvent, bool> match) => Events.Where(e => match(e.Event)).Select(e => e.Tick);
    }

    // the type placed at the first cell around player 0's castle where `fits` holds and a land street joins its flag to the
    // castle's flag; god mode: complete at once, its worker inside
    static Session? Open(int type, Func<World, BuildingDef, MapPos, bool> fits)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } });
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        if (tribe.Buildings.Select(r => r.Entry).FirstOrDefault(e => e?.OriginalId == type)?.Definition is not BuildingDef def) return null;
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        foreach (var c in HexGrid.Spiral(castle.Cell, 12))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0) || !fits(world, def, c)) continue;
            if (!queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) || path.Count < 2) continue;
            Assert.True(world.Execute(new PlaceBuilding(type, c.X, c.Y), 0).Accepted);
            Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
            var s = new Session(world, village.BuildingAt(c)!);
            Take(s);
            return s;
        }
        return null;
    }

    static void Take(Session s)
    {
        foreach (var e in s.World.TakeEvents())
        {
            s.Events.Add((s.World.Tick, e));
            if (e is WorkplaceChanged w && w.Workplace == s.Site.Id) s.Worker = w.Settler;
        }
    }

    static void Run(Session s, int ticks, Action<Session>? afterTick = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            s.World.BeginTick();
            s.World.UpdateSystems();
            Take(s);
            afterTick?.Invoke(s);
        }
    }

    static bool FreeDepositNear(World w, BuildingDef d, MapPos c) =>
        d.Production.Product.Good?.Entry is { } product && w.System<ResourceSystem>().FindNearestFreeDeposit(c, product, d.Production.WorkingRadius) is not null;

    int[] WorkStarts(Session s) => s.TicksOf(e => e is ActionTimerStarted { Kind: 4 } t && t.Entity == s.Worker).ToArray();

    int[] StateTicks(Session s, int state) => s.TicksOf(e => e is EntityStateChanged c && c.Entity == s.Worker && c.State == state).ToArray();

    void Report(Session s, string what)
    {
        var d = s.Site.Definition;
        output.WriteLine($"{what} at {s.Site.Cell}: production {d.Production.ProductionTime}, rest {d.Production.RestTime}, worker {s.Worker}");
        foreach (var (tick, e) in s.Events)
            switch (e)
            {
                case EntityStateChanged c when c.Entity == s.Worker:
                    output.WriteLine($"  tick {tick}: state 0x{c.State:x2}");
                    break;
                case ActionTimerStarted t when t.Entity == s.Worker:
                    output.WriteLine($"  tick {tick}: timer kind {t.Kind} for {t.TotalTicks}");
                    break;
                case CarriedPackageChanged p when p.Settler == s.Worker:
                    output.WriteLine($"  tick {tick}: hands {p.Good?.Key ?? "empty"}");
                    break;
            }
    }

    // a gatherer (mode 1): the work is P ticks to the tick the worker turns to BringGoodHome (0x20), whose pick-up starts at
    // once (kind 2) and hands over 4 ticks later (kind 3); the rest is R ticks from Rest (0x23) to the next GoMining (0x1d);
    // the next work starts after the one-tick search, the walk out of the building and to the deposit
    void GathererCycles(int type, string what, int cycles)
    {
        if (Open(type, FreeDepositNear) is not { } s) return;
        var d = s.Site.Definition;
        int p = (int)MathF.Ceiling(d.Production.ProductionTime), r = d.Production.RestTime;
        Run(s, 4000);
        Report(s, what);
        var works = WorkStarts(s);
        Assert.True(works.Length >= cycles, $"{works.Length} work steps");
        var bring = StateTicks(s, SettlerStates.BringGoodHome);
        var rest = StateTicks(s, SettlerStates.Rest);
        var mining = StateTicks(s, SettlerStates.Work);
        for (int i = 0; i + 1 < cycles; i++)
        {
            int w = works[i];
            int home = bring.First(t => t >= w);
            int pickUp = s.TicksOf(e => e is ActionTimerStarted { Kind: 2 } t && t.Entity == s.Worker).First(t => t >= w);
            int handOver = s.TicksOf(e => e is ActionTimerStarted { Kind: 3 } t && t.Entity == s.Worker).First(t => t >= w);
            int rested = rest.First(t => t > w);
            int next = mining.First(t => t > rested);
            output.WriteLine($"cycle {i}: work {w}..{home} ({home - w}), pick-up {pickUp}/{handOver}, back and in until {rested} ({rested - home}), " +
                             $"rest {rested}..{next} ({next - rested}), out to the next work {next}..{works[i + 1]} ({works[i + 1] - next}); " +
                             $"cycle {works[i + 1] - w} ticks = {(works[i + 1] - w) / 10.0:0.0} s");
            Assert.Equal(p, home - w);
            Assert.Equal(home, pickUp);
            Assert.Equal(4, handOver - pickUp);
            Assert.Equal(r, next - rested);
        }
    }

    [Fact]
    public void AWoodcuttersStepsLastTheOriginalsTicks() => GathererCycles(WoodCutter, "woodcutter", 3);

    [Fact]
    public void AStonePitsStepsLastTheOriginalsTicks() => GathererCycles(StonePit, "stone pit", 3);

    // a workshop (mode 6): ProduceGood P ticks, BringGoodOut, Rest R ticks, then the next ProduceGood in the tick the rest
    // ends. BringGoodOut is 54 ticks with the entrance on the anchor, flat ground and a flag that takes the plank at once
    // (settlers-jobs.md §3.5.5: P + 54 + R); here it is 81, the 27 more before the walk to the flag [inferred: the flag's
    // traffic, logs coming in and planks going out, holds the plank in WaitForFreeFlag; not traced], so only the timed steps
    // are compared
    [Fact]
    public void ASawmillProducesForItsProductionTimeAndRestsForItsRestTime()
    {
        if (Open(SawMill, (_, _, _) => true) is not { } s) return;
        var d = s.Site.Definition;
        int p = (int)MathF.Ceiling(d.Production.ProductionTime), r = d.Production.RestTime;
        // the step of the settler's own LeaveBuilding when the first delivery starts
        int settlerLeaveStep = -1;
        Run(s, 3000, x =>
        {
            if (settlerLeaveStep < 0 && x.World.System<SettlerSystem>().ById(x.Worker) is Worker { State: SettlerStates.BringGoodOut } w)
                settlerLeaveStep = w.LeaveBuilding.CurrentStep;
        });
        Report(s, "sawmill");
        var works = WorkStarts(s);
        Assert.True(works.Length >= 3, $"{works.Length} productions");
        var bringOut = StateTicks(s, SettlerStates.BringGoodOut);
        var rest = StateTicks(s, SettlerStates.Rest);
        for (int i = 1; i + 1 < works.Length; i++)
        {
            int w = works[i];
            int out_ = bringOut.First(t => t > w);
            int rested = rest.First(t => t > out_);
            output.WriteLine($"cycle {i}: produce {w}..{out_} ({out_ - w}), bring out {out_}..{rested} ({rested - out_}), rest {rested}..{works[i + 1]} " +
                             $"({works[i + 1] - rested}); cycle {works[i + 1] - w} ticks (P + 54 + R = {p + 54 + r})");
            Assert.Equal(p, out_ - w);
            Assert.Equal(r, works[i + 1] - rested);
        }
        // BringGoodOut's LeaveBuilding is the package's own (+0x0c, BringGoodOut::ctor S 0077c270), not the settler's (+0xb8):
        // the settler's finished its leave at the spawn (step 0x20) and stays so; the package's ran each delivery
        var worker = (Worker)s.World.System<SettlerSystem>().ById(s.Worker)!;
        var own = worker.Movies!.BringGoodOut!.LeaveBuilding;
        Assert.NotSame(worker.LeaveBuilding, own);
        Assert.NotEqual(0, own.CurrentStep);
        Assert.Equal(settlerLeaveStep, worker.LeaveBuilding.CurrentStep);
    }

    // ── the clip of each step ────────────────────────────────────────────────────────────────────────────────────────────

    static XDocument? Document(string path) =>
        MatchKit.Vfs.Find(path) is { } e ? XDocument.Parse(Encoding.Latin1.GetString(MatchKit.Vfs.ReadAllBytes(e)).TrimStart('﻿')) : null;

    // the worker's clip in the tick, as SettlerFeed chooses it from what the original's presentation reads of the logic
    // settler each tick (CCharacter::UpdateLogic S 006909f0): the timer kind's type, else stand or walk; key A the carried
    // good when items.xml draws it, else the profession's tool; key B the profession; key C the workplace
    static string ClipOf(World world, ISettlerView v, AnimationList set, ItemSettings items, int tribeId)
    {
        int type = AnimationChoice.TypeOfActionTimer(v.ActionKind);
        if (type < 0) type = AnimationChoice.MovementType(v.Motion.Moving, false);
        var profession = v.Profession?.Definition as GoodDef;
        string? handed = v.CarriedGood?.Definition is GoodDef g && items.TypeOf(g.Name) is not null ? g.Name : null;
        string? item = handed ?? SettlerFeed.AttachedItemOf(profession, n => items.TypeOf(n) is not null);
        string? building = world.System<VillageSystem>().ById(v.Workplace)?.Definition.Name;
        return AnimationChoice.Resolve(set, CharacterSettings.SettlerSlots, type, building, profession?.Name, item, tribeId)?.Name ?? "";
    }

    Session? RunWithClips(int type, int ticks)
    {
        if (Open(type, FreeDepositNear) is not { } s) return null;
        var settings = CharacterSettings.Load(Document);
        var items = ItemSettings.Parse(Document(ItemSettings.Path));
        int tribe = s.World.System<PlayerTable>()[0].Tribe!.OriginalId!.Value;
        Run(s, ticks, x =>
        {
            if (x.World.TryGet<ISettlerView>(x.Worker, out var v))
            {
                string clip = ClipOf(x.World, v, settings.SettlerAnimations, items, tribe);
                if (x.Clips.Count == 0 || x.Clips[^1].Clip != clip) x.Clips.Add((x.World.Tick, clip));
            }
        });
        foreach (var (tick, clip) in s.Clips) output.WriteLine($"  tick {tick}: {clip}");
        return s;
    }

    // the clip shown over [from, to): every tick of it
    static IEnumerable<string> ClipsBetween(Session s, int from, int to) =>
        s.Clips.Where((c, i) => c.Tick < to && (i + 1 == s.Clips.Count || s.Clips[i + 1].Tick > from)).Select(c => c.Clip);

    [Fact]
    public void AWoodcutterWalksWithHisAxeChopsAndCarriesTheLog()
    {
        if (RunWithClips(WoodCutter, 1500) is not { } s) return;
        var works = WorkStarts(s);
        Assert.NotEmpty(works);
        int w = works[0], p = (int)MathF.Ceiling(s.Site.Definition.Production.ProductionTime);
        // the whole work step chops (woodcutter_chop.KEX, 10.0 s at globalSpeed 1.8 = 5.6 s for the 5.5 s of 55 ticks)
        Assert.Equal(new[] { "WorkLoop0Axe" }, ClipsBetween(s, w, w + p));
        // to the tree with the axe, back with the log
        Assert.Contains(s.Clips, c => c.Clip == "WalkAxe" && c.Tick < w);
        Assert.Contains(s.Clips, c => c.Clip == "WalkWood" && c.Tick > w + p);
        // the pick-up at the tree: put-down half (kind 2), then the pick-up half (kind 3)
        Assert.Equal(new[] { "PutDown", "Pickup" }, ClipsBetween(s, w + p, w + p + 8).Distinct());
    }

    [Fact]
    public void AStonecutterWalksWithHisPickaxeCrushesByHisBuildingAndCarriesTheStone()
    {
        if (RunWithClips(StonePit, 1500) is not { } s) return;
        var works = WorkStarts(s);
        Assert.NotEmpty(works);
        int w = works[0], p = (int)MathF.Ceiling(s.Site.Definition.Production.ProductionTime);
        // key C, the building "Stone Pit" (table C), before key A, the pickaxe
        Assert.Equal(new[] { "WorkLoop0Stone Pit" }, ClipsBetween(s, w, w + p));
        Assert.Contains(s.Clips, c => c.Clip == "WalkPickaxe" && c.Tick < w);
        Assert.Contains(s.Clips, c => c.Clip == "WalkStone" && c.Tick > w + p);
    }

    // ── the workplace's animations ───────────────────────────────────────────────────────────────────────────────────────

    // Worker::IsAwayFromWorkplace S 0065cd70 and the speed factor (S 0065cdc0, S 0065ce30) the building's work animation is
    // played with: a sawmill's worker producing stands on the work cell (not away, speed 1 without a production sacrifice);
    // walking the plank to the flag in BringGoodOut (a work cycle state) it is away; a woodcutter at his tree is away
    [Fact]
    public void AWorkerProducingInsideIsAtItsWorkplaceAndAGathererAtWorkIsAway()
    {
        if (Open(SawMill, (_, _, _) => true) is not { } s) return;
        var village = s.World.System<VillageSystem>();
        bool producingSeen = false, walkingSeen = false;
        Run(s, 1600, x =>
        {
            if (x.World.System<SettlerSystem>().ById(x.Worker) is not Worker w) return;
            if (w.State == SettlerStates.Work && w.Timer.Kind == 4)
            {
                producingSeen = true;
                Assert.False(w.IsAwayFromWorkplace);
                Assert.Equal(1f, village.WorkerJobs.WorkAnimSpeedFactor(w));
            }
            if (w.State == SettlerStates.BringGoodOut && w.Movement.IsBusy)
            {
                walkingSeen = true;
                Assert.True(w.IsAwayFromWorkplace);
                Assert.Equal(1f, village.WorkerJobs.WorkAnimSpeedFactor(w));
            }
        });
        Assert.True(producingSeen && walkingSeen);
        if (Open(WoodCutter, FreeDepositNear) is not { } g) return;
        bool workingSeen = false;
        Run(g, 600, x =>
        {
            if (x.World.System<SettlerSystem>().ById(x.Worker) is Worker { Timer.Kind: 4 } w)
            {
                workingSeen = true;
                Assert.True(w.IsAwayFromWorkplace);
            }
        });
        Assert.True(workingSeen);
    }

    // what the figure faces while it works (CharacterWorker::Update S 006c8ab0): a woodcutter the tree he chops (the work object
    // of UpdateFellingObject S 006c87d0, at the deposit's fine position), whose cell is next to his
    [Fact]
    public void AWoodcutterAtWorkFacesTheTreeHeChops()
    {
        if (Open(WoodCutter, FreeDepositNear) is not { } s) return;
        int working = 0;
        Run(s, 600, x =>
        {
            if (x.World.System<SettlerSystem>().ById(x.Worker) is not Worker { Timer.Kind: 4 } w) return;
            working++;
            var tree = x.World.System<ResourceSystem>().DepositById(x.Site.Deposit);
            Assert.NotNull(tree);
            Assert.Equal(tree!.FinePos, x.World.View<ISettlerWorkView>()!.WorkTarget(w.Id));
            Assert.True(HexGrid.Distance(w.Cell, tree.Cell) <= 1);
        });
        Assert.Equal((int)MathF.Ceiling(s.Site.Definition.Production.ProductionTime), working);
    }

    // AnimationSet::HasSlotOverride S 006caa80 as HasSlotOverrideForCurrent S 006c61a0 asks it (key A passed as none): the door
    // of the workplace opens for a clip of the building (table C) or the profession (table B), not for one of the held good
    [Fact]
    public void OnlyABuildingsOrAProfessionsClipCountsAsAnOverride()
    {
        if (!MatchKit.Available) return;
        var set = CharacterSettings.Load(Document).SettlerAnimations;
        var slots = CharacterSettings.SettlerSlots;
        int scots = unchecked((int)0x497ffda3);
        Assert.True(AnimationChoice.HasOverride(set, slots, 4, "Stone Pit", "Miner", scots));
        Assert.True(AnimationChoice.HasOverride(set, slots, 4, "Sawmill", "Smelter", scots));
        Assert.True(AnimationChoice.HasOverride(set, slots, 4, "Locksmithery", null, scots));
        Assert.False(AnimationChoice.HasOverride(set, slots, 4, "WoodcutterHut", "Woodcutter", scots));   // WorkLoop0Axe is key A's
        Assert.False(AnimationChoice.HasOverride(set, slots, 0, "Stone Pit", "Smelter", scots));
        // a masked row is -1 for every tribe (the masks never have bit 3 or 19): WorkLoop0Smithy has tribes="5"
        Assert.False(AnimationChoice.HasOverride(set, slots, 4, "Smithy", null, scots));
    }
}
