using Core.Game;
using Core.Game.AI;
using Core.Game.Navy;
using Core.Game.Net;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer player's expedition order (<c>Expedition::UpdateShipRoutes</c> S 005a02c0, ai-player.md §3.8) on
/// MP_6P_ship_ahoi, slot 0 played by a computer from the start: its harbour flag, placed in the first tick, reaches it
/// (<c>AIPlayers_NotifyHarborAdded</c> S 0053be50); with the expedition building's cost in its stock, its harbour's route towards
/// the free harbour across the water and an idle ship off its harbour, the next 211-tick round assigns the ship to the route.
/// </summary>
public sealed class AiExpeditionTests(ITestOutputHelper output)
{
    const string Map = "MP_6P_ship_ahoi";

    // player 0's harbour (36, 71) and its route to the free harbour (45, 55), as in ExpeditionTests
    static readonly EntityId HomeHarbour = new(155019), Route = new(175082);

    [Fact]
    public void AComputerPlayerSendsAnIdleShipTowardsAFreeHarbour()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Kind = SlotKind.Computer }
            : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);
        var world = MatchKit.Build(map, setup);
        void Step()
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        Step();
        var navy = world.System<NavySystem>();
        var ai = world.System<ComputerPlayerSystem>();
        var computer = ai.AiPlayers[0];
        Assert.True(computer.Active);
        Assert.True(computer.ExpansionEnabled);
        var home = navy.HarbourById(HomeHarbour)!;
        var route = navy.RouteById(Route)!;
        Assert.Equal(0, home.Owner);
        Assert.Equal(-1, navy.HarbourById(route.HarbourA == home.Id ? route.HarbourB : route.HarbourA)!.Owner);
        Assert.Contains(computer.Cells.All.SelectMany(c => c.Harbors), h => h.Flag == home.Flag);
        Assert.True(computer.Harbors.ContainsKey(home.Flag));
        var tribe = Ref<TribeDef>.To(world.System<PlayerTable>()[0].Tribe!);
        Assert.True(navy.Config.ExpeditionBuilding.TryGetValue(tribe, out var building));
        Assert.True(computer.StockHasAll(AiData.CostSet((BuildingDef)building!.Entry!.Definition!, 1)));

        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        Step();
        for (int t = 0; t < 300 && !(ship.Movement.LyingStill && !ship.Movement.MarkedTile.IsNone); t++) Step();
        Assert.False(ship.ExpeditionActive);
        int idle = world.Tick, assigned = -1;
        for (int t = 0; t < 2 * 211 && assigned < 0; t++)
        {
            Step();
            if (ship.ExpeditionActive) assigned = world.Tick;
        }
        output.WriteLine($"idle at tick {idle}, assigned at tick {assigned}");
        Assert.True(assigned > 0, "the computer player sent no expedition");
        Assert.Contains(ship.Id, route.Ships);
        Assert.Equal(route.Id, ship.Movement.Route);
        Assert.True(navy.HasActivePlayerExpedition(route, 0));
    }

    /// <summary>
    /// The inverse: the harbour flag destroyed (<c>Flag::UnlinkNavyObject</c> S 00669eb0 → <c>AIPlayers_NotifyHarborRemoved</c>
    /// S 0053be70 → <c>Player::RemoveHarbor</c> S 005837d0) takes the harbour off the computer player and its AI cell.
    /// </summary>
    [Fact]
    public void AComputerPlayerForgetsAHarbourWhoseFlagIsDestroyed()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(Map);
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Kind = SlotKind.Computer }
            : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);
        var world = MatchKit.Build(map, setup);
        world.BeginTick();
        world.UpdateSystems();
        world.TakeEvents();
        var home = world.System<NavySystem>().HarbourById(HomeHarbour)!;
        var computer = world.System<ComputerPlayerSystem>().AiPlayers[0];
        var flag = home.Flag;
        var aiHarbour = computer.Harbors[flag];
        var cell = aiHarbour.AiCell!;
        Assert.Contains(aiHarbour, cell.Harbors);
        world.System<StreetNetSystem>().RemoveFlag(flag);
        Assert.False(home.Flag.IsValid);
        Assert.False(computer.Harbors.ContainsKey(flag));
        Assert.DoesNotContain(aiHarbour, cell.Harbors);
        Assert.Null(aiHarbour.AiCell);
    }
}
