using Core.Game.Rendering;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The match's events on the main thread (<see cref="MatchEvents"/>): the records' events in order to the handlers of their
/// type, the record's consumers first in their order (<see cref="BaseRecordConsumers"/>), the tick of the record, a handler that
/// is disposed gets nothing more; a mod's consumer goes between two base ones, wraps one, replaces one or leaves it out; a
/// consumer that throws is left out and the others go on.
/// </summary>
public sealed class MatchEventsTests
{
    static TickRecord Record(int tick, params SimEvent[] events) => new(tick, false, events, null, 0);

    [Fact]
    public void TheRecordsEventsReachTheHandlersOfTheirTypeInOrder()
    {
        var events = new MatchEvents();
        var seen = new List<string>();
        using var records = events.OnRecord(r => seen.Add($"record {r.Tick}"));
        var messages = events.On<MessagePosted>(m => seen.Add($"{events.Tick} {m.MessageKey}"));
        using var ends = events.On<WorldBuildEnd>(_ => seen.Add($"{events.Tick} end"));
        events.Publish(Record(4, new MessagePosted(0, "a", 4, MapPos.None), new WorldBuildEnd(), new MessagePosted(1, "b", 4, MapPos.None),
            new CommandResolved(0, "x", CommandResult.Ok)));
        messages.Dispose();
        events.Publish(Record(5, new MessagePosted(0, "c", 4, MapPos.None)));
        Assert.Equal(new[] { "record 4", "4 a", "4 end", "4 b", "record 5" }, seen);
    }

    [Fact]
    public void TheConsumersRunInTheirOrderAndAModsGoesBetweenWrapsReplacesOrLeavesOne()
    {
        using var scope = new RegistrySet("match");
        var events = new MatchEvents(scope);
        var seen = new List<string>();
        // registered as the base game's parts register them: not in their order
        events.OnRecord(BaseRecordConsumers.Feeds, _ => seen.Add("feeds"), "core.game", BaseRecordConsumers.Order.Feeds);
        events.OnRecord(BaseRecordConsumers.Messages, _ => seen.Add("messages"), "core.game", BaseRecordConsumers.Order.Messages);
        events.OnRecord(BaseRecordConsumers.Build, _ => seen.Add("build"), "core.game", BaseRecordConsumers.Order.Build);
        events.OnRecord(BaseRecordConsumers.Quests, _ => seen.Add("quests"), "core.game", BaseRecordConsumers.Order.Quests);
        using var unnamed = events.OnRecord(_ => seen.Add("mod"));
        events.OnRecord("mymod.between", _ => seen.Add("between"), "mymod", after: BaseRecordConsumers.Messages);
        using var typed = events.On<MessagePosted>(_ => seen.Add("typed"));
        events.Publish(Record(1, new MessagePosted(0, "a", 4, MapPos.None)));
        Assert.Equal(new[] { "messages", "between", "quests", "feeds", "build", "mod", "typed" }, seen);

        seen.Clear();
        var wrap = scope.Wrap(MatchEvents.Records, BaseRecordConsumers.Feeds, below => r => { seen.Add("wrapped"); below(r); }, "mymod");
        var replaced = scope.Register(MatchEvents.Records, BaseRecordConsumers.Quests, _ => seen.Add("my quests"), "mymod", BaseRecordConsumers.Order.Quests);
        var dropped = scope.Register(MatchEvents.Records, BaseRecordConsumers.Build, _ => { }, "mymod", BaseRecordConsumers.Order.Build);
        events.Publish(Record(2, new MessagePosted(0, "b", 4, MapPos.None)));
        Assert.Equal(new[] { "messages", "between", "my quests", "wrapped", "feeds", "mod", "typed" }, seen);

        // the mod's registrations taken away: the base game's consumers as they were
        seen.Clear();
        wrap.Dispose();
        replaced.Dispose();
        dropped.Dispose();
        scope.RemoveOwner("mymod");
        events.Publish(Record(3));
        Assert.Equal(new[] { "messages", "quests", "feeds", "build", "mod" }, seen);
        Assert.Equal(3, events.Tick);
    }

    [Fact]
    public void AConsumerThatThrowsIsLeftOutAndTheOthersGoOn()
    {
        var log = new List<string>();
        var events = new MatchEvents { Log = log.Add };
        var seen = new List<string>();
        int calls = 0;
        events.OnRecord("a", _ => seen.Add("a"), "test", 100);
        events.OnRecord("b", _ => { calls++; throw new InvalidOperationException("broken"); }, "test", 200);
        events.OnRecord("c", _ => seen.Add("c"), "test", 300);
        events.Publish(Record(0));
        events.Publish(Record(1));
        Assert.Equal(new[] { "a", "c", "a", "c" }, seen);
        Assert.Equal(1, calls);
        Assert.Equal(new[] { "core.game.match: the record consumer b failed and was removed: InvalidOperationException: broken" }, log);
    }

    [Fact]
    public void TheFramesConsumersRunInTheirOrder()
    {
        var events = new MatchEvents();
        var seen = new List<string>();
        events.OnFrame(BaseRecordConsumers.Hud, _ => seen.Add("hud"), "core.game", BaseRecordConsumers.FrameOrder.Hud);
        events.OnFrame(BaseRecordConsumers.Answers, _ => seen.Add("answers"), "core.game", BaseRecordConsumers.FrameOrder.Answers);
        events.OnFrame(BaseRecordConsumers.MapChanges, _ => seen.Add("map"), "core.game", BaseRecordConsumers.FrameOrder.MapChanges);
        events.OnFrame("mymod.after", _ => seen.Add("mod"), "mymod");
        events.PublishFrame(default);
        Assert.Equal(new[] { "answers", "map", "hud", "mod" }, seen);
    }
}
