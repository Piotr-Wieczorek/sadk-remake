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
    static (World World, SimHost Host) Game(int ticks)
    {
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed));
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
            // frames without time: no tick runs, the answers are of the world the main thread then holds
            void Frame()
            {
                host.Advance(0, 0);
                host.BeginDraw();
                host.AwaitTicks();
            }
            var asked = new StreetBuildMode(host.World, host, 0, flag.Cell);
            var direct = new StreetBuildMode(host.World, live, 0, flag.Cell);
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
                    Assert.True(direct.UpdatePreview(cursor));
                    Assert.Equal(direct.HoverPlan, asked.HoverPlan);
                    Assert.Equal(direct.Preview.TailRed, asked.Preview.TailRed);
                    Assert.Equal(direct.Preview.Street, asked.Preview.Street);
                    if (direct.HoverPlan.Count > 0) previews++;
                }
            Assert.True(previews > 0);
            // a click: pending until its plan is answered, then the same result and plan as the live queries give
            var target = Enumerable.Range(2, 6).Select(d => new MapPos(flag.Cell.X + d, flag.Cell.Y))
                .First(c => live.CanStreetPassCell(c, 0, StreetType.Land, EntityId.None));
            var sentAsked = new List<IGameCommand>();
            var sentDirect = new List<IGameCommand>();
            var r = asked.HandleClick(target, sentAsked);
            for (int i = 0; i < 3 && r == StreetClick.Pending; i++)
            {
                Frame();
                r = asked.HandleClick(target, sentAsked);
            }
            Assert.Equal(direct.HandleClick(target, sentDirect), r);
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
                host.Advance(0, 0);
                host.BeginDraw();
                host.AwaitTicks();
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
}
