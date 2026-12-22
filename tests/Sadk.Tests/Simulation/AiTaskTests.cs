using Core.Game;
using Core.Game.AI;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer players' tasks (docs/remake/mods.md §14.4, <see cref="AiTaskNames"/>): core.game registers the original's
/// steps of <c>Player::Update</c> S 00582af0 in their order; a profile runs a mod's task after the base task it names, with
/// its parameters as preferences, and a mod wraps a base task by its name. On MP_2P_ladybird_isle with its computer player
/// (slot 1); the profiles get the test tasks by an update of their <see cref="AiProfileDef.Tasks"/>.
/// </summary>
public sealed class AiTaskTests
{
    const string Map = "MP_2P_ladybird_isle";

    static SimulationCatalog Catalog => MatchKit.Catalog(SimulationSource.Of("test", typeof(AiTaskLog), typeof(LoggingAiTask),
        typeof(CountedMilitary), typeof(EagerTowerUpgrades), typeof(SkippedLockSmith), typeof(NotedAttackStep), typeof(AfterAttackTask)));

    static (World World, Sadk.Engine.Registry.Registry Registry)? Match(params SlotUse[] tasks) => Match(Catalog, tasks);

    static (World World, Sadk.Engine.Registry.Registry Registry)? Match(SimulationCatalog catalog, params SlotUse[] tasks)
    {
        if (MatchKit.RegistryWith(r =>
            {
                foreach (var e in r.Entries(BaseKinds.AiProfile))
                    foreach (var t in tasks) e.As<AiProfileDef>().Tasks.Add(t);
            }) is not { } registry) return null;
        var problems = new Diagnostics();
        SlotUses.Check(registry, catalog.Named, problems);
        AiTaskNames.Check(registry, catalog.Named, problems);
        Assert.False(problems.HasErrors, string.Join("\n", problems.Errors));
        var map = MatchMaps.Load(MatchKit.Vfs, registry, Map);
        var world = new World(catalog, MatchKit.Setup(map), new WorldInputs(registry, map.Map));
        Assert.NotNull(world.ComputerPlayer(1));
        return (world, registry);
    }

    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    [Fact]
    public void TheBaseTasksAreTheOriginalsStepsInOrder()
    {
        Assert.Equal(new[]
        {
            "ai.arrangement", "ai.selection", "ai.cells", "ai.expansion", "ai.military", "ai.construction", "ai.destruction",
            "ai.needCreation", "ai.economy", "ai.conquered", "ai.sacrifices",
        }, AiTaskNames.Base);
        var registered = MatchKit.Catalog().Named.Registry(AiTaskNames.Registry)!;
        foreach (var name in AiTaskNames.Base) Assert.True(registered.Contains(name), name);
    }

    /// <summary>
    /// The rows of <c>Player::Update</c> S 00582af0 that call several of the original's functions run them as named steps, in
    /// the order of their original updates (<c>CellSystem::Update</c> S 0058aac0, <c>MilitarySystem::Update</c> S 00585380,
    /// <c>ConstructionSystem::Tick</c> S 00592210, the rows 4 and 5 and 10 to 12), each registered by core.game.
    /// </summary>
    [Fact]
    public void TheBundledTasksRunTheOriginalsFunctionsAsStepsInOrder()
    {
        Assert.Equal(new[] { "ai.cells.fullMarks", "ai.cells.expansion", "ai.cells.depotCreation", "ai.cells.validator", "ai.cells.clearing" },
            AiTaskNames.StepsOf(AiTaskNames.Cells));
        Assert.Equal(new[] { "ai.expansion.resourceTarget", "ai.expansion.requests" }, AiTaskNames.StepsOf(AiTaskNames.Expansion));
        Assert.Equal(new[]
        {
            "ai.military.creation", "ai.military.allocation", "ai.military.attack", "ai.military.soldiers", "ai.military.catapults",
            "ai.military.catapultProduction", "ai.military.weapons", "ai.military.coins", "ai.military.upgrade", "ai.military.casern",
            "ai.military.attackWatches", "ai.military.limiter",
        }, AiTaskNames.StepsOf(AiTaskNames.Military));
        Assert.Equal(new[]
        {
            "ai.construction.streets", "ai.construction.streetOptimizer", "ai.construction.routeOptimizer", "ai.construction.forester",
            "ai.construction.ships", "ai.construction.sacrificeSite", "ai.construction.orders",
        }, AiTaskNames.StepsOf(AiTaskNames.Construction));
        Assert.Equal(new[] { "ai.economy.lockSmith", "ai.economy.foodArrangement", "ai.economy.goodsArrangement", "ai.economy.productionControl" },
            AiTaskNames.StepsOf(AiTaskNames.Economy));
        foreach (var task in new[] { AiTaskNames.Arrangement, AiTaskNames.Selection, AiTaskNames.Destruction, AiTaskNames.NeedCreation,
                     AiTaskNames.Conquered, AiTaskNames.Sacrifices })
            Assert.Empty(AiTaskNames.StepsOf(task));
        var registered = MatchKit.Catalog().Named.Registry(AiTaskNames.Registry)!;
        foreach (var task in AiTaskNames.Base)
            foreach (var step in AiTaskNames.StepsOf(task))
            {
                Assert.True(registered.Contains(step), step);
                Assert.Equal(task, AiTaskNames.StepOwner(step));
            }
    }

