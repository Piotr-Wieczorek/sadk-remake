using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Sacrifices;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A computer player's sacrifices (ai-player.md §3.15; <c>AiSacrificeManager</c> S 0058a4a0 and its state S 0059cf60): on
/// MP_2P_steinfjord with its computer player in slot 1 and an olympic flame placed for it (a sacrifice building that stands
/// finished at once), the manager's steps called directly, without a tick, so the flame does not start an order by itself:
/// what the state sees, the score of an exchange, the favourites' filter, research before an order and the doubled cost, the
/// start with its random enemy and the category test.
/// </summary>
public sealed class AiSacrificeTests
{
    sealed record Setup(World World, AiPlayer Ai, Building Flame)
    {
        public SacrificeSystem Sacrifices => World.System<SacrificeSystem>();
        public AiSacrificeManager Manager => Ai.SacrificeManager;
        public AiSacrificeState State => Ai.SacrificeManager.State;
        public int Id(string key) => World.Registry!.Get(BaseKinds.Sacrifice, key).Id;
        public SacrificeDef Def(string key) => (SacrificeDef)World.Registry!.Get(BaseKinds.Sacrifice, key).Definition;
    }

    static Setup? Open(params Type[] mod)
    {
        if (!MatchKit.Available) return null;
        var catalog = mod.Length == 0 ? null : MatchKit.Catalog(SimulationSource.Of("test", mod));
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        world.TakeEvents();
        var ai = world.ComputerPlayer(1);
        Assert.NotNull(ai);
        Assert.True(ai!.Active);
        var flame = SacrificeTests.PlaceFlame(world, ai.Slot);
        return new Setup(world, ai, flame);
    }

    /// <summary>
    /// Sets the player's stock of a good to <paramref name="n"/>.
    /// </summary>
    static void SetStock(AiPlayer ai, int good, int n)
    {
        var stock = ai.GamePlayer.Stock;
        while (stock.CountOf(good) > n) stock.RemoveOne(good);
        if (stock.CountOf(good) < n) stock.Add(good, n - stock.CountOf(good));
    }

    [Fact]
    public void TheStateSeesThePlayersFinishedSacrificeBuildings()
    {
        if (Open() is not { } s) return;
        s.State.Refresh();
        Assert.Same(s.Flame, s.State.IdleBuilding);
        Assert.Empty(s.State.InProgress);
        Assert.Equal(s.Sacrifices.TribeSacrifices(s.Ai.Slot), s.State.MapSacrifices);

        // an ordered building is in progress with its definition and no longer idle; its definition is not usable
        int carrier = s.Id("sacrifice_carrierSpeed");
        s.Sacrifices.Order(s.Flame, carrier);
        s.State.Refresh();
        Assert.Null(s.State.IdleBuilding);
        Assert.Equal(new[] { carrier }, s.State.InProgress);
        Assert.False(s.State.CanUse(carrier));
        // a building of another player is none of the state's
        var other = SacrificeTests.PlaceFlame(s.World, 0);
        s.State.Refresh();
        Assert.Null(s.State.IdleBuilding);
        Assert.Equal(VillageSacrifice.Ready, other.Sacrifice.State);
    }

    /// <summary>
    /// <c>ScoreSacrifice</c> S 0059cbc0: 5 minus the stock of the given good, plus the smallest stock / amount of the costs
    /// (here one entry of one unit); an exchange is never usable for the random choice (S 0059ce50).
    /// </summary>
    [Fact]
    public void AnExchangeIsScoredByTheStock()
    {
        if (Open() is not { } s) return;
        var def = s.Def("sacrifice_GE_woodBav");
        int id = s.Id("sacrifice_GE_woodBav");
        int wood = AiData.IdOf(def.Effects.First(e => e.Type == SacrificeEffectType.FunctionGoodExchange).Good);
        int gem = AiData.IdOf(def.Costs[0].Good);
        Assert.Equal(1, def.Costs[0].Amount);
        Assert.Equal(wood, s.State.GivenGood(def));
        s.State.Refresh();
        SetStock(s.Ai, wood, 7);
        SetStock(s.Ai, gem, 3);
        Assert.Equal(-2f + 3f, s.State.Score(id));
        SetStock(s.Ai, gem, 250);
        Assert.Equal(-2f + 100f, s.State.Score(id));
        Assert.False(s.State.CanUse(id));
        // a sacrifice without an exchange effect: the original's register holds the number of effect rows
        var carrier = s.Def("sacrifice_carrierSpeed");
        Assert.Equal(carrier.Effects.Count, s.State.GivenGood(carrier));
    }

