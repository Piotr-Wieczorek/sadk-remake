using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Village;
using NavalCombatFix;
using NavalCombatFix.Invasion;
using Sadk.Engine.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Mods.NavalCombatFix;

/// <summary>
/// navalcombatfix's harbour takeover (<c>takeover.cpp</c>, <c>harborMustHaveGarrison</c>) on MP_6P_ship_ahoi
/// (<see cref="InvasionScene"/>): the free harbour (45, 55) made player 1's by a territory source of radius 4 on it (its flag
/// placed for player 1), and an expedition of player 0 arriving there.
/// </summary>
public sealed class TakeoverTests(ITestOutputHelper output)
{
    const string Captured = "!Harbor is already captured!", Waiting = "!Ship waiting for Orders";

    static InvasionScene? EnemyHarbour(params (string Name, string Value)[] settings)
    {
        if (InvasionScene.Open(true, settings) is not { } scene) return null;
        scene.Map.AddTerritorySource(scene.Far.Cell, 4, 1, true);
        scene.Step();
        Assert.Equal(1, scene.Far.Owner);
        Assert.NotNull(scene.Net.FindFlagAt(1, scene.Far.Cell));
        return scene;
    }

    // player 1's castle 5 cells west of the harbour (a finished military building whose range reaches it) with its land
    static Building Castle(InvasionScene scene)
    {
        var type = scene.Village.Buildings.First(b => b.Owner == 1 && b.Definition.Depot).Type!;
        var cell = scene.Far.Cell;
        for (int i = 0; i < 5; i++) cell = HexGrid.Step(cell, 3);
        var castle = scene.Village.PlaceBuilding(scene.Players[1], type, cell);
        scene.Map.AddTerritorySource(cell, 9, 1, true);
        scene.Step();
        Assert.True(castle.Finished);
        return castle;
    }

    // a street of player 1 from the harbour's flag to the castle's
    static void StreetToCastle(InvasionScene scene, Building castle)
    {
        var planner = scene.World.System<StreetPlannerSystem>()[1];
        planner.BuildStreet(scene.Far.Cell, StreetType.Land);
        planner.ExtendTo(scene.Net.FlagById(castle.EntranceFlag)!.Cell);
        Assert.NotNull(scene.Net.BuildStreet(1, planner.TakePath(), StreetType.Land));
        scene.Step();
    }

    static Building? ColonyOf(InvasionScene scene) =>
        scene.Village.Buildings.SingleOrDefault(b => b.Owner == 0 && b.Definition.Military.TerritoryRange > 0
            && HexGrid.Distance(b.Cell, scene.Far.Cell) < 9);

    [Fact]
    public void AnUnguardedEnemyHarbourIsTakenOver()
    {
        if (EnemyHarbour() is not { } scene) return;
        var ship = scene.ExpeditionArriving();
        // the arrival: waiting for orders, where the game says "captured"
        Assert.Equal(ExpeditionStates.WaitingForOrders, ship.ExpeditionState);
        Assert.Contains(Waiting, scene.MessagesTo(0));
        Assert.DoesNotContain(Captured, scene.MessagesTo(0));
        scene.Step(50);
        Assert.Equal(ExpeditionStates.WaitingForOrders, ship.ExpeditionState);
        // found colony: the colony takes the land it needs, the harbour becomes player 0's
        scene.Navy.Expeditions.OrderPlayerExpeditionFoundColony(scene.Route, 0);
        Assert.True(scene.StepUntil(() => !ship.ExpeditionActive, 50));
        var colony = ColonyOf(scene);
        Assert.NotNull(colony);
        output.WriteLine($"colony at {colony!.Cell}");
        Assert.Equal(0, scene.Map.TerritoryAt(colony.Cell));
        Assert.Equal(0, scene.Far.Owner);
        Assert.Null(scene.Net.FindFlagAt(1, scene.Far.Cell));
        Assert.NotNull(scene.Net.FindFlagAt(0, scene.Far.Cell));
        // the street from the harbour to the colony's flag
        Assert.Contains(scene.Net.FlagById(colony.EntranceFlag)!.Links, l => l.Other.Cell == scene.Far.Cell);
        Assert.Contains("!Lost Territory.", scene.MessagesTo(1));
        Assert.DoesNotContain(InvasionMessages.HeadquartersLost, scene.MessagesTo(1));
        // the ship serves the route now
        Assert.Equal(InvasionScene.RouteId, ship.Movement.Route);
    }

