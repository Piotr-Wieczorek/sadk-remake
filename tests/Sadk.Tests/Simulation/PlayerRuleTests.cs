using Core.Game;
using Core.Game.ReadModel.Queries;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The players' rules of api-33 (docs/remake/mod-api.md): <c>players.hostility</c> with the relations table (mod-surface.md
/// A1), <c>players.startLevel</c> and <c>match.playerStart</c> (A9).
/// </summary>
public class PlayerRuleTests
{
    const string Map = "MP_6P_middle_of_nowhere";

    static SimulationCatalog With(params Type[] types) => MatchKit.Catalog(SimulationSource.Of("test", types));

    /// <summary>
    /// <c>Player::IsEnemyOf</c> S 005be280 for two distinct players: another team, or no team.
    /// </summary>
    static bool Original(int team, int otherTeam) => team != otherTeam || team == -1;

    [Fact]
    public void TheBaseRuleIsTheOriginalsFormulaByTeamAndTheRemakesMeaningOfTheOtherRelations()
    {
        var rule = new CoreGameHostility();
        foreach (int a in new[] { -1, 0, 1, 2 })
            foreach (int b in new[] { -1, 0, 1, 2 })
            {
                var q = new HostilityQuery(0, 1, a, b, PlayerRelation.ByTeam);
                Assert.Equal(Original(a, b), rule.IsEnemy(q));
                Assert.Equal(!Original(a, b), rule.SharesSight(q));
                Assert.Equal(Original(a, b), rule.IsEnemy(q with { Relation = PlayerRelation.Named("test.unknown") }));
                Assert.True(rule.IsEnemy(q with { Relation = PlayerRelation.Hostile }));
                Assert.False(rule.SharesSight(q with { Relation = PlayerRelation.Hostile }));
                Assert.False(rule.IsEnemy(q with { Relation = PlayerRelation.Allied }));
                Assert.True(rule.SharesSight(q with { Relation = PlayerRelation.Allied }));
                Assert.False(rule.IsEnemy(q with { Relation = PlayerRelation.Truce }));
                Assert.False(rule.SharesSight(q with { Relation = PlayerRelation.Truce }));
            }
        Assert.Equal(PlayerRelation.Named("test.vassal"), PlayerRelation.Named("test.vassal"));
        Assert.True(PlayerRelation.Named("test.vassal").Value >= ModStates.First);
    }

    [Fact]
    public void AWorldWithoutRelationsOrLayersAsksNoRuleAndAPlayerIsNeverItsOwnEnemy()
    {
        var world = PlacementTests.Build();
        var table = world.System<PlayerTable>();
        Assert.Null(table.Hostility);
        Assert.False(table[0].IsEnemyOf(table[0]));
        Assert.True(table[0].SharesSightWith(table[0]));
        Assert.True(table[0].IsEnemyOf(table.Neutral));                  // the neutral player: no team, everyone's enemy
        Assert.NotNull(PlacementTests.Build(catalog: With(typeof(SimTestTypes.ForwardingHostility))).System<PlayerTable>().Hostility);
        var peace = PlacementTests.Build(catalog: With(typeof(SimTestTypes.EveryoneAtPeace))).System<PlayerTable>();
        Assert.False(peace[0].IsEnemyOf(peace.Neutral));
    }

