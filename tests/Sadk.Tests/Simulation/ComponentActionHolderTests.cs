using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A component's command naming its holder (<see cref="ComponentAction"/> version 2, docs/remake/mod-api.md §5.6): the kind and
/// the id of the holder, so a button of a player's or of the world's panel acts on that holder; the command of version 1 (an
/// entity's id alone) reads as before. Written to a command log and read back, replayed to the live run's checksums, and
/// checked against the holder: a player's and the world's component take their actions, an entity's under its own kind too,
/// under another kind it is refused.
/// </summary>
public sealed class ComponentActionHolderTests
{
    /// <summary>
    /// A command log of version 11 written before the command's version rose: one <c>core.game.componentaction</c> of
    /// version 1, <c>new ComponentAction(42, "brewery.yeast", 1)</c> at tick 3 from player 0 (setup: players 0 and 1).
    /// </summary>
    const string VersionOneLog =
        "5341444B434C4F470B0096010102720000000005E0AC3254020200020000040000000000000800010001000A3C696E76616C69643E00010201000A3C696E76616C69643E0001" +
        "0401000A3C696E76616C69643E00010601000A3C696E76616C69643E00010801000A3C696E76616C69643E00010A01000A3C696E76616C69643E00010C01000A3C696E76616C" +
        "69643E00010E01000A3C696E76616C69643E00000000010000000000011A636F72652E67616D652E636F6D706F6E656E74616374696F6E0224456E746974793A6936342C436F" +
        "6D706F6E656E743A7374722C416374696F6E3A69333201060000001A2A000000000000000E627265776572792E79656173740100000000";

    static SimulationSource Counters => SimulationSource.Of("test", typeof(PlayerCounterType), typeof(WorldCounterType));

    static World Small() => new(SimKit.Catalog(SimKit.CoreGame, Counters), new MatchSetup { Players = new[] { 0, 1 } });

