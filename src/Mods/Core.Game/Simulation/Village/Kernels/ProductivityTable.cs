using Core.Game.Logic;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The productivity statistic per building (the map at <c>NLogic::Statistics+0x0c</c>, keyed by the building's unique id;
/// village-buildings.md §3.2 step 6, §3.7): a float32 per building, raised by production events and lowered every 600
/// ticks. Its readers are the "no resources found" messages of mines and gatherers (below 0.5, <see cref="Get"/>) and the
/// statistics screen.
/// </summary>
public sealed partial class ProductivityTable
{
    /// <summary>
    /// The value a building starts at (<c>ResetBuildingProductivity</c> S 00538440, constant 0.5 at S 007d877c) and a
    /// production event creates a missing entry with (S 00538460).
    /// </summary>
    public static float StartValue => 0.5f;

    /// <summary>
    /// Added per production event (S 00538460).
    /// </summary>
    public static float EventStep => 0.25f;

    /// <summary>
    /// The cap of the value (S 00538460).
    /// </summary>
    public static float MaxValue => 1.0f;

    /// <summary>
    /// Subtracted at every decay tick: the <b>double</b> 0.05 at S 007e6d80 (<c>FSUB double</c> in S 00537ba0), so the
    /// result is rounded once to float32 (<see cref="X87Single.SubtractDouble"/>).
    /// </summary>
    public static double DecayStep => 0.05;

    /// <summary>
    /// The decay period in ticks: <c>tick mod 600 == 0</c>, unsigned (S 00537ba0); tick 0 included.
    /// </summary>
    public static uint DecayPeriod => 600;

    readonly SortedDictionary<ulong, Entry> entries = new();

    sealed class Entry
    {
        public float Value;
        public int DecayCount;
    }

    /// <summary>
    /// The building ids with an entry, ascending.
    /// </summary>
    public IEnumerable<ulong> Buildings => entries.Keys;

    /// <summary>
    /// The value of a building; false when it has no entry.
    /// </summary>
    public bool TryGet(ulong building, out float value)
    {
        bool found = entries.TryGetValue(building, out var e);
        value = found ? e!.Value : 0f;
        return found;
    }

    /// <summary>
    /// The value <c>NLogic::Statistics::GetProductivity</c> S 005373b0 answers for a building without an entry (the float
    /// constant −1.0 there).
    /// </summary>
    public static float NoEntry => -1f;

    /// <summary>
    /// <c>NLogic::Statistics::GetProductivity</c> S 005373b0: the building's value, <see cref="NoEntry"/> (−1) when it has no
    /// entry. The "no resources found" rules compare it with 0.5, so a building without an entry counts as unproductive.
    /// </summary>
    public float Get(ulong building) => entries.TryGetValue(building, out var e) ? e.Value : NoEntry;

    /// <summary>
    /// The decay steps a building's entry went through (the counter at node+0x2c): [known] a new <c>ProductivityItem</c> is
    /// zero-initialised (+0x24, +0x28, +0x2c = 0; <c>std::map&lt;Unique, ProductivityItem&gt;::operator[]</c> S 00538290), and
    /// <c>Statistics::Update</c> S 00537ba0 at 00537cc0 increments +0x2c on each decay.
    /// </summary>
    public int DecayCount(ulong building) => entries.TryGetValue(building, out var e) ? e.DecayCount : 0;

    Entry GetOrAdd(ulong building, out bool created)
    {
        created = !entries.TryGetValue(building, out var e);
        if (created) entries[building] = e = new Entry();
        return e!;
    }

    /// <summary>
    /// <c>ResetBuildingProductivity</c> S 00538440 (placement, ownership change): the value to 0.5, creating the entry.
    /// </summary>
    public void Reset(ulong building) => GetOrAdd(building, out _).Value = StartValue;

    /// <summary>
    /// <c>RegisterProductionEvent</c> S 00538460: a new entry starts at 0.5; an existing one gains 0.25, capped at 1.0.
    /// </summary>
    public void RegisterEvent(ulong building)
    {
        var e = GetOrAdd(building, out bool created);
        if (created)
        {
            e.Value = StartValue;
            return;
        }
        e.Value += EventStep;
        if (MaxValue < e.Value) e.Value = MaxValue;
    }

    /// <summary>
    /// Whether <see cref="Decay"/> runs at this tick (S 00537ba0: <c>(uint)tick % 600 == 0</c>).
    /// </summary>
    public static bool IsDecayTick(int tick) => (uint)tick % DecayPeriod == 0;

    /// <summary>
    /// The decay of <c>Statistics::Update</c> S 00537ba0, in ascending id order: an entry whose building no longer exists
    /// (<c>finished</c> answers null) is erased; one whose building is finished (its own construction's two remaining
    /// values <c>&lt;= 0</c>) counts a decay step and loses 0.05, not below 0; others stay.
    /// </summary>
    public void Decay(Func<ulong, bool?> finished)
    {
        foreach (var (building, e) in entries.ToArray())
        {
            switch (finished(building))
            {
                case null:
                    entries.Remove(building);
                    break;
                case true:
                    e.DecayCount++;
                    float v = X87Single.SubtractDouble(e.Value, DecayStep);
                    e.Value = v < 0f ? 0f : v;
                    break;
            }
        }
    }

    /// <summary>
    /// The entries in ascending id order: id, value, decay count. A canonical form of the remake: whether the original
    /// saves or hashes this map was not read.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.UInt32((uint)entries.Count);
        foreach (var (building, e) in entries)
        {
            w.UInt64(building);
            w.Single(e.Value);
            w.Int32(e.DecayCount);
        }
    }
}
