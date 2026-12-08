using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using NavalCombatFix;
using NavalCombatFix.Invasion;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Mods.NavalCombatFix;

/// <summary>
/// The naval invasion's scene on MP_6P_ship_ahoi (no computer players): player 0's harbour (36, 71), the free harbour (45, 55)
/// across its route on player 1's landmass (player 1's castle at (27, 55)), player 0's castle flag (42, 75). The match runs
/// {core.game, navalcombatfix} with the mod's settings as given (the others at their defaults).
/// </summary>
sealed class InvasionScene
{
    public const string MapName = "MP_6P_ship_ahoi";

    public static readonly EntityId HomeHarbourId = new(155019), FarHarbourId = new(175051), RouteId = new(175082);

    public static readonly MapPos CastleFlag = new(42, 75);

    InvasionScene(World world)
    {
        World = world;
        Navy = world.System<NavySystem>();
        Map = world.System<MapSystem>();
        Village = world.System<VillageSystem>();
        Military = world.System<MilitarySystem>();
        Net = world.System<StreetNetSystem>();
        Players = world.System<PlayerTable>();
    }

    public World World { get; }
    public NavySystem Navy { get; }
    public MapSystem Map { get; }
    public VillageSystem Village { get; }
    public MilitarySystem Military { get; }
    public StreetNetSystem Net { get; }
    public PlayerTable Players { get; }
    public Harbour Home => Navy.HarbourById(HomeHarbourId)!;
    public Harbour Far => Navy.HarbourById(FarHarbourId)!;
    public ShipRoute Route => Navy.RouteById(RouteId)!;
    public InvasionSystem Invasion => World.System<InvasionSystem>();

    /// <summary>
    /// The player messages of the ticks stepped so far.
    /// </summary>
    public List<MessagePosted> Messages { get; } = new();