    static void Tick(World w, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            w.BeginTick();
            w.UpdateSystems();
        }
    }

    [Fact]
    public void TheCommandNamesItsHolderAndTheOldOneReadsAsAnEntitysCommand()
    {
        var a = ComponentAction.Of(ComponentHolder.Player(1), PlayerCounterType.Name, 1);
        Assert.Equal(new ComponentAction(1, PlayerCounterType.Name, 1, ComponentHolder.PlayerKind), a);
        Assert.Equal(ComponentHolder.Player(1), a.Holder);
        Assert.Equal(ComponentHolder.World, ComponentAction.Of(ComponentHolder.World, WorldCounterType.Name, 1).Holder);
        // the old form: an entity's id, its kind read from the world
        Assert.Equal("", new ComponentAction(42, "brewery.yeast", 1).Kind);

        var catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);
        var log = new CommandLog(new MatchSetup { Players = new[] { 0, 1 } });
        log.Commands.Add(new LoggedCommand(3, CommandPhase.BetweenTicks, 0, a));
        log.Commands.Add(new LoggedCommand(4, CommandPhase.BetweenTicks, 1, ComponentAction.Of(ComponentHolder.World, WorldCounterType.Name, 1)));
        log.Commands.Add(new LoggedCommand(5, CommandPhase.BetweenTicks, 0, new ComponentAction(42, "brewery.yeast", 1)));
        var stream = new MemoryStream();
        log.Write(stream, catalog.Commands);
        var read = CommandLog.Read(stream.ToArray(), catalog.Commands);
        Assert.Equal(log.Commands, read.Commands);

        // a log written by the command's first version: its entity's command, without a kind
        var old = CommandLog.Read(global::System.Convert.FromHexString(VersionOneLog), catalog.Commands);
        var only = Assert.Single(old.Commands);
        Assert.Equal(new LoggedCommand(3, CommandPhase.BetweenTicks, 0, new ComponentAction(42, "brewery.yeast", 1)), only);
        Assert.Equal("", ((ComponentAction)only.Command).Kind);
    }

    [Fact]
    public void APlayersAndTheWorldsComponentTakeTheirActionsAndAWrongHolderIsRefused()
    {
        var w = Small();
        w.TakeEvents();
        // a world without a map announces no players: the player's counter attached by an operation
        w.Components.Attach(ComponentHolder.Player(1), PlayerCounterType.Name);
        w.Components.Attach(ComponentHolder.World, WorldCounterType.Name);
        Tick(w, 5);
        var player = (CounterState)w.Components.Of(ComponentHolder.Player(1))!.Get(PlayerCounterType.Name)!.State;
        var world = (CounterState)w.Components.OfWorld!.Get(WorldCounterType.Name)!.State;
        Assert.Equal(5, player.Count);
        Assert.Equal(10, world.Count);

        Assert.True(w.Execute(ComponentAction.Of(ComponentHolder.Player(1), PlayerCounterType.Name, 1), 1).Accepted);
        Assert.Equal(0, player.Count);
        Assert.True(w.Execute(ComponentAction.Of(ComponentHolder.World, WorldCounterType.Name, 1), 0).Accepted);
        Assert.Equal(0, world.Count);
        // the type's own check: an action it does not know
        Assert.Equal("component-action", w.Execute(ComponentAction.Of(ComponentHolder.Player(1), PlayerCounterType.Name, 2), 1).Reason);
        // a holder without the component, a player that is none, a component of another holder's kind, an entity that is none
        Assert.Equal("no-such-component", w.Execute(ComponentAction.Of(ComponentHolder.World, PlayerCounterType.Name, 1), 0).Reason);
        Assert.Equal("no-such-component", w.Execute(ComponentAction.Of(ComponentHolder.Player(7), PlayerCounterType.Name, 1), 0).Reason);
        Assert.Equal("no-such-component", w.Execute(new ComponentAction(1, PlayerCounterType.Name, 1, "flag"), 0).Reason);
        Assert.Equal("no-such-component", w.Execute(new ComponentAction(1, PlayerCounterType.Name, 1), 0).Reason);
    }

    [Fact]
    public void AnEntitysComponentTakesItsActionUnderItsOwnKindAndIsRefusedUnderAnother()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, catalog: MatchKit.Catalog(SimulationSource.Of("comptest", typeof(CounterType))));
        var flag = world.System<Core.Game.Net.StreetNetSystem>().Flags.OrderBy(f => f.Id.Value).First();
        var counter = world.Components.Attach(flag.Id, CounterType.Name)!;
        ((CounterState)counter.State).Count = 9;
        Assert.Equal("flag", counter.Holder.Kind);
        Assert.Equal("no-such-component", world.Execute(new ComponentAction(flag.Id.Value, CounterType.Name, 1, "building"), flag.Owner).Reason);
        Assert.Equal(9, ((CounterState)counter.State).Count);
        Assert.True(world.Execute(ComponentAction.Of(counter.Holder, CounterType.Name, 1), flag.Owner).Accepted);
        Assert.Equal(0, ((CounterState)counter.State).Count);
        ((CounterState)counter.State).Count = 4;
        // the first version's command, by the entity's id alone
        Assert.True(world.Execute(new ComponentAction(flag.Id.Value, CounterType.Name, 1), flag.Owner).Accepted);
        Assert.Equal(0, ((CounterState)counter.State).Count);
    }

    [Fact]
    public void ASessionWithThePlayersAndTheWorldsActionsReplaysToItsChecksums()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = MatchKit.Catalog(Counters);
        var setup = MatchKit.WithoutComputers(map);
        // the map's players get the player's counter by its kind, the world its own
        var world = new World(catalog, setup, new WorldInputs(MatchKit.Registry, map.Map));
        var host = MatchKit.Host(world);
        for (int f = 0; f < 160; f++)
        {
            if (f == 40) Assert.True(host.Submit(ComponentAction.Of(ComponentHolder.Player(0), PlayerCounterType.Name, 1)).Queued);
            if (f == 100) Assert.True(host.Submit(ComponentAction.Of(ComponentHolder.World, WorldCounterType.Name, 1)).Queued);
            host.Step();
        }
        host.FinishLog();
        var player = (CounterState)world.Components.Of(ComponentHolder.Player(0))!.Get(PlayerCounterType.Name)!.State;
        var other = (CounterState)world.Components.Of(ComponentHolder.Player(1))!.Get(PlayerCounterType.Name)!.State;
        // the action reset player 0's counter, not player 1's
        Assert.True(player.Count < other.Count, $"{player.Count} {other.Count}");
        var stream = new MemoryStream();
        host.Log.Write(stream, catalog.Commands);
        var log = CommandLog.Read(stream.ToArray(), catalog.Commands);
        Assert.Equal(host.Log.Commands, log.Commands);
        Assert.Contains(log.Commands, c => c.Command is ComponentAction { Kind: ComponentHolder.WorldKind });
        Assert.Contains(log.Commands, c => c.Command is ComponentAction { Kind: ComponentHolder.PlayerKind, Entity: 0 });
        var result = Replay.Run(catalog, log, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, map.Map));
        Assert.True(result.Matches && result.Proven, string.Join("; ", result.Mismatches));
        Assert.Equal(host.Log.EndStateHash, result.EndStateHash);
    }
}
