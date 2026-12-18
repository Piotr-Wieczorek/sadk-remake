using Core.Game.Navy;
using NavalCombatFix;
using NavalCombatFix.Combat;
using NavalCombatFix.Invasion;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Session;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Mods.NavalCombatFix;

/// <summary>
/// navalcombatfix's scouting and naval invasion (<c>invasion.cpp</c>; src/Mods/NavalCombatFix/Simulation/Invasion) on
/// MP_6P_ship_ahoi (<see cref="InvasionScene"/>): an expedition turns back from a free harbour without room, the command's
/// checks, the invasion's states from the loading to the battle's three outcomes, and saves in the middle of it.
/// </summary>
public sealed class InvasionTests(ITestOutputHelper output)
{
    const string NoPosition = "!No Valid Position for Building found!";

    // ── Scouting ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AnExpeditionTurnsBackFromAFreeHarbourWithoutRoom()
    {
        if (InvasionScene.Open() is not { } scene) return;
        scene.EnemyLandAroundFar();
        Assert.False(scene.ColonyFitsAtFar);
        var ship = scene.ExpeditionArriving();
        // scout S 005b8ac0 state 4: the area explored, "no valid position", back (7)
        Assert.Equal(ExpeditionStates.Return, ship.ExpeditionState);
        Assert.Contains(NoPosition, scene.MessagesTo(0));
        Assert.DoesNotContain("!Ship waiting for Orders", scene.MessagesTo(0));
        Assert.False(scene.Map.HasUnexploredInRadius(scene.Far.Cell, 0, InvasionSystem.ScoutRadius));
    }

    [Fact]
    public void WithoutTheModTheExpeditionWaitsAtAFreeHarbourWithoutRoom()
    {
        if (InvasionScene.Open(mod: false) is not { } scene) return;
        scene.EnemyLandAroundFar();
        var ship = scene.ExpeditionArriving();
        Assert.Equal(ExpeditionStates.WaitingForOrders, ship.ExpeditionState);
        Assert.Contains("!Ship waiting for Orders", scene.MessagesTo(0));
    }

    [Fact]
    public void AnExpeditionWaitsAtAFreeHarbourWithRoom()
    {
        if (InvasionScene.Open() is not { } scene) return;
        Assert.True(scene.ColonyFitsAtFar);
        var ship = scene.ExpeditionArriving();
        Assert.Equal(ExpeditionStates.WaitingForOrders, ship.ExpeditionState);
        Assert.DoesNotContain(NoPosition, scene.MessagesTo(0));
    }

    // ── The command ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheCommandChecksEachReasonInTurn()
    {
        if (InvasionScene.Open() is not { } scene) return;
        var route = InvasionScene.RouteId;
        var view = scene.World.View<IInvasionQueries>()!;
        CommandResult Check(int player = 0)
        {
            var result = new PrepareInvasion(route.Value, player).Validate(new CommandContext(scene.World, player));
            // the button's view answers the same reason
            int code = view.InvasionBlockReason(route, player);
            Assert.Equal(result.Accepted ? "" : result.Reason, PrepareInvasion.Code((InvasionBlock)code));
            return result;
        }
        Assert.Equal("no-such-route", new PrepareInvasion(12345, 0).Validate(new CommandContext(scene.World, 0)).Reason);
        Assert.Equal(-1, view.InvasionBlockReason(new EntityId(12345), 0));
        // player 2 owns neither end; an index outside the slots has none
        Assert.Equal("no-neutral-harbour", Check(2).Reason);
        Assert.Equal("no-neutral-harbour", Check(-1).Reason);
        // player 0 has not explored the free harbour
        Assert.True(scene.Map.HasUnexploredInRadius(scene.Far.Cell, 0, InvasionSystem.ScoutRadius));
        Assert.Equal("not-scouted", Check().Reason);
        scene.Scout();
        // a colony fits there
        Assert.Equal("colony-fits", Check().Reason);
        scene.EnemyLandAroundFar();
        // no idle ship
        Assert.Equal("no-ship", Check().Reason);
        var ship = scene.AnchoredShip();
        Assert.True(Check().Accepted);
        // another player cannot prepare it for player 0 (the original mod takes the payload's player)
        Assert.Equal("not-the-sender", new PrepareInvasion(route.Value, 0).Validate(new CommandContext(scene.World, 1)).Reason);
        Assert.Equal(CommandResult.Ok, scene.Run(new PrepareInvasion(route.Value, 0)));
        Assert.True(ship.ExpeditionActive);
        Assert.Equal(InvasionStates.SailHome, ship.ExpeditionState);
        Assert.Equal(route, ship.Movement.Route);
        // the ship is on the route now
        Assert.Equal("no-ship", Check().Reason);
        // the free harbour taken by player 1: no neutral harbour any more
        scene.Map.AddTerritorySource(scene.Far.Cell, 4, 1, true);
        scene.Step();
        Assert.Equal(1, scene.Far.Owner);
        Assert.Equal("no-neutral-harbour", Check().Reason);
    }