    /// <summary>
    /// <c>FilterUsableSacrifices</c> S 00589dd0: the favourites keep a campaign sacrifice and any other only when the map's list
    /// holds it; the map's list drops the campaign ones; both drop what is not usable.
    /// </summary>
    [Fact]
    public void TheFiltersKeepWhatTheOriginalKeeps()
    {
        if (Open() is not { } s) return;
        s.State.Refresh();
        var all = s.World.Registry!.Entries(BaseKinds.Sacrifice).Where(e => e.Definition is SacrificeDef).ToList();
        bool OwnEconomic(RegistryEntry e) =>
            e.Definition is SacrificeDef d && d.Category == SacrificeCategory.Economic && d.Target == SacrificeTarget.Owner;
        var campaign = all.First(e => OwnEconomic(e) && ((SacrificeDef)e.Definition).ForCampaign).Id;
        var exchange = s.Id("sacrifice_GE_woodBav");
        var outside = all.FirstOrDefault(e => OwnEconomic(e) && !((SacrificeDef)e.Definition).ForCampaign && !s.State.MapSacrifices.Contains(e.Id));
        var inside = s.State.MapSacrifices.FirstOrDefault(id => all.Any(e => e.Id == id && OwnEconomic(e) && !((SacrificeDef)e.Definition).ForCampaign), -1);

        var favourites = new List<int> { exchange, campaign };
        if (outside is not null) favourites.Add(outside.Id);
        if (inside != -1) favourites.Add(inside);
        var restricted = favourites.ToList();
        s.Manager.FilterUsable(restricted, true);
        Assert.Contains(campaign, restricted);
        Assert.DoesNotContain(exchange, restricted);
        if (outside is not null) Assert.DoesNotContain(outside.Id, restricted);
        if (inside != -1) Assert.Contains(inside, restricted);

        var open = favourites.ToList();
        s.Manager.FilterUsable(open, false);
        Assert.DoesNotContain(campaign, open);
        Assert.DoesNotContain(exchange, open);
        if (outside is not null) Assert.Contains(outside.Id, open);
    }

    /// <summary>
    /// <c>TryOrderSacrifice</c> S 0058a0d0: a sacrifice that needs research gets its research started at the building and
    /// nothing else; another gets a need per cost good the player has none of, attached to the building's mirror, and is ordered
    /// only when the stock holds its cost twice and no research runs at the building (<c>CheckCanOrder</c> 5).
    /// </summary>
    [Fact]
    public void AnOrderWaitsForItsResearchAndTwiceItsCost()
    {
        if (Open() is not { } s) return;
        s.State.Refresh();
        int researched = s.Id("sacrifice_nilflood");
        Assert.True(s.State.NeedsResearch(researched));
        s.Manager.TryOrder(researched, s.Flame);
        Assert.Equal(s.Flame.Id, s.Sacrifices.ResearchOf(s.Ai.Slot)?.Building);
        Assert.Equal(VillageSacrifice.Ready, s.Flame.Sacrifice.State);

        int carrier = s.Id("sacrifice_carrierSpeed");
        var costs = s.Def("sacrifice_carrierSpeed").Costs.Select(c => (Good: AiData.IdOf(c.Good), c.Amount)).ToList();
        var missing = costs.Where(c => s.Ai.CountNeedsOfType(c.Good) == 0).Select(c => c.Good).ToList();
        foreach (var (good, amount) in costs) SetStock(s.Ai, good, 2 * amount - 1);
        s.Manager.TryOrder(carrier, s.Flame);
        Assert.Equal(VillageSacrifice.Ready, s.Flame.Sacrifice.State);
        var mirror = s.Ai.Buildings[s.Flame.Id];
        foreach (int good in missing) Assert.Single(mirror.Needs, n => n.GoodId == good);
        int needs = mirror.Needs.Count;

        // the stock holds it twice, but the research runs at this building (CheckCanOrder 5)
        foreach (var (good, amount) in costs) SetStock(s.Ai, good, 2 * amount);
        s.Manager.TryOrder(carrier, s.Flame);
        Assert.Equal(VillageSacrifice.Ready, s.Flame.Sacrifice.State);
        s.Sacrifices.CancelResearch(s.Ai.Slot);
        s.Manager.TryOrder(carrier, s.Flame);
        Assert.Equal(VillageSacrifice.Ordered, s.Flame.Sacrifice.State);
        Assert.Equal(carrier, s.Flame.Sacrifice.SacrificeDefId);
        Assert.Equal(needs, mirror.Needs.Count);
    }

    /// <summary>
    /// <c>StartReadySacrifices</c> S 00589cd0: an ordered sacrifice aimed at enemies whose cost was delivered starts against a
    /// random enemy (one logic random number; the human in slot 0 is the only one); a fight sacrifice waits while the player is in
    /// no fight (<c>IsCategoryConditionMet</c> S 0059cb10).
    /// </summary>
    [Fact]
    public void AReadySacrificeStartsAgainstARandomEnemy()
    {
        if (Open() is not { } s) return;
        int armor = s.Id("sacrifice_soldierArmorBav");
        Assert.Equal(SacrificeCategory.Fight, s.Def("sacrifice_soldierArmorBav").Category);
        s.Sacrifices.PlayerData(s.Ai.Slot).Research.Researched[armor] = 0;
        Order(s, armor);
        s.State.Refresh();
        Assert.False(s.State.InvolvedInFight);
        s.Manager.StartReady();
        Assert.Equal(VillageSacrifice.Ordered, s.Flame.Sacrifice.State);
        s.Sacrifices.CancelOrder(s.Flame);
        s.Flame.OutputStock.Clear();
        s.Sacrifices.UpdateBuilding(s.Flame);
        Assert.Equal(VillageSacrifice.Ready, s.Flame.Sacrifice.State);

        int pause = s.Id("sacrifice_workerPause");
        Assert.Equal(SacrificeTarget.Enemies, s.Def("sacrifice_workerPause").Target);
        Order(s, pause);
        s.State.Refresh();
        long draws = s.World.Random.Draws;
        s.Manager.StartReady();
        Assert.Equal(draws + 1, s.World.Random.Draws);
        Assert.Equal(VillageSacrifice.Running, s.Flame.Sacrifice.State);
        var running = Assert.Single(s.Sacrifices.RunningOf(s.Ai.Slot));
        Assert.Equal(pause, running.Definition.Id);
        Assert.Equal(0, running.Target);
    }

