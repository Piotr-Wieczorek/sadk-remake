using Core.Game;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// A watching seat (<see cref="SimHostOptions.Watching"/>: a match without a local human, the free game's first row given to a
/// computer): the host sends the commands a watcher may send (<see cref="GameCommandAttribute.Watcher"/>: the game speed, a
/// cinematic's end, the debug commands) and drops every other, so nobody plays for the computer it shows.
/// </summary>
public sealed class WatchingSeatTests
{
    [Fact]
    public void AWatchingSeatSendsOnlyAWatchersCommands()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = new World(MatchKit.Catalog(), MatchKit.Setup(map, (i, s) => i < 2 ? s with { Kind = SlotKind.Computer } : s),
            new WorldInputs(MatchKit.Registry, map.Map));
        var woodcutter = MatchKit.Registry.Get(BaseKinds.Building, "woodCutter").Id;
        var watching = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = false, Watching = true });
        watching.Advance(0.5, 0.5);                                    // a host without a tick yet takes no command at all
        var place = watching.Submit(new PlaceBuilding(woodcutter, 10, 10));
        Assert.False(place.Queued);
        Assert.Contains("watches", place.ToString());
        var speed = watching.Submit(new SetGameSpeed(2));
        Assert.True(speed.Queued, speed.ToString());

        var commands = world.Catalog.Commands;
        Assert.Equal(["core.game.cinematicfinished", "core.game.debug.godmode", "core.game.debug.spawnsettlers", "core.game.speed"],
            commands.Types.Where(t => t.Watcher).Select(t => t.Id).Order(StringComparer.Ordinal).ToArray());
    }
}
