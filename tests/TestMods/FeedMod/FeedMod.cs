using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Sadk.Engine.Mods;
using Sadk.Session;

namespace FeedMod;

/// <summary>
/// A client mod among the base game's feeds (docs/remake/mod-api.md §5.5): its match part puts a record consumer of its own
/// between the buildings' feed and the streets' (<see cref="Between"/>, <c>after: BaseFeeds.Buildings</c>), and its match service
/// wraps the building layer's source (<see cref="Wrapped"/>, over <see cref="IBuildingSource"/>): every building call the layer
/// gets passes through it. What both see is written into <see cref="Calls"/>. The mod keeps no handle: its registrations go
/// with it.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    /// <summary>The match part.</summary>
    public const string Part = "feedmod.marks";

    /// <summary>The record consumer between the buildings' and the streets' feeds.</summary>
    public const string Between = "feedmod.between";

    /// <summary>The match service over the building source.</summary>
    public const string Wrapped = "feedmod.buildings";

    /// <summary>
    /// What the consumer and the wrapped source saw, in order.
    /// </summary>
    public static List<string> Calls { get; } = new();

    public void OnLoad(ModContext ctx)
    {
        string id = ctx.Id;
        ctx.Register(MatchParts.Registry, Part, c => Install(c.Events, id));
        ctx.Register(MatchServices.Registry, Wrapped,
            ScopeService<MatchContext>.Of<IBuildingSource>((_, below) => below is null ? null : new Counted(below)));
    }

    /// <summary>
    /// The part's work in a match: the consumer right after the buildings' feed. Disposing the result takes it away.
    /// </summary>
    public static IDisposable Install(MatchEvents events, string owner) =>
        events.OnRecord(Between, r => Calls.Add($"between {r.Tick}"), owner, after: BaseFeeds.Buildings);

    // the building source the layer takes, over the base game's: each building call is written, then handed on
    sealed class Counted(IBuildingSource below) : IBuildingSource
    {
        public IDisposable Connect(IBuildingSink sink)
        {
            Calls.Add("connect");
            return below.Connect(new Sink(sink));
        }
    }

    sealed class Sink(IBuildingSink below) : IBuildingSink
    {
        public bool Add(BuildingSpawn spawn)
        {
            Calls.Add($"add {spawn.Id}");
            return below.Add(spawn);
        }

        public bool AddRemains(RemainsSpawn spawn)
        {
            Calls.Add($"ruin {spawn.Id}");
            return below.AddRemains(spawn);
        }

        public bool Update(long id, BuildingState state)
        {
            Calls.Add($"update {id}");
            return below.Update(id, state);
        }

        public bool Remove(long id, BuildingExit exit)
        {
            Calls.Add($"remove {id}");
            return below.Remove(id, exit);
        }

        public bool Door(long id) => below.Door(id);

        public bool Work(long id, float duration, float offset = 0, float speed = 1) => below.Work(id, duration, offset, speed);
    }
}