    /// <summary>
    /// <c>sacrifice.targets</c> layered by a mod (mod-surface.md A14): the base policy's candidates are the players the rule
    /// allows (<see cref="AiSacrificeState.MayAimAt"/>), so the computer player aims where the start accepts. A rule that aims a
    /// sacrifice for enemies at its owner makes the owner the one candidate and the start's target; a rule that allows nobody
    /// leaves the sacrifice unusable (no player it may be aimed at) and draws no number for a target.
    /// </summary>
    [Fact]
    public void AModsTargetRuleDecidesWhomTheComputerPlayerAimsAt()
    {
        if (Open(typeof(SimTestTypes.SacrificesAtTheOwner)) is not { } s) return;
        Assert.NotNull(s.Sacrifices.TargetRule);
        int pause = s.Id("sacrifice_workerPause");
        var def = s.Def("sacrifice_workerPause");
        Assert.Equal(SacrificeCategory.Economic, def.Category);
        s.State.Refresh();
        Assert.True(s.State.CanUse(pause));
        Assert.True(s.State.MayAimAt(def, s.Ai.Slot));
        Assert.False(s.State.MayAimAt(def, 0));
        var candidates = new List<int>();
        AiSacrificePolicy.OriginalTargetCandidates(s.State, def, candidates);
        Assert.Equal(new[] { s.Ai.Slot }, candidates);
        Order(s, pause);
        s.State.Refresh();
        s.Manager.StartReady();
        Assert.Equal(VillageSacrifice.Running, s.Flame.Sacrifice.State);
        Assert.Equal(s.Ai.Slot, Assert.Single(s.Sacrifices.RunningOf(s.Ai.Slot)).Target);

        if (Open(typeof(SimTestTypes.NoSacrificeTargets)) is not { } none) return;
        var noneDef = none.Def("sacrifice_workerPause");
        none.State.Refresh();
        Assert.False(none.State.HasTarget(noneDef));
        Assert.False(none.State.CanUse(pause));
        candidates.Clear();
        AiSacrificePolicy.OriginalTargetCandidates(none.State, noneDef, candidates);
        Assert.Empty(candidates);
        long draws = none.World.Random.Draws;
        Assert.Equal(-1, none.State.PickTarget(pause));
        Assert.Equal(draws, none.World.Random.Draws);

        // the base game alone: the enemy, as the original's
        if (Open() is not { } plain) return;
        plain.State.Refresh();
        candidates.Clear();
        AiSacrificePolicy.OriginalTargetCandidates(plain.State, plain.Def("sacrifice_workerPause"), candidates);
        Assert.Equal(new[] { 0 }, candidates);
    }

    static void Order(Setup s, int id)
    {
        Assert.Equal(0, s.Sacrifices.CheckCanOrder(s.Flame, id));
        s.Sacrifices.Order(s.Flame, id);
        s.Flame.Requests.ClearAll();
        foreach (var cost in ((SacrificeDef)s.Sacrifices.Definition(id)!.Definition).Costs) s.Flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Assert.Equal(0, s.Sacrifices.CheckCanStart(s.Flame));
    }

    [Fact]
    public void TheSacrificesAreTheAiTicksLastRowWithTheirSwitch()
    {
        Assert.Equal(AiTaskNames.Sacrifices, AiTaskNames.Base[^1]);
        if (Open() is not { } s) return;
        // the manager runs on the player's tick count t = tick + 5 · slot with t % 647 == 0; off, it does not
        s.Ai.SacrificesEnabled = false;
        var task = new SacrificesTask();
        s.Sacrifices.Order(s.Flame, s.Id("sacrifice_carrierSpeed"));
        task.Run(new AiTaskContext(s.Ai, 647, new SlotUse()));
        Assert.Empty(s.State.InProgress);
        s.Ai.SacrificesEnabled = true;
        task.Run(new AiTaskContext(s.Ai, 646, new SlotUse()));
        Assert.Empty(s.State.InProgress);
        task.Run(new AiTaskContext(s.Ai, 647, new SlotUse()));
        Assert.Single(s.State.InProgress);
    }
}