    [Fact]
    public void EnemyTerritoryBuildingsInTheColonysWayAreDestroyed()
    {
        if (EnemyHarbour() is not { } scene) return;
        // guard house sites of player 1 around the harbour: every position the colony could take is within 4 cells of one
        // (the one at (41, 55) a castle: a headquarters, in the way of the position the takeover finds)
        var gh = scene.Navy.Expeditions.ExpeditionBuilding(1)!;
        var castle = scene.Village.Buildings.First(b => b.Owner == 1 && b.Definition.Depot).Type!;
        var sites = new[] { new MapPos(41, 55), new MapPos(44, 52), new MapPos(43, 56), new MapPos(47, 56) }
            .Select(c => scene.Village.PlaceBuilding(scene.Players[1], c == new MapPos(41, 55) ? castle : gh, c)).ToList();
        scene.Step();
        var ship = scene.ExpeditionArriving();
        Assert.Equal(ExpeditionStates.WaitingForOrders, ship.ExpeditionState);
        scene.Navy.Expeditions.OrderPlayerExpeditionFoundColony(scene.Route, 0);
        Assert.True(scene.StepUntil(() => !ship.ExpeditionActive, 50));
        var colony = ColonyOf(scene);
        Assert.NotNull(colony);
        var gone = sites.Where(b => scene.Village.ById(b.Id) is null).ToList();
        output.WriteLine($"colony at {colony!.Cell}; destroyed {string.Join(" ", gone.Select(b => b.Cell))}");
        // the blockers, player 1's sites within 4 cells of the colony, are gone (others may follow by the game's territory
        // rules: a site on land its owner lost burns)
        var blockers = sites.Where(b => HexGrid.Distance(b.Cell, colony.Cell) <= 4).ToList();
        Assert.NotEmpty(blockers);
        Assert.All(blockers, b => Assert.Null(scene.Village.ById(b.Id)));
        // the razed headquarters' owner is told why, at the building (the territory messages' kind)
        Assert.Contains(sites[0], blockers);
        Assert.Contains(scene.Messages, m => m.Player == 1 && m.MessageKey == InvasionMessages.HeadquartersLost && m.Cell == sites[0].Cell
            && m.Type == 1);
        Assert.Contains("!Lost Territory.", scene.MessagesTo(1));
        Assert.Equal(0, scene.Far.Owner);
    }

    [Fact]
    public void AGuardedEnemyHarbourIsNotTaken()
    {
        if (EnemyHarbour() is not { } scene) return;
        StreetToCastle(scene, Castle(scene));
        var ship = scene.ExpeditionArriving();
        Assert.Equal(ExpeditionStates.Return, ship.ExpeditionState);
        Assert.Contains(Captured, scene.MessagesTo(0));
        Assert.Equal(1, scene.Far.Owner);
    }

    [Fact]
    public void AHarbourGuardedWhileTheExpeditionWaitsTurnsItBack()
    {
        if (EnemyHarbour() is not { } scene) return;
        // the castle stands, but no street joins it to the harbour yet: unguarded
        var castle = Castle(scene);
        var ship = scene.ExpeditionArriving();
        Assert.Equal(ExpeditionStates.WaitingForOrders, ship.ExpeditionState);
        // the street joins them (one tick): guarded, the game's "captured" path
        StreetToCastle(scene, castle);
        Assert.Equal(ExpeditionStates.Return, ship.ExpeditionState);
        Assert.Contains(Captured, scene.MessagesTo(0));
    }

    [Fact]
    public void WithoutTheGarrisonRuleAnEnemyHarbourIsCaptured()
    {
        if (EnemyHarbour((NavalSettings.HarborMustHaveGarrison, "false")) is not { } scene) return;
        var ship = scene.ExpeditionArriving();
        Assert.Equal(ExpeditionStates.Return, ship.ExpeditionState);
        Assert.Contains(Captured, scene.MessagesTo(0));
        Assert.DoesNotContain(Waiting, scene.MessagesTo(0));
    }
}
