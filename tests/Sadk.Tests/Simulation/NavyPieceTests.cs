using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The named pieces <c>navy.militaryMission</c> (<see cref="MilitaryMission"/>, <c>NNavy::Military::Update</c> S 005ba250) and
/// <c>navy.expedition</c> (<see cref="ShipExpedition"/>, <c>NNavy::Expedition::Update</c> S 005b8ac0): the base game registers
/// them and records nothing; a mod's layer is asked at each step it overrides and its answer is used; a ship in a mod's state
/// saves and loads in it. On MP_6P_ship_ahoi as <see cref="SeaAttackTests"/> and <see cref="ExpeditionTests"/>.
/// </summary>
public sealed class NavyPieceTests(ITestOutputHelper output)
{
    const string Map = "MP_6P_ship_ahoi";

    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);
    static readonly MapPos CastleFlag = new(42, 75);

    static SimulationSource Mod(params Type[] types) => SimulationSource.Of("test", types);

    sealed record Run(World World, NavySystem Navy)
    {
        public void Step(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                World.TakeEvents();
            }
        }

        public List<SimEvent> StepWithEvents()
        {
            World.BeginTick();
            World.UpdateSystems();
            return World.TakeEvents().ToList();
        }

        public NavyPieceLog Log => World.System<NavyPieceLog>();
    }

    static Run? Open(params Type[] mod) =>
        Open(mod.Length == 0 ? null : MatchKit.Catalog(Mod(mod.Append(typeof(NavyPieceLog)).ToArray())), MatchKit.Available);

    static Run? Open(SimulationCatalog? catalog, bool available = true)
    {
        if (!available || !MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(Map), null, catalog);
        world.TakeEvents();
        var run = new Run(world, world.System<NavySystem>());
        run.Step();
        return run;
    }

    // an idle ship of player 0 anchored off the home harbour
    static Ship AnchoredShip(Run run)
    {
        var ship = run.Navy.CreateShip(0, run.Navy.HarbourById(HomeHarbour)!.Exits[0].Cell);
        for (int i = 0; i < 1000 && (ship.Movement.MarkedTile.IsNone || !ship.Movement.LyingStill); i++) run.Step();
        Assert.False(ship.Movement.MarkedTile.IsNone);
        Assert.True(ship.Movement.LyingStill);
        return ship;
    }

    /// <summary>
    /// The ship's condition (mod-surface.md N7, mod-api.md M5): the ferry's step <c>NavyCondition::Update</c> S 005bdc30 raises an
    /// anchored ship's by one a tick up to 100, and every change is announced while wanted (<see cref="ShipConditionChanged"/>):
    /// a mod's damage with its source, the step's repair without; a damage below 1 sinks the ship (its drop to −100 announced
    /// too), which a repair then does not reach. A ferry layer that overrides the step keeps the condition where the damage left it. Nothing is made while nothing
    /// wants it.
    /// </summary>
    [Fact]
    public void AShipsConditionChangesAreAnnouncedAndItsStepIsAPiecesStep()
    {
        if (Open() is not { } run) return;
        var ship = AnchoredShip(run);
        Assert.Equal(100, ship.Condition);
        var source = new EntityId(424242);
        ship.Damage(30, source);
        Assert.Empty(run.StepWithEvents().OfType<ShipConditionChanged>());   // nothing wanted: none made, the step repaired one
        Assert.Equal(71, ship.Condition);
        using (run.World.Interest.Want<ShipConditionChanged>())
        {
            ship.Damage(30, source);
            var damaged = Assert.Single(run.World.TakeEvents().OfType<ShipConditionChanged>());
            Assert.Equal(new ShipConditionChanged(ship.Id, 0, 41, -30, source), damaged);
            var repaired = Enumerable.Range(0, 5).SelectMany(_ => run.StepWithEvents().OfType<ShipConditionChanged>()).ToList();
            Assert.Equal(Enumerable.Range(42, 5).Select(c => new ShipConditionChanged(ship.Id, 0, c, 1, EntityId.None)), repaired);
            ship.Repair(1000);
            Assert.Equal(new ShipConditionChanged(ship.Id, 0, 100, 54, EntityId.None), Assert.Single(run.World.TakeEvents().OfType<ShipConditionChanged>()));
            ship.Damage(150, source);
            Assert.Equal(ShipStates.Sinking, ship.State);
            // the damage, then the sinking's drop to −100 (S 005bb010), each announced
            Assert.Equal(new[] { (-50, -150, source), (-100, -50, EntityId.None) },
                run.World.TakeEvents().OfType<ShipConditionChanged>().Select(e => (e.Condition, e.Change, e.Source)));
            ship.Repair(10);
            Assert.Equal(-100, ship.Condition);
        }

        if (Open(typeof(SteadyConditionFerry)) is not { } steady) return;
        var kept = AnchoredShip(steady);
        kept.Damage(30);
        steady.Step(10);
        Assert.Equal(70, kept.Condition);
    }

    [Fact]
    public void CoreGameRegistersTheMissionAndTheExpeditionAndRecordsNothing()
    {
        var c = SimKit.Catalog(SimKit.CoreGame);
        foreach (var (registry, name, type) in new[]
                 {
                     (NavyNames.MilitaryMissionRegistry, NavyNames.MilitaryMission, typeof(MilitaryMission)),
                     (NavyNames.ExpeditionRegistry, NavyNames.Expedition, typeof(ShipExpedition)),
                 })
        {
            var (only, implementation) = Assert.Single(c.Named.Registry(registry)!.Entries);
            Assert.Equal(name, only);
            Assert.Equal("core.game", implementation.Owner);
            Assert.Equal(type, implementation.Type);
        }
        Assert.Null(c.Named.Record);
        var navy = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<NavySystem>();
        Assert.IsType<MilitaryMission>(navy.Mission);
        Assert.IsType<ShipExpedition>(navy.Expedition);
    }

    [Fact]
    public void AModsMissionAndExpeditionStackOverTheBaseAndTheMatchRecordsThem()
    {
        var c = SimKit.Catalog(SimKit.CoreGame, Mod(typeof(RestingMission), typeof(HoldingExpedition), typeof(NavyPieceLog)));
        Assert.Empty(c.Diagnostics.Errors);
        var navy = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<NavySystem>();
        Assert.IsType<RestingMission>(navy.Mission);
        Assert.IsType<HoldingExpedition>(navy.Expedition);
        var record = c.Named.Record!;
        foreach (var (name, implementation) in record.Where(r => r.Name.StartsWith(NavyNames.MilitaryMissionRegistry) || r.Name.StartsWith(NavyNames.ExpeditionRegistry)))
            output.WriteLine($"{name} = {implementation}");
        // each stack: the mod's layer over the base game's piece
        Assert.Contains(record, r => r.Name == $"{NavyNames.MilitaryMissionRegistry}:{NavyNames.MilitaryMission}"
            && r.Implementation.Contains(typeof(RestingMission).FullName!) && r.Implementation.Contains(typeof(MilitaryMission).FullName!));
        Assert.Contains(record, r => r.Name == $"{NavyNames.ExpeditionRegistry}:{NavyNames.Expedition}"
            && r.Implementation.Contains(typeof(HoldingExpedition).FullName!) && r.Implementation.Contains(typeof(ShipExpedition).FullName!));
    }

    [Fact]
    public void TheShiplessBuildingSearchAsksTheExpeditionPiece()
    {
        if (Open() is not { } plain || Open(typeof(HoldingExpedition)) is not { } run) return;
        var far = run.Navy.HarbourById(FarHarbour)!;
        Assert.Equal(-1, far.Owner);
        // S 00555510: the tribe's expedition building, as the piece's BuildingType answers it for a ship of the player
        var type = run.Navy.Expeditions.ExpeditionBuilding(0);
        Assert.NotNull(type);
        var def = (BuildingDef)type!.Definition;
        var expected = plain.Navy.Expeditions.FindBuildingPosition(plain.Navy.HarbourById(FarHarbour)!, def, 0);
        Assert.NotEqual(MapPos.None, expected);
        // without a ship (the sea link's "room for a colony"): the mod's step is asked, its answer is the result
        Assert.Equal(expected, run.Navy.Expeditions.FindBuildingPosition(far, def, 0));
        Assert.Equal(1, run.Log.Positions);
        run.Log.Position = MapPos.None;
        Assert.Equal(MapPos.None, run.Navy.Expeditions.FindBuildingPosition(far, def, 0));
        Assert.Equal(2, run.Log.Positions);
    }

    [Fact]
    public void BoardMissionLinksTheSoldierAndSendsItToTheShipsHarbour()
    {
        if (Open() is not { } run) return;
        var ship = AnchoredShip(run);
        var home = run.Navy.HarbourById(HomeHarbour)!;
        ship.StartMission(run.Navy.RouteById(Route)!, null);
        Assert.True(ship.MilitaryActive);
        Assert.Equal(MissionStates.SailToOwnEnd, ship.MilitaryState);
        Assert.Equal(Route, ship.Movement.Route);
        // the ferry takes the mission up (state 5) and state 0 sends the ship to its own end, which becomes its harbour
        for (int i = 0; i < 10 && ship.MilitaryState == MissionStates.SailToOwnEnd; i++) run.Step();
        Assert.Equal(ShipStates.MilitaryMission, ship.State);
        Assert.Equal(HomeHarbour, ship.Movement.TargetHarbour);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        var cell = home.Cell;
        for (int i = 0; i < 3; i++) cell = HexGrid.Step(cell, 3);
        var soldier = (Soldier)run.World.System<SettlerSystem>().CreateSettler(0, cell, good, false)!;
        soldier.BoardMission(ship);
        Assert.Equal(ship.Id, soldier.Ship);
        Assert.Equal(new[] { soldier.Id }, ship.MilitarySoldiers);
        Assert.Equal(MilitarySystem.States.GoHome, soldier.State);
        // Soldier::Update S 006594a0 state 0x21 with a ship link: to the ship's harbour (0x31)
        run.Step();
        Assert.Equal(MilitarySystem.States.HomeToShip, soldier.State);
        ship.FinishMission();
        Assert.False(ship.MilitaryActive);
        Assert.False(soldier.Ship.IsValid);
        Assert.Empty(ship.MilitarySoldiers);
        Assert.False(ship.Movement.Route.IsValid);
    }

    // SeaAttackTests' set-up under a mod: player 1 owns the far harbour and a castle on its landmass; player 0's idle ship
    // anchored off its home harbour is sent with the attack's fight; one soldier of player 0 on the home harbour cell joins
    static (Run Run, Ship Ship, Soldier Soldier, Fight Fight)? SeaAttack(params Type[] mod) => SeaAttack(Open(mod));

    static (Run Run, Ship Ship, Soldier Soldier, Fight Fight)? SeaAttack(Run? opened)
    {
        if (opened is not { } run) return null;
        var village = run.World.System<VillageSystem>();
        var home = run.Navy.HarbourById(HomeHarbour)!;
        var far = run.Navy.HarbourById(FarHarbour)!;
        run.World.System<MapSystem>().AddTerritorySource(far.Cell, 4, 1, true);
        run.Step();
        Assert.Equal(1, far.Owner);
        var castle0 = village.Buildings.First(b => b.Owner == 0);
        var castle1 = village.Buildings.First(b => b.Owner == 1);
        var cell = far.Cell;
        for (int i = 0; i < 6; i++) cell = HexGrid.Step(cell, 3);
        var target = village.PlaceBuilding(run.World.System<PlayerTable>()[1], castle1.Type!, cell);
        var ship = AnchoredShip(run);
        var military = run.World.System<MilitarySystem>();
        var fight = military.AttackDispatch.StartAttack(0, target, 1f);
        // the sea link's ship for one building of the fight, asked as StartAttack's dispatch asks it (S 00575510)
        var dispatching = military.AttackDispatch.SeaContext(true) with { Dispatching = fight, MissionShipsReady = true };
        Assert.Same(ship, military.SeaLink.PrepareShip(dispatching, castle0, target, military.SeaLink.FindSeaLink(dispatching, castle0, target)));
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        var soldier = (Soldier)run.World.System<SettlerSystem>().CreateSettler(0, home.Cell, good, false)!;
        soldier.State = MilitarySystem.States.InBuilding;
        run.Navy.LinkMilitarySoldier(soldier, ship.Id);
        return (run, ship, soldier, fight);
    }

    [Fact]
    public void AMissionLayerIsAskedForItsRouteEndsAndItsAnswerIsUsed()
    {
        if (SeaAttack(typeof(HomeLandingMission)) is not var (run, ship, _, _)) return;
        // state 3 sails to the landing end the mod answers: the home harbour, where the soldier boarded
        for (int i = 0; i < 4000 && ship.MilitaryState != MissionStates.LandAttackers; i++) run.Step();
        Assert.Equal(MissionStates.LandAttackers, ship.MilitaryState);
        Assert.Equal(HomeHarbour, ship.Movement.TargetHarbour);
    }

    [Fact]
    public void AShipInAModsMissionStateSavesAndLoadsInIt()
    {
        if (SeaAttack(typeof(RestingMission)) is not var (run, ship, soldier, _)) return;
        var seen = new List<int>();
        void Watch(Run r, Ship s, int limit, Func<bool> until)
        {
            for (int i = 0; i < limit && !until(); i++)
            {
                r.Step();
                if (s.MilitaryActive && (seen.Count == 0 || seen[^1] != s.MilitaryState)) seen.Add(s.MilitaryState);
            }
        }
        Watch(run, ship, 4000, () => ship.MilitaryState == MissionStates.BoardReturning);
        Assert.Equal(MissionStates.BoardReturning, ship.MilitaryState);
        soldier.FightState.LeftFight = true;
        Watch(run, ship, 4000, () => ship.MilitaryState == RestingMission.Rest);
        Assert.Equal(RestingMission.Rest, ship.MilitaryState);
        Assert.True(run.Log.LoadingEnds > 0);
        Assert.True(run.Log.LandingEnds > 0);
        // the mod's state is the ship's: saved, loaded, saved again to the same bytes
        var bytes = run.World.Save(run.World.CurrentClock);
        var world = World.Load(run.World.Catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Equal(run.World.ComputeStateHash(), world.ComputeStateHash());
        Assert.True(world.Save(world.CurrentClock).AsSpan().SequenceEqual(bytes), "saved again, the bytes differ");
        var loaded = new Run(world, world.System<NavySystem>());
        var again = loaded.Navy.ShipById(ship.Id)!;
        Assert.Equal(RestingMission.Rest, again.MilitaryState);
        Assert.True(again.MilitaryActive);
        // the loaded ship rests until the period's tick, then sails back as the base does and the mission ends
        Watch(loaded, again, 4000, () => !again.MilitaryActive);
        output.WriteLine($"mission states {string.Join(" ", seen)}");
        Assert.False(again.MilitaryActive);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, RestingMission.Rest, 7 }, seen.Distinct());
        Assert.Equal(ShipStates.SearchShipRoute, again.State);
    }

    /// <summary>
    /// Mod states by name (mods.md §14.2): two mods over the mission, each with a state of its own, in either load order. A
    /// ship saved in the resting mod's state under one order loads in that state under the other, saves to the same bytes
    /// and is driven on by the resting mod: the number is the name's, not the order's.
    /// </summary>
    [Fact]
    public void AModsStateLoadsInItUnderEitherLoadOrder()
    {
        var resting = SimulationSource.Of("test", typeof(RestingMission), typeof(NavyPieceLog));
        var marking = SimulationSource.Of("marking", typeof(MarkingMission));
        if (SeaAttack(Open(MatchKit.Available ? MatchKit.Catalog(resting, marking) : null)) is not var (run, ship, soldier, _)) return;
        var other = MatchKit.Catalog(marking, resting);
        Assert.False(other.Diagnostics.HasErrors, string.Join("\n", other.Diagnostics.Errors));
        Assert.NotEqual(RestingMission.Rest.Id, MarkingMission.Mark.Id);
        Assert.Equal("MarkingMission", run.Navy.Mission.GetType().Name);   // a later mod wraps the earlier one
        for (int i = 0; i < 4000 && ship.MilitaryState != MissionStates.BoardReturning; i++) run.Step();
        soldier.FightState.LeftFight = true;
        for (int i = 0; i < 4000 && ship.MilitaryState != RestingMission.Rest; i++) run.Step();
        Assert.Equal(RestingMission.Rest, ship.MilitaryState);
        var bytes = run.World.Save(run.World.CurrentClock);
        var world = World.Load(other, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Equal("RestingMission", world.System<NavySystem>().Mission.GetType().Name);   // the other order: resting on top
        var again = world.System<NavySystem>().ShipById(ship.Id)!;
        Assert.Equal(RestingMission.Rest, again.MilitaryState);
        Assert.Equal(run.World.System<NavySystem>().ShipById(ship.Id)!.MilitaryState, again.MilitaryState);
        var loaded = new Run(world, world.System<NavySystem>());
        for (int i = 0; i < 4000 && again.MilitaryActive; i++) loaded.Step();
        Assert.False(again.MilitaryActive);   // the resting mod ended its rest and the base sailed the ship back
    }

    // ExpeditionTests' set-up under a mod: a street from the castle to the home harbour, an idle ship anchored off it, the
    // route toward the free harbour assigned
    static (Run Run, Ship Ship, ShipRoute Route)? Expedition(params Type[] mod)
    {
        if (Open(mod) is not { } run) return null;
        var home = run.Navy.HarbourById(HomeHarbour)!;
        var planner = run.World.System<StreetPlannerSystem>()[0];
        planner.BuildStreet(CastleFlag, StreetType.Land);
        planner.ExtendTo(home.Cell);
        Assert.NotNull(run.World.System<StreetNetSystem>().BuildStreet(0, planner.TakePath(), StreetType.Land));
        var ship = AnchoredShip(run);
        var route = run.Navy.RouteById(Route)!;
        Assert.True(run.Navy.Expeditions.AssignNearestIdleShip(route, 0));
        return (run, ship, route);
    }

    [Heavy]
    [Fact]
    public void AnExpeditionLayerIsAskedAtEachStepAndAHeldShipSavesAndLoads()
    {
        if (Expedition(typeof(HoldingExpedition)) is not var (run, ship, route)) return;
        for (int t = 0; t < 12000 && ship.ExpeditionState != HoldingExpedition.Hold; t++) run.Step();
        Assert.Equal(HoldingExpedition.Hold, ship.ExpeditionState);
        Assert.Equal(1, run.Log.Arrivals);
        Assert.Equal(1, run.Log.Holds);
        // held in the mod's state: saved, loaded, saved again to the same bytes
        var bytes = run.World.Save(run.World.CurrentClock);
        var world = World.Load(run.World.Catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Equal(run.World.ComputeStateHash(), world.ComputeStateHash());
        Assert.True(world.Save(world.CurrentClock).AsSpan().SequenceEqual(bytes), "saved again, the bytes differ");
        var loaded = new Run(world, world.System<NavySystem>());
        var again = loaded.Navy.ShipById(ship.Id)!;
        Assert.Equal(HoldingExpedition.Hold, again.ExpeditionState);
        loaded.Log.Holds = 1;
        // the hold ends at the period's tick; then the order founds the colony through the mod's steps
        for (int t = 0; t < 100 && again.ExpeditionState != ExpeditionStates.WaitingForOrders; t++) loaded.Step();
        Assert.Equal(ExpeditionStates.WaitingForOrders, again.ExpeditionState);
        loaded.Navy.Expeditions.OrderPlayerExpeditionFoundColony(loaded.Navy.RouteById(Route)!, 0);
        loaded.Step(5);
        Assert.False(again.ExpeditionActive);
        Assert.Equal(1, loaded.Log.Foundings);
        Assert.Equal(1, loaded.Log.Placements);
        Assert.Equal(1, loaded.Log.Positions);
        Assert.Equal(0, loaded.Navy.HarbourById(FarHarbour)!.Owner);
    }

    [Heavy]
    [Fact]
    public void AnArrivalAnswerOfNoRoomTurnsTheExpeditionBack()
    {
        if (Expedition(typeof(HoldingExpedition)) is not var (run, ship, _)) return;
        run.Log.Arrival = ExpeditionArrival.NoPosition;
        var messages = new List<string>();
        for (int t = 0; t < 12000 && run.Log.Arrivals == 0; t++)
            messages.AddRange(run.StepWithEvents().OfType<MessagePosted>().Select(m => m.MessageKey));
        Assert.Equal(1, run.Log.Arrivals);
        Assert.Equal(ExpeditionStates.Return, ship.ExpeditionState);
        Assert.Contains("!No Valid Position for Building found!", messages);
        Assert.DoesNotContain("!Ship waiting for Orders", messages);
    }
}
