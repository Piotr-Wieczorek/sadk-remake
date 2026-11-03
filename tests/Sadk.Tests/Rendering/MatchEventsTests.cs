using Core.Game.Rendering;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The match's events on the main thread (<see cref="MatchEvents"/>): the records' events in order to the handlers of their
/// exact type, the whole record first, the tick of the record, and a handler that is disposed gets nothing more.
/// </summary>
public sealed class MatchEventsTests
{
    [Fact]
    public void TheRecordsEventsReachTheHandlersOfTheirTypeInOrder()
    {
        var events = new MatchEvents();
        var seen = new List<string>();
        using var records = events.OnRecord(r => seen.Add($"record {r.Tick}"));
        var messages = events.On<MessagePosted>(m => seen.Add($"{events.Tick} {m.MessageKey}"));
        using var ends = events.On<WorldBuildEnd>(_ => seen.Add($"{events.Tick} end"));
        events.Publish(new TickRecord(4, false, new SimEvent[]
        {
            new MessagePosted(0, "a", 4, MapPos.None), new WorldBuildEnd(), new MessagePosted(1, "b", 4, MapPos.None),
            new CommandResolved(0, "x", CommandResult.Ok),
        }, null, 0));
        messages.Dispose();
        events.Publish(new TickRecord(5, false, new SimEvent[] { new MessagePosted(0, "c", 4, MapPos.None) }, null, 0));
        Assert.Equal(new[] { "record 4", "4 a", "4 end", "4 b", "record 5" }, seen);
    }
}
