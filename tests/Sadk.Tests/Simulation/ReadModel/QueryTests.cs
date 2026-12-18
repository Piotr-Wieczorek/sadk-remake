using Core.Game.ReadModel.Queries;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The interface's questions as queries (sim-boundary.md §4.4, step 1B), on the free game of MP_2P_steinfjord: every query the
/// interface asks, one-shot and standing, leaves the state hash as it was and draws no random number and takes no id (the fenced
/// host throws otherwise); the street cursor's standing query and the planner's one-shot queries, answered by the simulation
/// thread, give what the live street queries give.
/// </summary>
public sealed class QueryTests
{
    static (World World, SimHost Host) Game(int ticks) => Game(ticks, new ManualClock());

    // a game whose simulation thread, once started, runs by a clock the test moves: while it stands, no tick runs
    static (World World, SimHost Host) Game(int ticks, ManualClock clock)
    {
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(clock, world.System<VillageSystem>().GameConfig.GameSpeed));
        host.Step(ticks);
        return (world, host);
    }

    static IFlagView FlagOf(World world, int player)
    {
        var ids = new List<EntityId>();
        world.Query(EntityKind.Flag, new GridRect(0, 0, world.Map!.Width, world.Map.Height), ids);
        foreach (var id in ids)
            if (world.TryGet<IFlagView>(id, out var f) && f.Owner == player) return f;
        throw new InvalidOperationException($"player {player} has no flag");
    }

    static EntityId BuildingOf(World world, int player)
    {
        var ids = new List<EntityId>();
        world.Query(EntityKind.Building, new GridRect(0, 0, world.Map!.Width, world.Map.Height), ids);
        return ids.First(id => world.TryGet<IBuildingView>(id, out var b) && b.Owner == player);
    }

    [Fact]
    public void QueriesBetweenTicksChangeNothing()
    {
        if (!MatchKit.Available) return;
        var (world, host) = Game(120);
        var flag = FlagOf(world, 0);
        var building = BuildingOf(world, 0);
        var enemy = BuildingOf(world, 1);
        var type = world.TryGet<IBuildingView>(building, out var b) ? b.Type! : throw new InvalidOperationException();
        uint hash = world.ComputeStateHash();
        long draws = world.Random.Draws;
        var path = new[] { flag.Cell };
        var asked = new List<QueryTicket>
        {
            host.Ask(new UpgradeBlockReason(building)),
            host.Ask(new FlagRemoveBlockReason(flag.Id)),
            host.Ask(new SeaRouteActions(EntityId.None, 0)),
            host.Ask(new ToggleSoldierKindBlockReason(building)),
            host.Ask(new AttackAvailability(0, enemy)),
            host.Ask(new AttackerCounts(0, enemy, 0.5f)),
            host.Ask(new SacrificeActions(building)),
            host.Ask(new NearestBuilding(0, new MapPos(0, 0), type, 9999999, false)),
            host.Ask(new StreetCursor(0, flag.Cell, HexGrid.Step(HexGrid.Step(flag.Cell, 0), 0), 2, path)),
            host.Ask(new StreetPlan(0, StreetPlanStep.Hover, [flag.Cell, new MapPos(flag.Cell.X + 4, flag.Cell.Y + 2)], PlannerState.Empty, MapPos.None)),
            host.Ask(new StreetPlan(0, StreetPlanStep.Click, [flag.Cell], PlannerState.Empty, new MapPos(flag.Cell.X + 3, flag.Cell.Y))),
            host.Ask(new StreetPlan(0, StreetPlanStep.Rebuild, [flag.Cell], PlannerState.Empty, MapPos.None)),
        };
        Assert.All(asked, t => Assert.True(t.IsAnswered));
        using var standing = host.Watch(new StreetCursor(0, flag.Cell, flag.Cell, 1, path));
        using var slider = host.Watch(new AttackerCounts(0, enemy, 1f));
        var frame = host.PublishNow();
        Assert.True(frame.TryAnswer(standing, out var cursor) && cursor.Known);
        Assert.True(frame.TryAnswer(slider, out _));
        Assert.Equal(draws, world.Random.Draws);
        Assert.Equal(hash, world.ComputeStateHash());
    }

    /// <summary>
    /// The goods bar's figures (<see cref="PlayerGoodBalance"/>): each published frame answers the watched questions as the
    /// stock view answers at that tick, for every good of a player's tribe over a running game, and watching draws nothing
    /// from the simulation.
    /// </summary>
    [Fact]
    public void TheGoodsBarsFiguresAreTheStockViewsAtEveryPublication()
    {
        if (!MatchKit.Available) return;
        var (world, host) = Game(60);
        var stock = world.View<IPlayerStockView>()!;
        // both players of the map (the second a computer, whose economy gives the trends)
        var asked = new List<(int Player, Sadk.Engine.Registry.RegistryEntry Good)>();
        for (int player = 0; player < 2; player++)
            foreach (var g in ((Sadk.Engine.Content.TribeDef)world.View<Core.Game.IPlayersView>()!.PlayerOf(player).Tribe!.Definition).Goods)
                asked.Add((player, g.Entry!));
        var watched = asked.Select(a => host.Watch(new PlayerGoodBalance(a.Player, a.Good))).ToList();
        int stocked = 0, trending = 0;
        for (int round = 0; round < 40; round++)
        {
            host.Step(25);
            uint hash = world.ComputeStateHash();
            long draws = world.Random.Draws;
            var frame = host.PublishNow();
            for (int i = 0; i < asked.Count; i++)
            {
                Assert.True(frame.TryAnswer(watched[i], out var answer));
                Assert.Equal(stock.StockAndPending(asked[i].Player, asked[i].Good), answer);
                if (answer.Amount != 0) stocked++;
                if (answer.Delta != 0) trending++;
            }
            Assert.Equal(draws, world.Random.Draws);
            Assert.Equal(hash, world.ComputeStateHash());
        }
        foreach (var q in watched) q.Dispose();
        Assert.True(stocked > 0 && trending > 0, $"{stocked} answers with a stock, {trending} with a trend");
        // a slot that is none, and a world without the view, answer nothing
        Assert.Equal(default, new PlayerGoodBalance(-1, asked[0].Good).Answer(world));
    }

    [Fact]
    public void TheStreetCursorsAnswerIsTheLiveQueries()
    {
        if (!MatchKit.Available) return;
        var (world, host) = Game(60);
        var flag = FlagOf(world, 0);
        var live = world.View<IStreetNetQueries>()!;
        var watched = new List<(StandingQuery<StreetCursorAnswer> Query, StreetCursorAnswer Expected)>();
        for (int dx = -5; dx <= 5; dx += 2)
            for (int dy = -5; dy <= 5; dy += 2)
                for (int kind = 0; kind <= 2; kind++)
                {
                    var cursor = new MapPos(flag.Cell.X + dx, flag.Cell.Y + dy);
                    MapPos[] path = [flag.Cell];
                    watched.Add((host.Watch(new StreetCursor(0, flag.Cell, cursor, kind, path)),
                        StreetCursor.Compute(live, 0, flag.Cell, cursor, kind, path)));
                }
        var frame = host.PublishNow();
        foreach (var (q, expected) in watched)
        {
            Assert.True(frame.TryAnswer(q, out var answer));
            Assert.Equal(expected, answer);
            q.Dispose();
        }
        Assert.Contains(watched, w => w.Expected.CursorPasses);
    }

    [Fact]
    public void ThePlannersAnswersOnTheSimulationThreadAreTheLiveQueries()
    {
        if (!MatchKit.Available) return;
        var (world, host) = Game(60);
        var flag = FlagOf(world, 0);
        var live = world.View<IStreetNetQueries>()!;
        host.StartThread();
        try
        {
            // frames without time: no tick runs, the answers are of the world as it stands
            void Frame() => SimKit.Settle(host);
            var asked = new StreetBuildMode(host.World, host, 0, flag.Cell);
            // the live queries, used on the simulation thread at each use (the world refuses the main thread)
            var direct = new StreetBuildMode(world, live, 0, flag.Cell);
            int previews = 0;
            for (int dx = -6; dx <= 6; dx += 3)
                for (int dy = -6; dy <= 6; dy += 3)
                {
                    var cursor = new MapPos(flag.Cell.X + dx, flag.Cell.Y + dy);
                    if (cursor == flag.Cell) continue;
                    bool now = asked.UpdatePreview(cursor);
                    for (int i = 0; i < 3 && !now; i++)
                    {
                        Frame();
                        now = asked.UpdatePreview(cursor);
                    }
                    Assert.True(now, $"no answer for {cursor}");
                    Assert.True(SimKit.OnSimulation(host, _ => direct.UpdatePreview(cursor)));
                    Assert.Equal(direct.HoverPlan, asked.HoverPlan);
                    Assert.Equal(direct.Preview.TailRed, asked.Preview.TailRed);
                    Assert.Equal(direct.Preview.Street, asked.Preview.Street);
                    if (direct.HoverPlan.Count > 0) previews++;
                }
            Assert.True(previews > 0);
            // a click: pending until its plan is answered, then the same result and plan as the live queries give
            var target = SimKit.OnSimulation(host, _ => Enumerable.Range(2, 6).Select(d => new MapPos(flag.Cell.X + d, flag.Cell.Y))
                .First(c => live.CanStreetPassCell(c, 0, StreetType.Land, EntityId.None)));
            var sentAsked = new List<IGameCommand>();
            var sentDirect = new List<IGameCommand>();
            var r = asked.HandleClick(target, sentAsked);
            for (int i = 0; i < 3 && r == StreetClick.Pending; i++)
            {
                Frame();
                r = asked.HandleClick(target, sentAsked);
            }
            Assert.Equal(SimKit.OnSimulation(host, _ => direct.HandleClick(target, sentDirect)), r);
            Assert.Equal(direct.Plan, asked.Plan);
            Assert.Equal(direct.PlanCanComplete, asked.PlanCanComplete);
            Assert.Equal(sentDirect.Select(c => c.GetType()), sentAsked.Select(c => c.GetType()));
        }
        finally
        {
            host.StopThread();
        }
    }

    [Fact]
    public void AStreetClickWaitsForItsPlanOnTheSimulationThread()
    {
        if (!MatchKit.Available) return;
        var (world, host) = Game(60);
        var flag = FlagOf(world, 0);
        var live = world.View<IStreetNetQueries>()!;
        var targets = Enumerable.Range(2, 8).Select(d => new MapPos(flag.Cell.X + d, flag.Cell.Y))
            .Where(c => live.CanStreetPassCell(c, 0, StreetType.Land, EntityId.None)).Take(2).ToList();
        Assert.Equal(2, targets.Count);
        // what the live queries give for the same clicks, before the thread runs
        var direct = new StreetBuildMode(world, live, 0, flag.Cell);
        var expected = targets.Select(t => direct.HandleClick(t, new List<IGameCommand>())).ToList();
        var sent = new List<IGameCommand>();
        Renderer.BaseSelection.Ensure();
        var s = new MenuSelection(() => host.World, 0, c => host.World.Map!.ConstructionFlagsAt(c, 0), c => { sent.Add(c); return true; }, () => host);
        Assert.True(s.SelectAt(flag.Cell));
        s.BeginStreetBuild();
        Assert.Equal(3, s.Mode);
        host.StartThread();
        try
        {
            // the first click waits for its plan, the second waits behind it: neither is dropped
            Assert.Equal(StreetClick.Pending, s.ClickInStreetMode(targets[0]));
            Assert.Equal(StreetClick.Pending, s.ClickInStreetMode(targets[1]));
            Assert.True(s.StreetClickPending);
            for (int i = 0; i < 6 && s.StreetClickPending; i++)
            {
                SimKit.Settle(host);
                s.TakeAnswers();
            }
            Assert.False(s.StreetClickPending);
            Assert.Equal(expected[^1], s.LastStreetClick);
            Assert.Equal(direct.Waypoints, s.Street!.Waypoints);
            Assert.Equal(direct.Plan, s.Street.Plan);
            Assert.Contains(sent, c => c is Core.Game.Net.StartStreet);
        }
        finally
        {
            host.StopThread();
        }
    }

    /// <summary>
    /// The selection of a match whose simulation runs on its own thread (docs/remake/sim-boundary.md §4.4, "The interface's
    /// reads"): a click is asked of that thread and selects with the frame its answer comes with, to the same target, kind,
    /// actions and buttons as the live rules give; the box's content is a standing question read there; an action's step that
    /// needs the world asks it, and its command goes out with the answer. The main thread reads no live world on the way: the
    /// host refuses it (<c>SimKit.Options</c>).
    /// </summary>
    [Fact]
    public void AClickSelectsAndItsBoxIsReadOnTheSimulationThread()
    {
        if (!MatchKit.Available) return;
        var clock = new ManualClock();
        var (world, host) = Game(60, clock);
        var flag = FlagOf(world, 0);
        var cell = flag.Cell;
        Renderer.BaseSelection.Ensure();
        // what the live rules give for the same click, before the thread runs
        var direct = new MenuSelection(() => world, 0, c => world.Map!.ConstructionFlagsAt(c, 0), _ => true);
        Assert.True(direct.SelectAt(cell));
        var buttons = Enumerable.Range(0, direct.Actions.Count).Select(i => (Shown: direct.ShownAction(i), Can: direct.Availability(direct.ShownAction(i)))).ToList();
        var box = InfoBoxes.Read(world, direct.Kind, direct.Target, "", 0)!;
        var sent = new List<IGameCommand>();
        var s = new MenuSelection(() => host.Shown, 0, c => host.Shown.Map!.ConstructionFlagsAt(c, 0), c => { sent.Add(c); return true; }, () => host);
        double tick = 1.0 / world.System<VillageSystem>().GameConfig.GameSpeed;
        // the grids' copy, which the main thread reads the construction flags from (as the game makes it at set-up)
        host.MirrorGrids();
        host.StartThread();
        try
        {
            // a tick's time passes: the simulation thread runs the tick, serves what was asked and publishes, the main thread
            // takes it
            void Frame()
            {
                clock.Advance(tick);
                SimKit.Settle(host);
                s.TakeAnswers();
                s.Update();
            }
            // the live world is refused on the main thread
            Assert.Throws<InvalidOperationException>(() => host.Shown.TryGet<IFlagView>(direct.Target.Id, out _));
            bool? selected = null;
            s.SelectAt(cell, WorldHits.None, null, r => selected = r);
            Assert.Null(selected);
            Assert.Equal(SelectionKind.None, s.Kind);
            for (int i = 0; i < 4 && selected is null; i++) Frame();
            Assert.True(selected);
            Assert.Equal(direct.Target, s.Target);
            Assert.Equal(direct.Kind, s.Kind);
            Assert.Equal(direct.Actions, s.Actions);
            // the buttons with the click's answer, and again from the frames' facts
            for (int frame = 0; frame < 3; frame++)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    Assert.Equal(buttons[i].Shown, s.ShownAction(i));
                    Assert.Equal(buttons[i].Can, s.Availability(s.ShownAction(i)));
                }
                Frame();
                Assert.Equal(direct.Target, s.Target);
            }
            // the box's content: a standing question, answered with a frame and read anew with every frame
            var watched = new WatchedAnswer<BoxContentQuery, BoxContent>();
            var part = InfoBoxes.Find(s.Kind)!.Open()!;
            var question = new BoxContentQuery(s.Kind!, s.Target, 0, "", part.NewContent);
            BoxContent? content = null;
            for (int i = 0; i < 4 && !watched.TryAnswer(host, host.Shown, question, out content); i++) Frame();
            Assert.NotNull(content);
            Assert.IsType(box.Shown.GetType(), content);
            Assert.Equal(box.Headline, content!.Headline);
            Assert.Equal(direct.Target, content.Target);
            Assert.Equal(((FlagBoxContent)box.Shown).List.Count, ((FlagBoxContent)content).List.Count);
            watched.Dispose();
            // an action whose step needs the world: the flag's removal is tested again on the simulation's thread and sent
            // with the answer
            int destroy = s.Actions.ToList().IndexOf(GameActions.FlagDestroy);
            Assert.True(destroy >= 0);
            if (!buttons[destroy].Can.Available) Assert.Null(s.Press(destroy));
            else
            {
                Assert.Equal(GameActions.FlagDestroy, s.Press(destroy));
                s.Confirm(true);
                Assert.Empty(sent);
                for (int i = 0; i < 4 && sent.Count == 0; i++) Frame();
                Assert.IsType<Core.Game.Net.RemoveFlag>(Assert.Single(sent));
            }
            // a click on nothing: the continuation says so, and the selection is empty
            selected = null;
            s.SelectAt(new MapPos(0, 0), WorldHits.None, null, r => selected = r);
            for (int i = 0; i < 4 && selected is null; i++) Frame();
            Assert.False(selected);
            Assert.True(s.Target.IsNone);
            // without a continuation the answer cannot be returned at once
            Assert.Throws<InvalidOperationException>(() => s.SelectAt(cell));
        }
        finally
        {
            host.StopThread();
        }
    }
}