    // ── The invasion ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AnInvasionLoadsBoardsLandsItsAttackersAndFoundsTheColonyWhenWon()
    {
        if (InvasionScene.Open() is not { } scene) return;
        scene.StreetFromCastle();
        var ship = scene.Prepared();
        int start = scene.World.Tick;
        // SailHome → Unload → Load (the game's gathering: the soldier and the guard house's goods) → Ready, at home
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Ready, 12000), $"state {ship.ExpeditionState}");
        output.WriteLine($"ready after {scene.World.Tick - start} ticks");
        Assert.Contains(InvasionMessages.Ready, scene.MessagesTo(0));
        Assert.Equal(scene.Home.Id, ship.Movement.TargetHarbour);
        Assert.Single(ship.ExpeditionUnits);
        var colonist = ship.ExpeditionUnits[0];
        int packages = ship.Packages.Count;
        Assert.True(packages > 0);
        // it waits: no fight, no change
        scene.Step(50);
        Assert.Equal(InvasionStates.Ready, ship.ExpeditionState);

        var (fight, soldier, target) = scene.Attack(ship);
        scene.Step();
        Assert.Equal(InvasionStates.Board, ship.ExpeditionState);
        // Board → Land: the attacker boards at home, the ship sails, only the attacker lands at the free harbour
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Battle, 4000), $"state {ship.ExpeditionState}");
        Assert.Equal(ShipStates.Expedition, ship.State);
        Assert.Equal(scene.Far.Id, ship.Movement.TargetHarbour);
        Assert.False(ShipCargo.IsAboard(soldier.Movement));
        Assert.Equal(scene.Far.Cell, soldier.Cell);
        Assert.Contains(colonist, ship.Settlers);
        Assert.Equal(packages, ship.Packages.Count);
        // it waits while the attacker fights (and gets off the ship)
        scene.Step(20);
        Assert.Equal(InvasionStates.Battle, ship.ExpeditionState);

        // won: the target is gone (counts as taken); the attacker leaves the fight and boards again
        scene.Village.RemoveBuilding(target, false);
        soldier.FightState.LeftFight = true;
        Assert.True(scene.StepUntil(() => !ship.ExpeditionActive, 2000), $"state {ship.ExpeditionState}");
        Assert.Contains(InvasionMessages.Won, scene.MessagesTo(0));
        // the takeover's founding: the guard house near the free harbour, which is player 0's now, the colonist its garrison
        var colony = scene.Village.Buildings.Single(b => b.Owner == 0 && b.Definition.Military.TerritoryRange > 0
            && HexGrid.Distance(b.Cell, scene.Far.Cell) < 9);
        Assert.Equal(0, scene.Far.Owner);
        Assert.Contains(colonist, colony.Military.Garrison);
        Assert.Empty(ship.Packages);
        // player 1 lost the land the colony took
        Assert.Contains("!Lost Territory.", scene.MessagesTo(1));
        // the ship takes the attacker home in its military mission and unloads him there
        Assert.Equal(ShipStates.MilitaryMission, ship.State);
        Assert.True(scene.StepUntil(() => !ship.MilitaryActive, 4000), $"mission state {ship.MilitaryState}");
        Assert.Equal(scene.Home.Cell, soldier.Cell);
        Assert.Empty(scene.Invasion.WaitStarts);
    }

    [Fact]
    public void NobodyComingTheShipWaitsForTheNextAttack()
    {
        if (InvasionScene.Open(true, (NavalSettings.PickupTimeout, "30")) is not { } scene) return;
        var ship = scene.ReadyWithoutCargo();
        var target = scene.Village.Buildings.First(b => b.Owner == 1 && b.Definition.Depot);
        var fight = scene.Military.AttackDispatch.StartAttack(0, target, 1f);
        scene.Navy.LinkMilitaryFight(fight, ship);
        scene.Step();
        Assert.Equal(InvasionStates.Board, ship.ExpeditionState);
        // nobody linked: the wait ends at once (all aboard), the mission ends, the ship stays at home on its route
        scene.Step(5);
        Assert.Equal(InvasionStates.Ready, ship.ExpeditionState);
        Assert.False(ship.MilitaryActive);
        Assert.Equal(InvasionScene.RouteId, ship.Movement.Route);
        Assert.Equal(scene.Home.Id, ship.Movement.TargetHarbour);
        scene.Step(100);
        Assert.True(ship.ExpeditionActive);
        Assert.Equal(InvasionStates.Ready, ship.ExpeditionState);
        Assert.Empty(scene.Invasion.WaitStarts);
    }

    [Fact]
    public void ALostInvasionSailsHomeAndUnloads()
    {
        if (InvasionScene.Open() is not { } scene) return;
        var ship = scene.ReadyWithoutCargo();
        var (fight, soldier, _) = scene.Attack(ship);
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Battle, 4000), $"state {ship.ExpeditionState}");
        // the fight goes on (phase Fighting) and the attacker left it: lost
        Assert.True(scene.StepUntil(() => scene.Military.FightController.PhaseOf(fight) == FightPhase.Fighting, 2000));
        soldier.FightState.LeftFight = true;
        scene.Step();
        Assert.Contains(InvasionMessages.Lost, scene.MessagesTo(0));
        Assert.False(ship.MilitaryActive);
        // the game's return: home, unload, the expedition over, the ship back on its route
        Assert.True(scene.StepUntil(() => !ship.ExpeditionActive, 4000), $"state {ship.ExpeditionState}");
        output.WriteLine($"ship at {ship.Movement.Cell}, home exit {scene.Home.Exits[0].Cell}, route {ship.Movement.Route}, state {ship.State}");
        Assert.True(HexGrid.Distance(ship.Movement.Cell, scene.Home.Cell) < HexGrid.Distance(ship.Movement.Cell, scene.Far.Cell));
        Assert.Empty(ship.Settlers);
        Assert.NotEqual(ShipStates.SinkScheduled, ship.State);
    }

    [Fact]
    public void ALostInvasionSinksItsShipWithShipLostOnDefeat()
    {
        if (InvasionScene.Open(true, (NavalSettings.ShipLostOnDefeat, "true")) is not { } scene) return;
        var ship = scene.ReadyWithoutCargo();
        var (fight, soldier, _) = scene.Attack(ship);
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Battle, 4000), $"state {ship.ExpeditionState}");
        Assert.True(scene.StepUntil(() => scene.Military.FightController.PhaseOf(fight) == FightPhase.Fighting, 2000));
        soldier.FightState.LeftFight = true;
        scene.Step();
        Assert.Contains(InvasionMessages.LostSunk, scene.MessagesTo(0));
        Assert.False(ship.ExpeditionActive);
        // the sinking ship keeps its mission until it is gone
        Assert.True(ship.MilitaryActive);
        Assert.True(ship.State is ShipStates.SinkScheduled or ShipStates.Sinking or ShipStates.Sunk, $"ship state {ship.State}");
    }

    [Fact]
    public void ACancelledInvasionSailsHome()
    {
        if (InvasionScene.Open(true, (NavalSettings.ShipLostOnDefeat, "true")) is not { } scene) return;
        var ship = scene.ReadyWithoutCargo();
        var (fight, soldier, _) = scene.Attack(ship);
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Battle, 4000), $"state {ship.ExpeditionState}");
        // the attack called off (Military_RequestCancel S 00570900): the ending flag, the target not the attacker's
        scene.Military.FightController.RequestCancel(fight);
        soldier.FightState.LeftFight = true;
        scene.Step();
        Assert.Contains(InvasionMessages.Cancelled, scene.MessagesTo(0));
        Assert.DoesNotContain(InvasionMessages.LostSunk, scene.MessagesTo(0));
        Assert.True(scene.StepUntil(() => !ship.ExpeditionActive, 4000), $"state {ship.ExpeditionState}");
        Assert.True(HexGrid.Distance(ship.Movement.Cell, scene.Home.Cell) < HexGrid.Distance(ship.Movement.Cell, scene.Far.Cell));
    }

    [Fact]
    public void WithoutTheGarrisonRuleAWonInvasionWithoutRoomReturns()
    {
        if (InvasionScene.Open(true, (NavalSettings.HarborMustHaveGarrison, "false")) is not { } scene) return;
        var ship = scene.ReadyWithoutCargo();
        var (_, soldier, target) = scene.Attack(ship);
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Battle, 4000), $"state {ship.ExpeditionState}");
        // the attacker gets off the ship
        scene.Step(20);
        scene.Village.RemoveBuilding(target, false);
        soldier.FightState.LeftFight = true;
        // won, but the game's founding finds no room: "no valid position", back home, unloaded, the mission ended
        Assert.True(scene.StepUntil(() => !ship.ExpeditionActive, 6000), $"state {ship.ExpeditionState}");
        Assert.Contains(NoPosition, scene.MessagesTo(0));
        Assert.DoesNotContain(InvasionMessages.Won, scene.MessagesTo(0));
        Assert.Equal(-1, scene.Far.Owner);
        Assert.False(ship.MilitaryActive);
        Assert.True(HexGrid.Distance(ship.Movement.Cell, scene.Home.Cell) < HexGrid.Distance(ship.Movement.Cell, scene.Far.Cell));
        // the mission ended after the unloading (Military::Finish S 005ba190): the attacker is no longer the mission's, and the
        // ship sets him ashore at its anchorage, as any ship without a service
        Assert.False(soldier.Ship.IsValid);
        Assert.True(scene.StepUntil(() => !ShipCargo.IsAboard(soldier.Movement), 2000));
        output.WriteLine($"attacker ashore at {soldier.Cell}, tick {scene.World.Tick}");
        Assert.Equal(scene.Map.ContinentAt(scene.Home.Cell), scene.Map.ContinentAt(soldier.Cell));
    }

    // ── The two halves together ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A real attack takes the invasion ship: player 0 (a god, so its guard house stands and fills at once) attacks player 1's
    /// castle across the water through the game's dispatch (<see cref="Core.Game.Military.AttackDispatch.StartAttack"/>), with
    /// no link or soldier made by hand. The guard house by the home harbour counts and sends its soldiers over the combat half's
    /// own link (<c>combat.cpp</c> <c>own_sea_link</c>: the free harbour without room is a landing), whose <c>route_ship</c> is the
    /// loaded invasion ship waiting at home (<see cref="OwnShipKind.Invasion"/>); <c>send_by_sea</c> links the fight to it, which
    /// starts its boarding; the attackers walk to the ship, board, and land at the free harbour, while the colonist and the
    /// goods stay aboard.
    /// </summary>
    [Fact]
    public void ARealAttackAcrossTheWaterTakesTheInvasionShip()
    {
        if (InvasionScene.WithGods(new[] { 0 }) is not { } scene) return;
        scene.StreetFromCastle();
        var ship = scene.Prepared();
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Ready, 12000), $"state {ship.ExpeditionState}");
        var colonist = Assert.Single(ship.ExpeditionUnits);
        int packages = ship.Packages.Count;
        Assert.True(packages > 0);
        var guardHouse = scene.GuardHouseByHome();
        var target = scene.Village.Buildings.First(b => b.Owner == 1 && b.Definition.Depot);
        Assert.Equal(InvasionStates.Ready, ship.ExpeditionState);
        Assert.False(ship.MilitaryActive);

        // the link the dispatch will count and send by: the invasion ship over the route, home → the free harbour
        var dispatch = scene.Military.AttackDispatch;
        var own = Assert.IsType<OwnSeaLinkPair>(scene.Military.SeaLink.FindSeaLink(dispatch.SeaContext(true), guardHouse, target));
        output.WriteLine($"guard house at {guardHouse.Cell}, target {target.Cell}, link distance {own.Distance}");
        Assert.Equal((OwnShipKind.Invasion, ship.Id, scene.Home.Id, scene.Far.Id, InvasionScene.RouteId),
            (own.Kind, own.Ship.Id, own.Home.Id, own.Landing.Id, own.Route.Id));

        var fight = dispatch.StartAttack(0, target, 1f);
        var attackers = fight.Sides[0].Soldiers.Select(id => scene.Military.SoldierById(id)!).ToArray();
        output.WriteLine($"{attackers.Length} attackers sent");
        Assert.NotEmpty(attackers);
        Assert.All(attackers, s => Assert.Equal(guardHouse.Id, s.Building));
        Assert.All(attackers, s => Assert.Equal(ship.Id, s.Ship));
        Assert.Equal(attackers.Select(s => s.Id).Order(), ship.MilitarySoldiers.Order());
        Assert.Equal(fight.Id, ship.MilitaryFight);
        Assert.True(ship.MilitaryActive);
        scene.Step();
        Assert.Equal(InvasionStates.Board, ship.ExpeditionState);

        // Board: the attackers walk to the ship at home and board; all aboard, it sails (Land)
        int start = scene.World.Tick;
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Land, 4000), $"state {ship.ExpeditionState}");
        output.WriteLine($"all aboard after {scene.World.Tick - start} ticks");
        Assert.All(attackers, s => Assert.True(ShipCargo.IsAboard(s.Movement)));
        Assert.Equal(scene.Far.Id, ship.Movement.TargetHarbour);
        // Land → Battle: only the attackers get off at the free harbour
        Assert.True(scene.StepUntil(() => ship.ExpeditionState == InvasionStates.Battle, 4000), $"state {ship.ExpeditionState}");
        Assert.All(attackers, s =>
        {
            Assert.False(ShipCargo.IsAboard(s.Movement));
            Assert.Equal(scene.Far.Cell, s.Cell);
        });
        Assert.Contains(colonist, ship.Settlers);
        Assert.Equal(packages, ship.Packages.Count);
        Assert.Equal(-1, scene.Far.Owner);
    }

    // ── Saves ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void SavesInTheMiddleOfAnInvasionLoadAndRunOn()
    {
        if (InvasionScene.Open() is not { } scene) return;
        var ship = scene.ReadyWithoutCargo();
        SaveLoadAndCompare(scene, 60);
        var (_, soldier, _) = scene.Attack(ship);
        // the soldier walks away first: the ship waits for him to board (a saved wait)
        scene.Step();
        Assert.Equal(InvasionStates.Board, ship.ExpeditionState);
        soldier.FightState.LeftFight = true;
        scene.Step(3);
        Assert.Equal(InvasionStates.Board, ship.ExpeditionState);
        Assert.True(scene.Invasion.WaitStarts.ContainsKey(ship.Id));
        SaveLoadAndCompare(scene, 60);
    }

    void SaveLoadAndCompare(InvasionScene scene, int ticks)
    {
        var world = scene.World;
        var bytes = world.Save(world.CurrentClock);
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.True(loaded.Save(loaded.CurrentClock).AsSpan().SequenceEqual(bytes), "saved again, the bytes differ");
        var other = InvasionScene.Of(loaded);
        for (int i = 0; i < ticks; i++)
        {
            scene.Step();
            other.Step();
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        output.WriteLine($"tick {world.Tick}: loaded and ran {ticks} ticks in step");
    }
}