    [Fact, Trait("Category", "Heavy")]
    public void AForwardingHostilityLayerChangesNothingInAMatchOfComputerPlayers()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var plain = MatchKit.Build(map);
        var forwarded = MatchKit.Build(map, catalog: With(typeof(SimTestTypes.ForwardingHostility)));
        var (p, f) = (MatchKit.GameSpeedHost(plain), MatchKit.GameSpeedHost(forwarded));
        for (int step = 0; step < 20; step++)
        {
            p.Step(150);
            f.Step(150);
            Assert.Equal(plain.ComputeStateHashes(), forwarded.ComputeStateHashes());
        }
    }

    [Fact, Trait("Category", "Heavy")]
    public void ARelationIsSymmetricAnnouncedAskedAndKeptThroughASave()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var catalog = With(typeof(SimTestTypes.Vassals));
        var world = MatchKit.Build(map, catalog: catalog);
        var table = world.System<PlayerTable>();
        var host = MatchKit.GameSpeedHost(world);
        host.Step(100);
        var active = table.ActivePlayers.Select(p => p.Index).ToArray();
        Assert.True(active.Length >= 3);
        var (a, b, c) = (active[0], active[1], active[2]);
        Assert.True(table.IsEnemy(a, b) && table.IsEnemy(b, a));
        var before = world.ComputeStateHashes();

        world.TakeEvents();
        table.SetRelation(b, a, PlayerRelation.Allied);
        table.SetRelation(a, c, SimTestTypes.Vassals.Vassal);
        var changed = world.TakeEvents().OfType<PlayerRelationChanged>().ToArray();
        Assert.Equal(new[]
        {
            new PlayerRelationChanged(Math.Min(a, b), Math.Max(a, b), PlayerRelation.ByTeam, PlayerRelation.Allied),
            new PlayerRelationChanged(Math.Min(a, c), Math.Max(a, c), PlayerRelation.ByTeam, SimTestTypes.Vassals.Vassal),
        }, changed);
        Assert.Equal(PlayerRelation.Allied, table.RelationOf(a, b));
        Assert.Equal(PlayerRelation.Allied, table.RelationOf(b, a));
        Assert.False(table.IsEnemy(a, b) || table.IsEnemy(b, a));
        Assert.True(table.SharesSight(a, b));
        Assert.False(table.IsEnemy(a, c) || table.SharesSight(c, a));
        Assert.True(table.IsEnemy(b, c));
        Assert.NotEqual(before, world.ComputeStateHashes());
        var row = PlayerRow.Of(table[b], null, PlayerTable.SlotCount);
        Assert.False(row.IsEnemyOf(a));
        Assert.True(row.IsEnemyOf(c));

        host.Step(300);
        var loaded = World.Load(catalog, world.Registry!, SaveGame.Parse(host.Save(), world.Registry!));
        var lt = loaded.System<PlayerTable>();
        Assert.Equal(PlayerRelation.Allied, lt.RelationOf(b, a));
        Assert.Equal(SimTestTypes.Vassals.Vassal, lt.RelationOf(c, a));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        host.Step(500);
        MatchKit.GameSpeedHost(loaded).Step(500);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());

        // back to the teams: nothing set, nothing saved or hashed
        world.TakeEvents();
        table.SetRelation(a, b, PlayerRelation.ByTeam);
        table.SetRelation(a, c, PlayerRelation.ByTeam);
        Assert.Equal(2, world.TakeEvents().OfType<PlayerRelationChanged>().Count());
        table.SetRelation(a, a, PlayerRelation.Hostile);
        Assert.Equal(PlayerRelation.ByTeam, table.RelationOf(a, a));
        Assert.True(table.IsEnemy(a, b));
    }

    [Fact, Trait("Category", "Heavy")]
    public void ATeamChangeIsAnnouncedAndTheNewAlliesSpotEachOther()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var world = MatchKit.Build(map);
        var table = world.System<PlayerTable>();
        MatchKit.GameSpeedHost(world).Step(50);
        var active = table.ActivePlayers.Select(p => p.Index).ToArray();
        var (a, b) = (active[0], active[1]);
        table.ChangeTeam(b, 5);
        int was = table[a].Team;
        Assert.NotEqual(5, was);
        world.TakeEvents();
        table.ChangeTeam(a, 5);
        Assert.Equal(new PlayerTeamChanged(a, was, 5), world.TakeEvents().OfType<PlayerTeamChanged>().Single());
        Assert.False(table.IsEnemy(a, b));
        Assert.True(table[a].HasSpotted(b));
        table.ChangeTeam(a, 5);
        Assert.Empty(world.TakeEvents().OfType<PlayerTeamChanged>());
    }

    [Fact]
    public void TheBaseStartLevelIsTheOriginalsTwoTestsOfState()
    {
        var rule = new CoreGameStartLevel();
        // Player::IsStateDefault S 005be350 and Player::IsStateNotDefault S 005be330 by kind and start resources 0..3
        bool[] computerBonus = { false, false, false, true }, otherBonus = { true, true, false, false };
        bool[] computerFood = { true, true, true, false }, otherFood = { false, true, true, true };
        for (int state = 0; state < 4; state++)
        {
            Assert.Equal(computerBonus[state], rule.GetsStartBonus(new StartLevelQuery(0, SlotKind.Computer, state)));
            Assert.Equal(computerFood[state], rule.MinesNeedFood(new StartLevelQuery(0, SlotKind.Computer, state)));
            foreach (var kind in new[] { SlotKind.LocalHuman, SlotKind.Closed })
            {
                Assert.Equal(otherBonus[state], rule.GetsStartBonus(new StartLevelQuery(0, kind, state)));
                Assert.Equal(otherFood[state], rule.MinesNeedFood(new StartLevelQuery(0, kind, state)));
            }
        }
    }

    static Building Castle(World world) => Assert.Single(world.System<VillageSystem>().Buildings);

    [Fact]
    public void AStartLevelLayerDecidesTheBonusAndTheMinesFood()
    {
        var plain = PlacementTests.Build(startResources: 1);
        Assert.Null(plain.System<PlayerTable>().StartLevel);
        Assert.True(plain.System<PlayerTable>()[0].GetsStartBonus);
        Assert.True(plain.System<PlayerTable>()[0].MinesNeedFood);
        var forwarded = PlacementTests.Build(startResources: 1, catalog: With(typeof(SimTestTypes.ForwardingStartLevel)));
        Assert.NotNull(forwarded.System<PlayerTable>().StartLevel);
        Assert.Equal(plain.ComputeStateHashes(), forwarded.ComputeStateHashes());
        var handicapped = PlacementTests.Build(startResources: 1, catalog: With(typeof(SimTestTypes.Handicaps)));
        var p0 = handicapped.System<PlayerTable>()[0];
        Assert.False(p0.GetsStartBonus);
        Assert.False(p0.MinesNeedFood);
        Assert.False(PlayerRow.Of(p0, null, PlayerTable.SlotCount).MinesNeedFood);
        // the castle's stock without the tribe's bonus list
        var bonus = plain.System<PlayerTable>()[0].TribeDef!.BonusResources;
        Assert.NotEmpty(bonus);
        foreach (var g in bonus)
        {
            var good = g.Good!.Entry!;
            Assert.Equal(Castle(plain).OutputStock.GetCount(good) - bonus.Where(b => b.Good!.Entry == good).Sum(b => b.Amount),
                Castle(handicapped).OutputStock.GetCount(good));
        }
    }

    [Fact]
    public void APlayerStartLayerGivesThePlanAndEveryStartIsAnnounced()
    {
        var plain = PlacementTests.Build(startResources: 1);
        var started = Assert.Single(plain.TakeEvents().OfType<PlayerStarted>());
        var castle = Castle(plain);
        Assert.Equal(new PlayerStarted(0, castle.Cell, castle.Type), started);
        var forwarded = PlacementTests.Build(startResources: 1, catalog: With(typeof(SimTestTypes.ForwardingPlayerStart)));
        Assert.Equal(plain.ComputeStateHashes(), forwarded.ComputeStateHashes());
        var more = PlacementTests.Build(startResources: 1, catalog: With(typeof(SimTestTypes.MorePlanks)));
        var planks = more.Registry!.Get(BaseKinds.Good, "plank");
        Assert.Equal(castle.OutputStock.GetCount(planks) + 5, Castle(more).OutputStock.GetCount(planks));
        Assert.Equal(plain.System<PlayerTable>()[0].Stock.CountOf(planks.Id) + 5, more.System<PlayerTable>()[0].Stock.CountOf(planks.Id));
        Assert.Throws<InvalidOperationException>(() => PlacementTests.Build(catalog: With(typeof(SimTestTypes.StartOffTheMap))));
    }

    [Fact, Trait("Category", "Heavy")]
    public void ForwardingStartLayersChangeNothingAndAModsStartKeepsThroughASave()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var setup = MatchKit.Setup(map) with { StartResources = StartResourceLevels.Medium };   // the humans get the bonus
        var plain = MatchKit.Build(map, setup);
        var forwarded = MatchKit.Build(map, setup, With(typeof(SimTestTypes.ForwardingStartLevel), typeof(SimTestTypes.ForwardingPlayerStart)));
        var catalog = With(typeof(SimTestTypes.Handicaps));
        var handicapped = MatchKit.Build(map, setup, catalog);
        Assert.Contains(plain.System<PlayerTable>().ActivePlayers, p => p.GetsStartBonus);
        var (p, f, h) = (MatchKit.GameSpeedHost(plain), MatchKit.GameSpeedHost(forwarded), MatchKit.GameSpeedHost(handicapped));
        for (int step = 0; step < 10; step++)
        {
            p.Step(150);
            f.Step(150);
            h.Step(150);
            Assert.Equal(plain.ComputeStateHashes(), forwarded.ComputeStateHashes());
        }
        Assert.NotEqual(plain.ComputeStateHashes(), handicapped.ComputeStateHashes());
        var loaded = World.Load(catalog, handicapped.Registry!, SaveGame.Parse(h.Save(), handicapped.Registry!));
        Assert.Equal(handicapped.ComputeStateHashes(), loaded.ComputeStateHashes());
        Assert.False(loaded.System<PlayerTable>()[0].GetsStartBonus);
        h.Step(300);
        MatchKit.GameSpeedHost(loaded).Step(300);
        Assert.Equal(handicapped.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    static List<MessagePosted> Warnings(World world, int ticks)
    {
        var host = MatchKit.Host(world);
        return host.Step(ticks).Records.SelectMany(r => r.Events.ToArray()).OfType<MessagePosted>()
            .Where(m => m.MessageKey is "!low resources" or "!low soldiers").ToList();
    }

    [Fact]
    public void ALowStockLayerDecidesTheWarningsAndIsAskedOncePerPlayer()
    {
        var plain = Warnings(PlacementTests.Build(), 200);
        Assert.Contains(plain, m => m.MessageKey == "!low soldiers");          // the fixture stocks no soldier
        var forwarded = Warnings(PlacementTests.Build(catalog: With(typeof(SimTestTypes.ForwardingLowStock))), 200);
        Assert.Equal(plain.Select(m => (m.Player, m.MessageKey, m.Type, string.Join(",", m.Args))),
            forwarded.Select(m => (m.Player, m.MessageKey, m.Type, string.Join(",", m.Args))));
        SimTestTypes.NoLowStockWarnings.Asked = 0;
        var world = PlacementTests.Build(catalog: With(typeof(SimTestTypes.NoLowStockWarnings)));
        Assert.Empty(Warnings(world, 200));
        Assert.Equal(1, SimTestTypes.NoLowStockWarnings.Asked);
        var table = world.System<PlayerTable>();
        Assert.Equal(0, table.LowStockOf(table[0]).Soldiers);
        var basic = PlacementTests.Build().System<PlayerTable>();
        Assert.Equal(PlayerTable.LowResourceThresholds(basic[0].TribeDef!), basic.LowStockOf(basic[0]).Goods);
        Assert.Equal(5, basic.LowStockOf(basic[0]).Soldiers);
    }

    [Fact, Trait("Category", "Heavy")]
    public void AnAssetTransferHandsEverythingOverAndIsAnnounced()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var world = MatchKit.Build(map);
        // the transfer is called between two ticks, as a test does: the fences, which refuse ids taken there, stay off
        var options = SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed) with { Fences = false };
        var host = new Sadk.Session.SimHost(world, new Sadk.Session.OfflineTransport(world.Catalog.Commands), options);
        host.Step(1500);
        var table = world.System<PlayerTable>();
        var village = world.System<VillageSystem>();
        var net = world.System<Core.Game.Net.StreetNetSystem>();
        var active = table.ActivePlayers.Select(p => p.Index).ToArray();
        var (from, to) = (active[0], active[1]);
        int buildings = village.Buildings.Count(b => b.Owner == from), toBuildings = village.Buildings.Count(b => b.Owner == to);
        Assert.True(buildings > 0);
        world.TakeEvents();
        table.TransferAssets(from, to);
        Assert.Equal(new PlayerAssetsTransferred(from, to), world.TakeEvents().OfType<PlayerAssetsTransferred>().Single());
        Assert.Equal(0, village.Buildings.Count(b => b.Owner == from));
        Assert.Equal(toBuildings + buildings, village.Buildings.Count(b => b.Owner == to));
        Assert.Empty(net.FlagsOf(from));
        Assert.Empty(world.System<Core.Game.Settlers.SettlerSystem>().All.Where(s => s.Owner == from));
        table.TransferAssets(from, 7);                                   // an inactive player: nothing
        Assert.Empty(world.TakeEvents().OfType<PlayerAssetsTransferred>());
        host.Step(200);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(host.Save(), world.Registry!));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        host.Step(300);
        new Sadk.Session.SimHost(loaded, new Sadk.Session.OfflineTransport(loaded.Catalog.Commands), options).Step(300);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    [Fact]
    public void ACinematicStopsEverySystemWithTheCapabilityAndStartsThemAgain()
    {
        var world = PlacementTests.Build(catalog: With(typeof(SimTestTypes.CinematicListener)));
        var ai = world.System<Core.Game.AI.ComputerPlayerSystem>();
        var chests = world.System<Core.Game.Chests.ChestSystem>();
        var sacrifices = world.System<Core.Game.Sacrifices.SacrificeSystem>();
        var listener = world.System<SimTestTypes.CinematicListener>();
        Assert.Contains(listener, world.Capabilities<Core.Game.MapScript.ICinematicPause>());
        Assert.True(ai.Enabled && chests.Enabled && !sacrifices.Paused);
        Core.Game.MapScript.GameCinematic.Begin(world);
        Assert.False(ai.Enabled || chests.Enabled);
        Assert.True(sacrifices.Paused && sacrifices.CinematicActive);
        Assert.True(listener.Paused);
        Assert.Equal(1, listener.Began);
        Core.Game.MapScript.GameCinematic.End(world);
        Assert.True(ai.Enabled && chests.Enabled && !sacrifices.Paused && !sacrifices.CinematicActive);
        Assert.Equal((1, false), (listener.Ended, listener.Paused));
        // the computer players' kept byte: disabled before the cinematic, disabled after it
        ai.Enabled = false;
        Core.Game.MapScript.GameCinematic.Begin(world);
        Core.Game.MapScript.GameCinematic.End(world);
        Assert.False(ai.Enabled);
    }

    [Fact]
    public void TheEditorsWorldSetsUpEverySystemWithTheCapability()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var plain = Core.Game.Editing.EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, map);
        var world = Core.Game.Editing.EditorWorlds.Build(With(typeof(SimTestTypes.EditorObjects)), MatchKit.Registry, map);
        var objects = world.System<SimTestTypes.EditorObjects>();
        Assert.Equal(1, objects.Placed);
        Assert.True(objects.PlacedId >= 1UL << 62);                       // the set-up range: the map's counter as without it
        Assert.Equal(plain.Ids.Next, world.Ids.Next);
        Assert.Equal(plain.System<Core.Game.Village.VillageSystem>().Buildings.Count, world.System<Core.Game.Village.VillageSystem>().Buildings.Count);
        var opened = map.Map;
        var exported = Core.Game.Editing.EditorWorlds.ExportMap(world, opened);
        Assert.Equal(1, objects.TookOff);
        Assert.Equal(0u, exported.GridStates[0] & Sadk.Engine.Simulation.GridBits.LogicObject);
        Assert.Equal(Core.Game.Editing.EditorWorlds.ExportMap(plain, opened).GridStates.Skip(1), exported.GridStates.Skip(1));
    }
}
