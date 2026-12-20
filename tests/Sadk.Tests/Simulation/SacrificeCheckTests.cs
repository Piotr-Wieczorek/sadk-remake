using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The sacrifice checks as rules (<c>sacrifice.order</c>, <c>sacrifice.start</c>, <c>sacrifice.abort</c>,
/// <c>sacrifice.research</c>): the base game's give the first of the original's reasons in the original's order, and a mod's
/// layers decide what the system, the commands and the automatic start do.
/// </summary>
public sealed class SacrificeCheckTests
{
    static readonly SacrificeDef ForEnemies = new() { Target = SacrificeTarget.Enemies, ResearchDuration = 100 };

    /// <summary>
    /// Each base rule over facts that all refuse gives the original's first reason, and taking that fact away gives the next
    /// one: the order of S 00561240, S 00560f20, S 00560ed0 and S 005610c0.
    /// </summary>
    [Fact]
    public void TheBaseRulesGiveTheFirstReasonInTheOriginalsOrder()
    {
        var order = new CoreGameSacrificeOrder();
        var q = new SacrificeOrderQuery(new EntityId(1), 0, null!, ForEnemies)
            { Ready = false, ResearchHere = true, Researched = false, CoolingDown = true, HasEnemy = false, Locked = true };
        var codes = new List<int>();
        codes.Add(order.CanOrder(q)); q = q with { Ready = true };
        codes.Add(order.CanOrder(q)); q = q with { ResearchHere = false };
        codes.Add(order.CanOrder(q)); q = q with { Researched = true };
        codes.Add(order.CanOrder(q)); q = q with { CoolingDown = false };
        codes.Add(order.CanOrder(q)); q = q with { HasEnemy = true };
        codes.Add(order.CanOrder(q)); q = q with { Locked = false };
        codes.Add(order.CanOrder(q));
        Assert.Equal(new[] { 1, 5, 4, 7, 2, 6, 0 }, codes);

        var start = new CoreGameSacrificeStart();
        var s = new SacrificeStartQuery(new EntityId(1), 0, null!, ForEnemies)
            { Running = true, Spent = true, Paid = false, CoolingDown = true, RunsOne = true, HasEnemy = false, Locked = true };
        codes.Clear();
        codes.Add(start.CanStart(s)); s = s with { Running = false };
        codes.Add(start.CanStart(s)); s = s with { Spent = false };
        codes.Add(start.CanStart(s)); s = s with { Paid = true };
        codes.Add(start.CanStart(s)); s = s with { CoolingDown = false };
        codes.Add(start.CanStart(s)); s = s with { RunsOne = false };
        codes.Add(start.CanStart(s)); s = s with { HasEnemy = true };
        codes.Add(start.CanStart(s)); s = s with { Locked = false };
        codes.Add(start.CanStart(s));
        Assert.Equal(new[] { 2, 4, 3, 6, 5, 7, 8, 0 }, codes);

        var abort = new CoreGameSacrificeAbort();
        var a = new SacrificeAbortQuery(new EntityId(1), 0, new BuildingDef(), null) { Running = true, Abortable = false, Spent = true, Automatic = true };
        codes.Clear();
        codes.Add(abort.CanAbortOrCancel(a)); codes.Add(abort.CanAbortOrCancel(a with { Abortable = true })); a = a with { Running = false };
        codes.Add(abort.CanAbortOrCancel(a)); a = a with { Ordered = true };
        codes.Add(abort.CanAbortOrCancel(a)); a = a with { Spent = false };
        codes.Add(abort.CanAbortOrCancel(a)); a = a with { Automatic = false };
        codes.Add(abort.CanAbortOrCancel(a));
        Assert.Equal(new[] { 3, 0, 1, 2, 3, 0 }, codes);

        var research = new CoreGameSacrificeResearch();
        var r = new SacrificeResearchQuery(new EntityId(1), 0, null!, new SacrificeDef()) { ResearchRunning = true, Researched = true };
        codes.Clear();
        codes.Add(research.ResearchState(r)); r = r with { Def = ForEnemies };
        codes.Add(research.ResearchState(r)); r = r with { ResearchRunning = false };
        codes.Add(research.ResearchState(r)); r = r with { Researched = false };
        codes.Add(research.ResearchState(r));
        Assert.Equal(new[] { 2, 1, 3, 0 }, codes);
    }

    /// <summary>
    /// A match with a mod's four layers: the system's checks are the layers' answers, the order command refuses the mod's code
    /// as <c>sacrifice-refused</c>, an olympic flame (the automatic class) may cancel, and its ordered sacrifice starts by
    /// itself on the next tick without its cost delivered.
    /// </summary>
    [Fact]
    public void AModsLayersDecideTheChecksTheCommandsAndTheAutomaticStart()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.Catalog(SimulationSource.Of("test",
            typeof(PeacefulSacrifices), typeof(FreeSacrifices), typeof(CancellableFlames), typeof(NoResearch))));
        world.TakeEvents();
        var sacrifices = world.System<SacrificeSystem>();
        Assert.IsType<PeacefulSacrifices>(sacrifices.OrderRule);
        Assert.IsType<FreeSacrifices>(sacrifices.StartRule);
        Assert.IsType<CancellableFlames>(sacrifices.AbortRule);
        Assert.IsType<NoResearch>(sacrifices.ResearchRule);
        var flame = SacrificeTests.PlaceFlame(world, 0);
        static int Id(RegistryEntry e) => e.OriginalId!.Value;
        static SacrificeDef D(RegistryEntry e) => (SacrificeDef)e.Definition;
        var all = world.Registry!.Entries(BaseKinds.Sacrifice).Where(e => e.Definition is SacrificeDef).ToList();

        var war = all.First(e => D(e).Target == SacrificeTarget.Enemies);
        Assert.Equal(PeacefulSacrifices.NoWar, sacrifices.CheckCanOrder(flame, Id(war)));
        Assert.Equal("sacrifice-refused", world.Execute(new OrderSacrifice(flame.Id.Value, Id(war)), 0).Reason);
        var needsResearch = all.First(e => D(e).ResearchDuration > 0 && D(e).Target == SacrificeTarget.Owner);
        Assert.Equal(1, sacrifices.ResearchState(flame, Id(needsResearch)));

        var fish = world.Registry.Get(BaseKinds.Sacrifice, "sacrifice_GE_fishScots");
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, Id(fish)), 0).Accepted);
        Assert.Equal(0, sacrifices.AbortOrCancelBlockReason(flame));              // the base game's: 3, the automatic class
        Assert.True(flame.InputStock.EntryCount == 0);
        Assert.Equal(0, sacrifices.CheckCanStart(flame));                         // the base game's: 3, goods missing
        world.BeginTick();
        world.UpdateSystems();
        Assert.Equal(VillageSacrifice.Running, flame.Sacrifice.State);
        Assert.Single(sacrifices.RunningOf(0));
    }

    /// <summary>
    /// <c>sacrifice.targets</c> (mod-surface.md A14), asked only while a mod layers it: a layer that gives a sacrifice aimed at
    /// enemies no target makes the order check's "no enemy" (code 2) answer, refuses its start command's target, and holds in a
    /// loaded world; without the layer the original's answers (an enemy is a target, code 0).
    /// </summary>
    [Fact]
    public void AModsTargetRuleDecidesWhoASacrificeMayBeAimedAt()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var plain = MatchKit.Build(map);
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(NoSacrificeTargets)));
        var world = MatchKit.Build(map, catalog: catalog);
        var pause = world.Registry!.Get(BaseKinds.Sacrifice, "sacrifice_workerPause");
        Assert.Equal(SacrificeTarget.Enemies, ((SacrificeDef)pause.Definition).Target);
        Assert.True(string.IsNullOrEmpty(((SacrificeDef)pause.Definition).TargetGroup));

        var basic = plain.System<SacrificeSystem>();
        Assert.Null(basic.TargetRule);
        Assert.True(basic.MayTarget(0, pause, 1));
        Assert.False(basic.MayTarget(0, pause, 0));
        Assert.Equal(0, basic.CheckCanOrder(SacrificeTests.PlaceFlame(plain, 0), pause.OriginalId!.Value));

        var sacrifices = world.System<SacrificeSystem>();
        Assert.IsType<NoSacrificeTargets>(sacrifices.TargetRule);
        Assert.False(sacrifices.MayTarget(0, pause, 1));
        var flame = SacrificeTests.PlaceFlame(world, 0);
        Assert.Equal(2, sacrifices.CheckCanOrder(flame, pause.OriginalId!.Value));
        Assert.Equal("no-enemy", world.Execute(new OrderSacrifice(flame.Id.Value, pause.OriginalId!.Value), 0).Reason);

        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        var again = loaded.System<SacrificeSystem>();
        Assert.IsType<NoSacrificeTargets>(again.TargetRule);
        Assert.Equal(2, again.CheckCanOrder(loaded.System<VillageSystem>().ById(flame.Id)!, pause.OriginalId!.Value));
    }

    /// <summary>
    /// The effects' operations a mod's effect calls (S 0065ffc0, S 00660020) and the end of a running sacrifice
    /// (S 006620a0): goods into the building, the map explored, the sacrifice removed as its expiry removes it.
    /// </summary>
    [Fact]
    public void AModsCodeGivesGoodsRevealsAndEndsARunningSacrifice()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.Catalog(SimulationSource.Of("test", typeof(FreeSacrifices))));
        world.TakeEvents();
        var sacrifices = world.System<SacrificeSystem>();
        var flame = SacrificeTests.PlaceFlame(world, 0);
        var fish = world.Registry!.Get(BaseKinds.Sacrifice, "sacrifice_GE_fishScots");
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, fish.OriginalId!.Value), 0).Accepted);
        world.BeginTick();
        world.UpdateSystems();
        var running = sacrifices.ActiveOf(flame)!;
        world.TakeEvents();

        var plank = world.Registry.Get(BaseKinds.Good, "plank");
        int before = flame.OutputStock.GetCount(plank);
        sacrifices.GiveGoods(running, plank, 3);
        Assert.Equal(before + 3, flame.OutputStock.GetCount(plank));
        var mapSystem = world.System<Core.Game.Map.MapSystem>();
        int Explored() => Enumerable.Range(0, mapSystem.Width * mapSystem.Height)
            .Count(i => mapSystem.IsExplored(new MapPos(i % mapSystem.Width, i / mapSystem.Width), 0));
        int unexplored = Explored();
        sacrifices.RevealMap(running);
        Assert.True(Explored() > unexplored);

        sacrifices.RemoveSacrifice(running);
        Assert.Empty(sacrifices.RunningOf(0));
        Assert.Equal(VillageSacrifice.Spent, flame.Sacrifice.State);
        Assert.Contains(world.TakeEvents(), e => e is SacrificeState { State: SacrificeStateKind.Removed } s && s.Sacrifice == running.Id);
        Assert.Contains(sacrifices.CooldownsOf(0), c => ReferenceEquals(c.Item1, fish));
    }
}
