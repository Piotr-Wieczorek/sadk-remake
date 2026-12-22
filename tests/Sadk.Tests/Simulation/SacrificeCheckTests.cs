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
        var refused = world.Execute(new OrderSacrifice(flame.Id.Value, Id(war)), 0);
        Assert.Equal(("sacrifice-refused", PeacefulSacrifices.NoWarText), (refused.Reason, refused.Text));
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
    /// A mod's refusal code and its text key: the command refuses with the key (<see cref="CommandResult.Text"/>) and the
    /// interface shows the same key where it shows the check, the temple box's button (the order), the sacrifice bar's slot and
    /// the start button's failure text (the start); the base game's codes keep their reasons and texts although the layer
    /// names one for code 3; a code without a text (the second layer) leaves the bar's tooltip and the button's failure text
    /// as before, and the key without a translation reads as the key.
    /// </summary>
    [Fact]
    public void AModsRefusalTextIsWhatTheCommandsAnswerAndTheInterfaceShows()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map),
            MatchKit.Catalog(SimulationSource.Of("test", typeof(PeacefulSacrifices), typeof(HeldSacrifices))));
        world.TakeEvents();
        var view = world.View<ISacrificesView>()!;
        var flame = SacrificeTests.PlaceFlame(world, 0);
        Assert.True(world.TryGet<IBuildingView>(flame.Id, out var flameView));
        static int Id(RegistryEntry e) => e.OriginalId!.Value;
        var war = world.Registry!.Entries(BaseKinds.Sacrifice)
            .First(e => e.Definition is SacrificeDef { Target: SacrificeTarget.Enemies });

        // the order: the box's button says what the command answers
        var order = world.Execute(new OrderSacrifice(flame.Id.Value, Id(war)), 0);
        Assert.Equal(("sacrifice-refused", PeacefulSacrifices.NoWarText), (order.Reason, order.Text));
        Assert.Equal(PeacefulSacrifices.NoWarText, view.RefusalText(SacrificeCheck.Order, PeacefulSacrifices.NoWar));
        var look = Core.Game.Rendering.Selection.InfoBoxSacrifice.Look(view, flameView, war, flame.Sacrifice.State);
        Assert.Equal(order.Text, look.Refusal);

        // ordered, the goods missing: the base game's code 3, its reason and its look, the layer's text for 3 not taken
        var fish = world.Registry.Get(BaseKinds.Sacrifice, "sacrifice_GE_fishScots");
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, Id(fish)), 0).Accepted);
        Assert.Null(Core.Game.Rendering.Selection.InfoBoxSacrifice.Look(view, flameView, fish, flame.Sacrifice.State).Refusal);
        var s = Sadk.Tests.Renderer.BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => world.Execute(c, 0).Accepted);
        Assert.True(s.SelectAt(flame.Cell));
        const string Start = Core.Game.Rendering.Selection.GameActions.SacrificeStart;
        Assert.Contains(Start, s.Actions);
        int? OwnerOf(EntityId b) => world.TryGet<IBuildingView>(b, out var v) ? v.Owner : null;
        Core.Game.Rendering.Hud.Sacrifices.SacrificeSlot Slot() =>
            Core.Game.Rendering.Hud.Sacrifices.SacrificeBarModel.Look(view, OwnerOf, 0, flame.Id)!.Value;
        Assert.Equal(3, view.CheckCanStart(flame.Id));
        Assert.Null(view.RefusalText(SacrificeCheck.Start, 3));
        var missing = world.Execute(new StartOrderedSacrifice(flame.Id.Value, 0), 0);
        Assert.Equal(("goods-missing", (string?)null), (missing.Reason, missing.Text));
        Assert.Equal((Core.Game.Rendering.Hud.Sacrifices.SacrificeSlotState.Ordered, "!ordered"), (Slot().State, Slot().Tip));
        Assert.Equal((false, 3), s.Availability(Start));
        Assert.Null(s.FailureText(Start));

        // delivered: the layer's code; the command, the bar and the button say the layer's text
        flame.Requests.ClearAll();
        foreach (var cost in ((SacrificeDef)fish.Definition).Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Assert.Equal(HeldSacrifices.Held, view.CheckCanStart(flame.Id));
        var held = world.Execute(new StartOrderedSacrifice(flame.Id.Value, 0), 0);
        Assert.Equal(("sacrifice-refused", HeldSacrifices.HeldText), (held.Reason, held.Text));
        Assert.Equal((Core.Game.Rendering.Hud.Sacrifices.SacrificeSlotState.OrderedOther, held.Text), (Slot().State, Slot().Tip));
        Assert.Equal((false, HeldSacrifices.Held), s.Availability(Start));
        Assert.Equal(held.Text, s.FailureText(Start));
        // the automatic start asks the same rule: the flame stays ordered
        world.BeginTick();
        world.UpdateSystems();
        Assert.Equal(VillageSacrifice.Ordered, flame.Sacrifice.State);
        // the test's key has no translation in the installation's tables: it reads as the key, the base game's as its text
        var texts = new Sadk.Engine.Text.TextService(MatchKit.Vfs, null);
        Assert.Equal(HeldSacrifices.HeldText, texts.Fetch(HeldSacrifices.HeldText));
        Assert.NotEqual("!ordered", texts.Fetch("!ordered"));

        // a code without a text: refused as before, the bar's tooltip kept, no failure text of the action's own
        var mute = MatchKit.Build(map, MatchKit.WithoutComputers(map), MatchKit.Catalog(SimulationSource.Of("test", typeof(MuteSacrifices))));
        var muteView = mute.View<ISacrificesView>()!;
        var muteFlame = SacrificeTests.PlaceFlame(mute, 0);
        Assert.True(mute.Execute(new OrderSacrifice(muteFlame.Id.Value, Id(fish)), 0).Accepted);
        muteFlame.Requests.ClearAll();
        foreach (var cost in ((SacrificeDef)fish.Definition).Costs) muteFlame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Assert.Equal(MuteSacrifices.Held, muteView.CheckCanStart(muteFlame.Id));
        var silent = mute.Execute(new StartOrderedSacrifice(muteFlame.Id.Value, 0), 0);
        Assert.Equal(("sacrifice-refused", (string?)null), (silent.Reason, silent.Text));
        int? MuteOwnerOf(EntityId b) => mute.TryGet<IBuildingView>(b, out var v) ? v.Owner : null;
        var muteSlot = Core.Game.Rendering.Hud.Sacrifices.SacrificeBarModel.Look(muteView, MuteOwnerOf, 0, muteFlame.Id)!.Value;
        Assert.Equal((Core.Game.Rendering.Hud.Sacrifices.SacrificeSlotState.OrderedOther, (string?)null), (muteSlot.State, muteSlot.Tip));
        var ms = Sadk.Tests.Renderer.BaseSelection.Selection(() => mute, 0, c => mute.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c => mute.Execute(c, 0).Accepted);
        Assert.True(ms.SelectAt(muteFlame.Cell));
        Assert.Equal((false, MuteSacrifices.Held), ms.Availability(Start));
        Assert.Null(ms.FailureText(Start));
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
