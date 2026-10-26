using Core.Game;
using Core.Game.Navy;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>NNavy::System::TransferShipsOfPlayer</c> S 005b44e0 (sadk-resurrected docs/sim/navy.md §3.2) on MP_6P_ship_ahoi.
/// </summary>
public sealed class NavyTransferTests
{
    [Fact]
    public void FinishedShipsAreRecreatedForTheNewOwnerAndUnfinishedOnesAreLost()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        world.TakeEvents();
        world.BeginTick();
        world.UpdateSystems();
        world.TakeEvents();
        var navy = world.System<NavySystem>();
        var players = world.System<PlayerTable>();
        var water = navy.Harbours.SelectMany(h => h.Exits).Select(e => e.Cell).Distinct().Take(4).ToArray();
        var a = navy.CreateShip(0, water[0]);
        var unfinished = navy.CreateShipAtPlacement(0, water[1], water[1]);
        var other = navy.CreateShip(1, water[2]);
        var b = navy.CreateShip(0, water[3]);
        Assert.False(unfinished.Finished);
        uint nameIndex = players[1].ShipNameIndex;
        world.TakeEvents();
        navy.TransferShipsOfPlayer(0, 1);
        var events = world.TakeEvents();
        // player 1's own ship keeps its place; a and b are re-created at the end, in vector order, on their cells, with new ids and
        // player 1's next name numbers; the unfinished ship is gone
        Assert.Equal(3, navy.Ships.Count);
        Assert.Same(other, navy.Ships[0]);
        Assert.All(navy.Ships, s => Assert.Equal(1, s.Owner));
        Assert.Equal(new[] { water[2], water[0], water[3] }, navy.Ships.Select(s => s.Cell));
        Assert.DoesNotContain(navy.Ships, s => s.Id == a.Id || s.Id == b.Id || s.Id == unfinished.Id);
        Assert.True(navy.Ships[1].Finished && navy.Ships[2].Finished);
        Assert.Equal(new[] { nameIndex, nameIndex + 1 }, new[] { navy.Ships[1].ShipNumber, navy.Ships[2].ShipNumber });
        Assert.Equal(3, events.OfType<EntityRemoved>().Count(e => e.Kind == EntityKind.Ship));
        Assert.Equal(2, events.OfType<EntityAdded>().Count(e => e.Kind == EntityKind.Ship));
        // the same player on both sides: nothing (the original never ends)
        navy.TransferShipsOfPlayer(1, 1);
        Assert.Equal(3, navy.Ships.Count);
    }
}
