using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace SimTestTypes;

// The change streams' test types (StreamTests, docs/remake/mod-api.md §5.3): two systems of probes, entities of kinds of
// their own that come, change, go, give up their values, take them again and come back under the id of one that went, on a
// fixed schedule by the tick; one source compared whole every tick, one that marks its changes.

/// <summary>
/// What the main thread keeps of a probe: the start (level 0, unlit, no label) costs no event.
/// </summary>
[Stream("test.probe", Kind = ProbeKinds.Plain)]
public readonly partial record struct ProbeShown(int Level, bool Lit, string? Label);

/// <summary>
/// What the main thread keeps of a marked probe: a named start, and named event parameters.
/// </summary>
[Stream("test.markedProbe", Kind = ProbeKinds.Marked, Start = nameof(None), Entity = "Probe", Values = "Shown")]
public readonly partial record struct MarkedProbeShown(int Level, MapPos Cell)
{
    public static MarkedProbeShown None { get; } = new(0, MapPos.None);
}

public static class ProbeKinds
{
    public const string Plain = "test.probe", Marked = "test.markedProbe";
}

/// <summary>
/// A probe system's schedule: what it does at a tick, by the tick's number alone.
/// </summary>
public abstract class ProbeSystem : SimSystem
{
    [Saved] public List<long> Probes = new();
    [Saved] public List<int> Levels = new();   // below 0: the probe's values are given up (the stream does not follow it)

    /// <summary>
    /// A test's switch: the marking system changes a probe without its mark (the check must throw).
    /// </summary>
    public static int ForgetAtTick = -1;

    protected abstract EntityKind Kind { get; }

    protected virtual void Changed(EntityId id) { }

    public override void Update()
    {
        int t = World.Tick;
        if (t % 3 == 0) Add(World.Ids.NewId(), t % 4);
        if (Probes.Count > 0 && t % 5 == 0) Set(t % Probes.Count, Math.Abs(Levels[t % Probes.Count]) + 1);
        if (Probes.Count > 2 && t % 7 == 0) Remove(0);
        // an id made again in the same tick: with the same level, or another
        if (Probes.Count > 0 && t % 11 == 0)
        {
            var id = new EntityId(Probes[^1]);
            int level = Levels[^1];
            Remove(Probes.Count - 1);
            Add(id, t % 2 == 0 ? level : level + 3);
        }
        if (Probes.Count > 1 && t % 13 == 0) Set(1, -1);
        if (Probes.Count > 1 && t % 17 == 0) Set(1, 5);
    }

    public int IndexOf(EntityId id) => Probes.IndexOf(id.Value);

    void Add(EntityId id, int level)
    {
        Probes.Add(id.Value);
        Levels.Add(level);
        World.Emit(new EntityAdded(id, Kind, null, -1, MapPos.None, default, AddReason.Placed));
        Changed(id);
    }

    void Set(int i, int level)
    {
        Levels[i] = level;
        if (World.Tick != ForgetAtTick) Changed(new EntityId(Probes[i]));
    }

    void Remove(int i)
    {
        var id = new EntityId(Probes[i]);
        Probes.RemoveAt(i);
        Levels.RemoveAt(i);
        World.Emit(new EntityRemoved(id, Kind, null, -1, MapPos.None, default, RemoveReason.Removed));
        Changed(id);
    }

    public void List(List<EntityId> into)
    {
        foreach (var p in Probes) into.Add(new EntityId(p));
    }
}

/// <summary>
/// The source the world compares whole every tick.
/// </summary>
[SimSystem("test.probes")]
public sealed class PlainProbes : ProbeSystem, IStreamSource<ProbeShown>
{
    protected override EntityKind Kind => new(ProbeKinds.Plain);

    public bool TryValuesOf(EntityId entity, out ProbeShown values)
    {
        int i = IndexOf(entity);
        if (i < 0 || Levels[i] < 0)
        {
            values = default;
            return false;
        }
        values = new ProbeShown(Levels[i] % 3, Levels[i] >= 4, Levels[i] > 5 ? "high" : null);
        return true;
    }

    public void ListStreamed(List<EntityId> into) => List(into);
}

/// <summary>
/// The source that marks every change.
/// </summary>
[SimSystem("test.markedProbes", After = "test.probes")]
public sealed class MarkedProbes : ProbeSystem, IStreamSource<MarkedProbeShown>
{
    StreamAnnouncer<MarkedProbeShown> stream = null!;

    public override void Start(MatchSetup setup) => stream = World.Stream<MarkedProbeShown>();

    protected override EntityKind Kind => new(ProbeKinds.Marked);

    protected override void Changed(EntityId id) => stream.Mark(id);

    public bool MarksChanges => true;

    public bool TryValuesOf(EntityId entity, out MarkedProbeShown values)
    {
        int i = IndexOf(entity);
        if (i < 0 || Levels[i] < 0)
        {
            values = default;
            return false;
        }
        values = new MarkedProbeShown(Levels[i], new MapPos(Levels[i], Levels[i] % 2));
        return true;
    }

    public void ListStreamed(List<EntityId> into) => List(into);
}
