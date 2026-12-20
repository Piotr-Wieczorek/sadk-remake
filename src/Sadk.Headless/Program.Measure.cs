using System.Diagnostics;
using System.Runtime.CompilerServices;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// One step of a run tick by tick: its time, the tick after it, the part of the net tick's check in turn at it, the bytes the
    /// step allocated on the stepping thread and the collector's pause time during it.
    /// </summary>
    readonly record struct StepTime(double Ms, int Tick, string Part, long Bytes, double PauseMs);

    /// <summary>
    /// <c>--steady-from=&lt;steps&gt;</c>: the warm-up the steady subtotal of a run tick by tick leaves out (default 1,000: the first
    /// ticks after a load make the searches' map-sized arrays, which are kept from then on).
    /// </summary>
    static int SteadyFrom(Dictionary<string, string> opts) => Math.Max(0, IntOption(opts, "steady-from", 1000));

    /// <summary>
    /// The net tick's check among a step's records (the first that holds one), without a closure.
    /// </summary>
    static NetTickCheck? FirstCheck(IReadOnlyList<TickRecord> records)
    {
        for (int i = 0; i < records.Count; i++)
            if (records[i].Checksum is { } c) return c;
        return null;
    }

    /// <summary>
    /// The line of the end report of a run without a script that an event makes (a building placed or completed, a street
    /// upgraded, an attack, a territory building removed), else null.
    /// </summary>
    static string? ReportLine(TickRecord r, SimEvent e) => e switch
    {
        BuildingAdded { Reason: AddReason.Placed } a => $"  tick {r.Tick}: building {a.Id} placed: {a.Type?.Key} of player {a.Owner} at {a.Cell}",
        BuildingCompleted c => $"  tick {r.Tick}: building {c.Id} completed",
        StreetUpgraded u => $"  tick {r.Tick}: street {u.Street} of player {u.Owner} upgraded",
        // the attacks: StartAttack's message to the defender
        MessagePosted { MessageKey: "!You are under attack!" } m => $"  tick {r.Tick}: player {m.Player}: {m.MessageKey} at {m.Cell}",
        // a territory building gone (captured, destroyed, burnt by its owner's destroy countdown)
        BuildingRemoved { Type.Definition: Sadk.Engine.Content.BuildingDef { Military.TerritoryBuilding: true } } rm when rm.Reason != RemoveReason.TypeChanged
            => $"  tick {r.Tick}: building {rm.Id} removed: {rm.Type?.Key} of player {rm.Owner} at {rm.Cell} ({rm.Reason})",
        _ => null,
    };

    /// <summary>
    /// <c>--events</c>: the events the steps' records held, counted by their concrete type (read after each step, outside its
    /// measurement), with the records, their arrays of the events' references and each type's instance size.
    /// </summary>
    sealed class EventCensus
    {
        readonly Dictionary<Type, long> byType = new();
        long records, events, arrays, arrayBytes, motionSamples;

        public void Add(IReadOnlyList<TickRecord> stepped)
        {
            for (int i = 0; i < stepped.Count; i++)
            {
                var r = stepped[i];
                records++;
                motionSamples += r.Motion.Length;
                var span = r.Events.Span;
                if (span.Length == 0) continue;
                arrays++;
                // a reference array of n: the object header and method table, the length, n references (64 bit)
                arrayBytes += 24 + 8L * span.Length;
                events += span.Length;
                foreach (var e in span)
                {
                    var t = e.GetType();
                    byType[t] = byType.GetValueOrDefault(t) + 1;
                }
            }
        }

        // the bytes an object of the type takes (its allocation measured once)
        static long InstanceBytes(Type t)
        {
            RuntimeHelpers.GetUninitializedObject(t);   // the type's statics and the method's code made first
            long before = GC.GetAllocatedBytesForCurrentThread();
            RuntimeHelpers.GetUninitializedObject(t);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        public void Print(int steps, int top)
        {
            long objectBytes = 0;
            var rows = new List<(string Name, long Count, long Size)>();
            foreach (var (t, n) in byType)
            {
                long size = InstanceBytes(t);
                objectBytes += n * size;
                rows.Add((t.Name, n, size));
            }
            Console.WriteLine($"events over {steps} steps: {events} in {records} records ({events / (double)Math.Max(1, steps):F1} a step), " +
                              $"event objects {objectBytes / 1024.0:F0} KB ({objectBytes / (double)Math.Max(1, steps):F0} bytes a step, payloads not counted), " +
                              $"reference arrays {arrays} of {arrayBytes / 1024.0:F0} KB ({arrayBytes / (double)Math.Max(1, steps):F0} bytes a step), " +
                              $"motion samples {motionSamples}");
            foreach (var (name, n, size) in rows.OrderByDescending(r => r.Count * r.Size).ThenBy(r => r.Name, StringComparer.Ordinal).Take(top))
                Console.WriteLine($"  {name,-32} {n,10} × {size,3} B = {n * size / 1024.0,9:F1} KB, {n / (double)Math.Max(1, steps),7:F2} a step");
        }
    }

    /// <summary>
    /// <c>--gc</c>: the collector during the steps of a run tick by tick (collections per generation, pause time, the longest
    /// pause inside one step, the process's allocations), then what stays alive after them: the heap after a full blocking
    /// collection, taken after the last step and before the end report, while whatever the run keeps (the records of a run
    /// without <c>--stream</c>) is still held, and the process's peak working set.
    /// </summary>
    sealed class GcWatch
    {
        readonly int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        readonly TimeSpan pause = GC.GetTotalPauseDuration();
        readonly long allocated = GC.GetTotalAllocatedBytes();

        public void Print(List<StepTime> steps)
        {
            int g0 = GC.CollectionCount(0) - gen0, g1 = GC.CollectionCount(1) - gen1, g2 = GC.CollectionCount(2) - gen2;
            double pauses = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
            long bytes = GC.GetTotalAllocatedBytes() - allocated;
            var longest = steps.Count == 0 ? default : steps.MaxBy(s => s.PauseMs);
            int withPause = steps.Count(s => s.PauseMs > 0);
            Console.WriteLine($"collector over the steps: gen0/1/2 {g0}/{g1}/{g2}, pauses {pauses:F1} ms, {withPause} steps with a pause, " +
                              $"the longest in one step {longest.PauseMs:F1} ms (tick {longest.Tick}), the process allocated {bytes / 1048576.0:F1} MB");
            long live = GC.GetTotalMemory(forceFullCollection: true);
            var info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
            var gens = info.GenerationInfo.ToArray();
            string Size(int g) => g < gens.Length ? $"{gens[g].SizeAfterBytes / 1048576.0:F1}" : "?";
            Console.WriteLine($"after a full collection: live {live / 1048576.0:F1} MB (gen0 {Size(0)}, gen1 {Size(1)}, gen2 {Size(2)}, large {Size(3)}, " +
                              $"pinned {Size(4)} MB), heap {info.HeapSizeBytes / 1048576.0:F1} MB, peak working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0:F0} MB");
        }
    }
}