    /// <summary>
    /// With the base game's tasks and steps alone a computer player runs their work directly (<c>AiPlayer.RunBaseAlone</c>); a
    /// mod's layer of one step makes it run every task through the schedule, and the layer gets every call (one per AI tick of
    /// the player). Over the layer the match ticks as on the direct path: every part of the state hash (the match's mods aside)
    /// and the random draws equal at every 25th tick.
    /// </summary>
    [Fact]
    public void TheBaseTasksRunDirectlyAndAModsLayerIsAskedEveryTick()
    {
        if (Match(MatchKit.Catalog()) is not var (plain, _)) return;
        if (Match(MatchKit.Catalog(SimulationSource.Of("test", typeof(CountingValidatorStep)))) is not var (counted, _)) return;
        var direct = plain.ComputerPlayer(1)!;
        var layered = counted.ComputerPlayer(1)!;
        Assert.True(direct.TasksRunAlone);
        Assert.False(layered.TasksRunAlone);
        Assert.True(counted.Named.TryGet<IAiTask>(AiTaskNames.Registry, AiTaskNames.CellValidator, out var step));
        var layer = Assert.IsType<CountingValidatorStep>(step);
        int expected = 0;
        for (int tick = 0; tick < 1500; tick++)
        {
            if (layered.Active && layered.Cells.All.Count > 0) expected++;
            Run(plain, 1);
            Run(counted, 1);
            if (tick % 25 == 0)
            {
                Assert.Equal(plain.ComputeStateHashes(), counted.ComputeStateHashes());
                Assert.Equal(plain.Random.Draws, counted.Random.Draws);
            }
        }
        Assert.True(expected > 1000);
        Assert.Equal(expected, layer.Runs);
        Assert.Equal(plain.ComputeStateHashes(), counted.ComputeStateHashes());
    }