    /// <summary>
    /// The catalog of {core.game, navalcombatfix} with the mod's settings declared and set as given.
    /// </summary>
    public static SimulationCatalog Catalog(params (string Name, string Value)[] settings)
    {
        var values = NavalCombatFixModTests.Declared();
        values.SetValues(settings.Select(s => ($"navalcombatfix.{s.Name}", s.Value)));
        var c = SimulationCatalog.Build(new[] { SimKit.CoreGame, SimKit.NavalCombatFix }, values);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    /// <summary>
    /// The scene's match with the mod (settings as given), or core.game alone; null without the conversion. One tick run.
    /// </summary>
    public static InvasionScene? Open(bool mod = true, params (string Name, string Value)[] settings) =>
        Open(mod, Array.Empty<int>(), settings);

    /// <summary>
    /// The scene's match with the mod (settings as given) and the players named as gods (they build at once and their
    /// headquarters serve soldiers: <see cref="MatchSetup.GodPlayers"/>); null without the conversion. One tick run.
    /// </summary>
    public static InvasionScene? WithGods(int[] gods, params (string Name, string Value)[] settings) => Open(true, gods, settings);

    static InvasionScene? Open(bool mod, int[] gods, (string Name, string Value)[] settings)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(MapName);
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = gods }, mod ? Catalog(settings) : MatchKit.Catalog());
        world.TakeEvents();
        var scene = new InvasionScene(world);
        scene.Step();
        return scene;
    }

    /// <summary>
    /// A scene over a loaded world (its messages from then on).
    /// </summary>
    public static InvasionScene Of(World world) => new(world);

    public void Step(int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            World.BeginTick();
            World.UpdateSystems();
            foreach (var e in World.TakeEvents())
                if (e is MessagePosted m) Messages.Add(m);
        }
    }

    /// <summary>
    /// Steps until the condition holds, at most <paramref name="limit"/> ticks; whether it holds.
    /// </summary>
    public bool StepUntil(Func<bool> until, int limit)
    {
        for (int i = 0; i < limit && !until(); i++) Step();
        return until();
    }

    /// <summary>
    /// Runs a command as the offline session does between two ticks; its messages are collected with the next tick's.
    /// </summary>
    public CommandResult Run(IGameCommand command, int sender = 0) => World.Execute(command, sender);

    /// <summary>
    /// An idle ship of the player anchored off the home harbour (the anchorage search finds a tile at the coast).
    /// </summary>
    public Ship AnchoredShip(int player = 0)
    {
        var ship = Navy.CreateShip(player, Home.Exits[0].Cell);
        Assert.True(StepUntil(() => ship.Movement.LyingStill && !ship.Movement.MarkedTile.IsNone, 1000));
        return ship;
    }

    /// <summary>
    /// A land street of player 0 from the castle's flag to the home harbour's flag: the expedition's cargo gathers over it.
    /// </summary>
    public void StreetFromCastle()
    {
        var planner = World.System<StreetPlannerSystem>()[0];
        planner.BuildStreet(CastleFlag, StreetType.Land);
        planner.ExtendTo(Home.Cell);
        Assert.NotNull(Net.BuildStreet(0, planner.TakePath(), StreetType.Land));
    }

    /// <summary>
    /// A guard house of player 0 (a god, <see cref="WithGods"/>) placed by the game's command as near the home harbour as one fits
    /// on its landmass, its flag joined to the home harbour's street and player 0's garrison sliders at full, stepped until it
    /// stands with its garrison full. Its soldiers reach player 1's land only by sea.
    /// </summary>
    public Building GuardHouseByHome()
    {
        var entry = World.Registry!.Get(BaseKinds.Building, "guardHouse");
        var type = (BuildingDef)entry.Definition!;
        int continent = Map.ContinentAt(Home.Cell);
        var garrisons = Military.Garrisons;
        // the military menu's garrison sliders at full for every zone (far from the enemy the default 0.1 wants one soldier)
        Assert.Equal(CommandResult.Ok, Run(new SetFarAllocationFactor(1f)));
        Assert.Equal(CommandResult.Ok, Run(new SetMediumAllocationFactor(1f)));
        foreach (var c in Enumerable.Range(2, 6).SelectMany(d => HexGrid.Ring(Home.Cell, d)))
        {
            if (!Map.InMap(c) || Map.ContinentAt(c) != continent || !Map.Query.CanPlaceBuildingTypeAt(type, c, 0)) continue;
            if (!Run(new PlaceBuilding(entry.OriginalId!.Value, c.X, c.Y)).Accepted) continue;
            var b = Village.BuildingAt(c)!;
            // its flag joined to the home harbour's street: the headquarters' soldiers come over it
            var planner = World.System<StreetPlannerSystem>()[0];
            planner.BuildStreet(HexGrid.Step(c, 1), StreetType.Land);
            planner.ExtendTo(Home.Cell);
            Assert.NotNull(Net.BuildStreet(0, planner.TakePath(), StreetType.Land));
            Assert.True(StepUntil(() => b.Finished && garrisons.GarrisonOf(b).Count(garrisons.IsAvailableInBuilding) >= type.Military.SoldierLimit, 2000),
                $"guard house at {c}: finished {b.Finished}, {garrisons.GarrisonOf(b).Count(garrisons.IsAvailableInBuilding)} of {type.Military.SoldierLimit}");
            return b;
        }
        throw new InvalidOperationException($"no place for a guard house of player 0 around {Home.Cell}");
    }

    /// <summary>
    /// Player 0 explores the free harbour's surroundings, as an expedition's arrival does (radius 10).
    /// </summary>
    public void Scout() => Map.ExploreArea(Far.Cell, 10, 0);

    /// <summary>
    /// The free harbour on the border of player 1's land: every cell within <paramref name="radius"/> of it but its own is
    /// player 1's, so no colony fits there, while the harbour cell (nobody's) keeps the harbour free.
    /// </summary>
    public void EnemyLandAroundFar(int radius = 9)
    {
        var far = Far.Cell;
        for (int y = far.Y - radius; y <= far.Y + radius; y++)
            for (int x = far.X - radius - 1; x <= far.X + radius + 1; x++)
            {
                var c = new MapPos(x, y);
                if (Map.InMap(c) && c != far && HexGrid.Distance(far, c) <= radius) Map.SetTerritory(c, 1);
            }
        Map.RefreshTerritoryBorderBits(far.X - radius - 3, far.Y - radius - 3, far.X + radius + 4, far.Y + radius + 4);
        Step();
        Assert.Equal(-1, Far.Owner);
    }

    /// <summary>
    /// Whether a colony of player 0 fits at the free harbour.
    /// </summary>
    public bool ColonyFitsAtFar => InvasionSystem.ColonyFits(Navy, Far, 0);

    /// <summary>
    /// A ship of player 0 sent on an expedition to the free harbour, without its loading: the expedition assigned as the
    /// game's command does, then put on its way out (state 4) and sailed there. The ship arrives lying still.
    /// </summary>
    public Ship ExpeditionArriving()
    {
        var ship = AnchoredShip();
        Assert.True(Navy.Expeditions.AssignNearestIdleShip(Route, 0));
        new ExpeditionContext(Navy, ship).Enter(ExpeditionStates.SailToTarget);
        ship.SailTo(Far);
        Assert.True(StepUntil(() => ship.ExpeditionState != ExpeditionStates.SailToTarget, 4000), "the expedition did not arrive");
        return ship;
    }

    /// <summary>
    /// The invasion prepared by its command on a scouted free harbour without room, with an anchored idle ship.
    /// </summary>
    public Ship Prepared()
    {
        Scout();
        EnemyLandAroundFar();
        var ship = AnchoredShip();
        Assert.Equal(CommandResult.Ok, Run(new PrepareInvasion(RouteId.Value, 0)));
        Assert.True(ship.ExpeditionActive);
        Assert.Equal(InvasionStates.SailHome, ship.ExpeditionState);
        return ship;
    }

    /// <summary>
    /// The prepared invasion's ship at its home harbour, skipping the cargo: put into <see cref="InvasionStates.Ready"/> when
    /// it would begin to gather.
    /// </summary>
    public Ship ReadyWithoutCargo()
    {
        var ship = Prepared();
        Assert.True(StepUntil(() => ship.ExpeditionState == InvasionStates.Load, 2000), $"state {ship.ExpeditionState}");
        new ExpeditionContext(Navy, ship).Enter(InvasionStates.Ready);
        Step();
        Assert.Equal(InvasionStates.Ready, ship.ExpeditionState);
        Assert.Equal(Home.Id, ship.Movement.TargetHarbour);
        return ship;
    }

    /// <summary>
    /// Player 0's attack on player 1's castle, with the invasion ship linked to its fight (the combat half's <c>route_ship</c>
    /// does this for an attack on the target's landmass) and one soldier of player 0 waiting at the home harbour, linked to
    /// the ship's mission.
    /// </summary>
    public (Fight Fight, Soldier Soldier, Building Target) Attack(Ship ship)
    {
        var target = Village.Buildings.First(b => b.Owner == 1 && b.Definition.Depot);
        var fight = Military.AttackDispatch.StartAttack(0, target, 1f);
        Navy.LinkMilitaryFight(fight, ship);
        var soldier = Soldier(Home.Cell);
        Navy.LinkMilitarySoldier(soldier, ship.Id);
        return (fight, soldier, target);
    }

    /// <summary>
    /// A soldier of player 0 standing still on the cell.
    /// </summary>
    public Soldier Soldier(MapPos cell)
    {
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        var soldier = (Soldier)World.System<SettlerSystem>().CreateSettler(0, cell, good, false)!;
        soldier.State = MilitarySystem.States.InBuilding;
        return soldier;
    }

    /// <summary>
    /// The keys of the messages to the player so far.
    /// </summary>
    public List<string> MessagesTo(int player) => Messages.Where(m => m.Player == player).Select(m => m.MessageKey).ToList();
}