    /// <summary>
    /// A mod replaces one step (the lock smith) with nothing and wraps another (the attack); its profile task runs right after
    /// the attack step, inside the military. The lock smith's need is never made while the production control, a step beside it,
    /// still turns its cursor; through a save and a load the log and the AI go on in step.
    /// </summary>
    [Fact]
    public void AStepIsReplacedAloneAndAProfileTaskRunsAfterIt()
    {
        if (Match(new SlotUse(AfterAttackTask.Name, ("every", "141"))) is not var (world, _)) return;
        Run(world, 1500);
        var log = world.System<AiTaskLog>();
        var ai = world.ComputerPlayer(1)!;
        Assert.True(log.LockSmithSkips > 0);
        Assert.Equal(Sadk.Engine.Simulation.EntityId.None, ai.LockSmith.NeedId);
        Assert.NotEqual(0, ai.ProductionControl.Cursor);
        Assert.NotEmpty(log.AfterAttackTicks);
        Assert.All(log.AfterAttackTicks, t => Assert.Equal(0, t % 141));
        Assert.All(log.AfterAttackStep, Assert.True);

        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// The profile's task runs every 5 ticks of the player's count, right after the military (which the test's wrapper counts
    /// and leaves to core.game's); a save in between loads with the log and the AI and goes on in step.
    /// </summary>
    [Fact]
    public void AProfilesTaskRunsAfterItsBaseTaskWithItsPreferences()
    {
        if (Match(new SlotUse(LoggingAiTask.Name, ("every", "5"))) is not var (world, _)) return;
        Run(world, 120);
        var log = world.System<AiTaskLog>();
        Assert.NotEmpty(log.Ticks);
        Assert.All(log.Ticks, t => Assert.Equal(0, t % 5));
        Assert.All(log.Slots, s => Assert.Equal(1, s));
        Assert.True(log.MilitaryCalls >= log.Ticks.Count);
        Assert.All(log.AfterMilitary, Assert.True);   // the military ran before it in each logged tick
        // the military's upgrade module (every 37 ticks of the player's count) has looked at territory buildings in turn
        Assert.True(world.ComputerPlayer(1)!.Military.Upgrade.NextBuildingIndex > 0);

        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Run(world, 200);
        Run(loaded, 200);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// The tower preference: a profile that names the eager task upgrades a tower of its own as soon as its stock holds the cost
    /// (<see cref="AiPlayer.TryUpgrade"/>).
    /// </summary>
    [Fact]
    public void AnEagerProfileUpgradesItsTower()
    {
        if (Match(new SlotUse(EagerTowerUpgrades.Name, ("every", "1"))) is not var (world, registry)) return;
        var ai = world.ComputerPlayer(1)!;
        var village = world.System<VillageSystem>();
        var tribe = ai.Tribe!;
        var tower = AiData.BuildingsOf(tribe).Where(b => b.Military.TerritoryBuilding && b.Military.Upgrade?.Entry is not null && b.Military.SoldierLimit > 0)
            .OrderBy(b => b.Military.SoldierLimit).First();
        var castle = village.Buildings.First(b => b.Owner == 1);
        var cell = HexGrid.Spiral(castle.Cell, 14).First(c => HexGrid.Distance(c, castle.Cell) >= 5
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(tower, c, 1));
        Assert.True(world.Execute(new PlaceBuilding(tower.Entry!.OriginalId!.Value, cell.X, cell.Y), 1).Accepted);
        var placed = village.BuildingAt(cell)!;
        village.CompleteFromScript(placed);
        var target = tower.Military.Upgrade!.Entry!.As<BuildingDef>();
        foreach (var c in target.Construction.FrameCost.Concat(target.Construction.Cost))
            ai.GamePlayer.Stock.Add(c.Good!.Entry!.Id, c.Amount * 4);
        Assert.Equal(0, village.UpgradeBlockReason(placed));

        Run(world, 3);
        Assert.Contains(placed.Id.Value, world.System<AiTaskLog>().Upgraded);
        Assert.NotEqual(0, village.UpgradeBlockReason(placed));   // the upgrade runs
    }

    [Fact]
    public void TheLoadRefusesBadTaskUses()
    {
        static IReadOnlyList<string> Problems(params SlotUse[] tasks)
        {
            var r = new Sadk.Engine.Registry.Registry();
            BaseKinds.Register(r, "engine");
            var profile = new AiProfileDef();
            foreach (var t in tasks) profile.Tasks.Add(t);
            r.Define(BaseKinds.AiProfile, "p", profile, "test");
            var problems = new Diagnostics();
            SlotUses.Check(r, Catalog.Named, problems);
            AiTaskNames.Check(r, Catalog.Named, problems);
            return problems.Texts().ToList();
        }

        Assert.Empty(Problems(new SlotUse(LoggingAiTask.Name, ("every", "3")), new SlotUse(EagerTowerUpgrades.Name)));
        Assert.Contains("unknown computer player task 'test.nope'", Assert.Single(Problems(new SlotUse("test.nope"))));
        Assert.Contains("runs for every computer player", Assert.Single(Problems(new SlotUse(AiTaskNames.Military))));
        Assert.Contains("runs for every computer player", Assert.Single(Problems(new SlotUse(AiTaskNames.MilitaryAttack))));
        Assert.Contains("listed twice", Assert.Single(Problems(new SlotUse(LoggingAiTask.Name), new SlotUse(LoggingAiTask.Name))));
        Assert.Contains("every must be 1 or more", Assert.Single(Problems(new SlotUse(LoggingAiTask.Name, ("every", "0")))));
    }
}
