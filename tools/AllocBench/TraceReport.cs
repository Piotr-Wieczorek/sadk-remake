using System.Globalization;
using System.Text;
using Microsoft.Diagnostics.Symbols;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

/// <summary>
/// The report over a trace of an <c>--alloc-bench</c> run (<c>AllocBench trace</c>). The trace holds the bench's events
/// (provider <c>AllocBench</c>: segment starts and ends, the counters, one event per measured frame) and the runtime's sampled
/// allocation events with both keywords on, which the runtime then raises for every allocation (each event one object, its
/// size), with the allocating stack. Every allocation is put into the segment whose window holds it (from its
/// <c>SegmentBegin</c> to its <c>SegmentEnd</c>, which the bench writes right after its closing readings), the main thread's
/// also into the frame whose window holds it (between two <c>Frame</c> events), and grouped by segment, thread, type and the
/// first frame in the game's own code (a module named <c>Sadk.*</c>, the nearest to the allocation).
/// </summary>
static class TraceReport
{
    // one measured segment as the trace has it
    sealed class Seg
    {
        public int Index;
        public string Name = "";
        public bool Running;
        public int Frames;
        public long CounterTotal, CounterMain, CounterWorst;
        public long Gen0, Gen1, Gen2;
        public long SampledMain, SampledAll, SampledCount, TickBytes;
        // the same sums with each object's size rounded up to the heap's 8-byte alignment, as the allocator hands it out
        public long AlignedMain, AlignedAll;
        public int[] TraceGcs = new int[3];
        public readonly List<long> FrameCounter = new(), FrameSampled = new();
        public readonly Dictionary<int, long> ByThread = new();
    }

    // one group of allocations before its stack is resolved: segment, thread, type, stack
    readonly record struct Key(int Segment, int Thread, ulong Type, int Stack);

    public static int Run(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: AllocBench trace <file.nettrace> <out folder> [--symbols=<folder>] [--big=<bytes>] [--stacks-of=<text>|<text>...]");
            return 2;
        }
        string trace = Path.GetFullPath(args[0]), outFolder = Path.GetFullPath(args[1]);
        string? symbols = args.Skip(2).FirstOrDefault(a => a.StartsWith("--symbols=", StringComparison.Ordinal))?["--symbols=".Length..];
        // the single objects at least this big, each with its whole stack, its time and where in the bench it fell (big.csv)
        long bigBytes = args.Skip(2).FirstOrDefault(a => a.StartsWith("--big=", StringComparison.Ordinal)) is { } bigArg
            ? long.Parse(bigArg["--big=".Length..], CultureInfo.InvariantCulture) : 1_000_000;
        Directory.CreateDirectory(outFolder);
        string etlx = Path.Combine(outFolder, Path.GetFileNameWithoutExtension(trace) + ".etlx");
        var started = DateTime.UtcNow;
        if (!File.Exists(etlx))
        {
            Console.WriteLine($"trace: converting {trace} ({new FileInfo(trace).Length / 1048576.0:F0} MB) to {etlx}");
            TraceLog.CreateFromEventPipeDataFile(trace, etlx, new TraceLogOptions { ContinueOnError = true });
        }
        using var log = new TraceLog(etlx);
        Console.WriteLine($"trace: {log.EventCount} events, {log.EventsLost} lost, {log.SessionDuration.TotalSeconds:F1} s, converted in {(DateTime.UtcNow - started).TotalSeconds:F0} s");

        var segments = new List<Seg>();
        Seg? current = null, closed = null;
        int mainThread = -1;
        long frameAccumulator = 0;
        var typeNames = new Dictionary<ulong, (string Name, ulong[] Parameters)>();
        var groups = new Dictionary<Key, (long Count, long Bytes)>();
        // per group: its largest single object; on the main thread in a measured segment, its bytes per frame of the segment
        var largestObject = new Dictionary<Key, long>();
        var perFrame = new Dictionary<Key, Dictionary<int, long>>();
        var outside = new Dictionary<int, long>();
        long allSampled = 0, allCount = 0, unknownStacks = 0;
        int[] totalGcs = new int[3];
        var benchEvents = new SortedDictionary<string, int>(StringComparer.Ordinal);
        // the big objects: time, thread, type, size, stack, the segment (or the one before), the frame within it
        var big = new List<(double Ms, int Thread, ulong Type, long Size, int Stack, int Segment, string After, int Frame)>();
        string lastEnded = "(before the first segment)";

        var src = log.Events.GetSource();
        src.AllEvents += e =>
        {
            if (e.ProviderName != "AllocBench") return;
            if (mainThread < 0) mainThread = e.ThreadID;
            benchEvents[e.EventName] = benchEvents.GetValueOrDefault(e.EventName) + 1;
            switch (e.EventName)
            {
                case "SegmentBegin":
                    {
                        int index = Convert.ToInt32(e.PayloadByName("Index"), CultureInfo.InvariantCulture);
                        if (index < 0) return;
                        current = new Seg
                        {
                            Index = index,
                            Name = (string)e.PayloadByName("Name"),
                            Running = Convert.ToInt32(e.PayloadByName("SimRunning"), CultureInfo.InvariantCulture) != 0,
                        };
                        segments.Add(current);
                        frameAccumulator = 0;
                        break;
                    }
                case "Frame":
                    if (current is null || Convert.ToInt64(e.PayloadByName("Segment"), CultureInfo.InvariantCulture) < 0) return;
                    current.FrameCounter.Add(Convert.ToInt64(e.PayloadByName("MainThreadBytes"), CultureInfo.InvariantCulture));
                    current.FrameSampled.Add(frameAccumulator);
                    frameAccumulator = 0;
                    break;
                case "SegmentEnd":
                    lastEnded = (string)e.PayloadByName("Name") + "#" + Convert.ToString(e.PayloadByName("Index"), CultureInfo.InvariantCulture);
                    if (current is null) return;
                    current.Frames = Convert.ToInt32(e.PayloadByName("Frames"), CultureInfo.InvariantCulture);
                    closed = current;
                    current = null;
                    break;
                case "SegmentBytes":
                    if (closed is null) return;
                    closed.CounterTotal = Convert.ToInt64(e.PayloadByName("TotalAllocated"), CultureInfo.InvariantCulture);
                    closed.CounterMain = Convert.ToInt64(e.PayloadByName("MainThread"), CultureInfo.InvariantCulture);
                    closed.CounterWorst = Convert.ToInt64(e.PayloadByName("WorstFrame"), CultureInfo.InvariantCulture);
                    break;
                case "SegmentCollections":
                    if (closed is null) return;
                    closed.Gen0 = Convert.ToInt64(e.PayloadByName("Gen0"), CultureInfo.InvariantCulture);
                    closed.Gen1 = Convert.ToInt64(e.PayloadByName("Gen1"), CultureInfo.InvariantCulture);
                    closed.Gen2 = Convert.ToInt64(e.PayloadByName("Gen2"), CultureInfo.InvariantCulture);
                    closed = null;
                    break;
            }
        };
        src.Clr.TypeBulkType += d =>
        {
            for (int i = 0; i < d.Count; i++)
            {
                var v = d.Values(i);
                var ps = new ulong[v.TypeParameterCount];
                for (int j = 0; j < ps.Length; j++) ps[j] = v.TypeParameterID(j);
                typeNames[v.TypeID] = (v.TypeName, ps);
            }
        };
        src.Clr.GCSampledObjectAllocation += d =>
        {
            long size = d.TotalSizeForTypeSample;
            if (size >= bigBytes)
                big.Add((d.TimeStampRelativeMSec, d.ThreadID, d.TypeID, size, (int)d.CallStackIndex(), current?.Index ?? -1,
                    current is null ? "after " + lastEnded : current.Name, current?.FrameCounter.Count ?? -1));
            allSampled += size;
            allCount += d.ObjectCountForTypeSample;
            int seg = current?.Index ?? -1;
            int stack = (int)d.CallStackIndex();
            if (stack < 0) unknownStacks += size;
            var key = new Key(seg, d.ThreadID, d.TypeID, stack);
            var g = groups.GetValueOrDefault(key);
            groups[key] = (g.Count + d.ObjectCountForTypeSample, g.Bytes + size);
            if (size > largestObject.GetValueOrDefault(key)) largestObject[key] = size;
            if (current is not null && d.ThreadID == mainThread)
            {
                if (!perFrame.TryGetValue(key, out var byFrame)) perFrame[key] = byFrame = new Dictionary<int, long>();
                int frameIndex = current.FrameCounter.Count;
                byFrame[frameIndex] = byFrame.GetValueOrDefault(frameIndex) + ((size + 7) & ~7L);
            }
            if (current is null)
            {
                outside[d.ThreadID] = outside.GetValueOrDefault(d.ThreadID) + size;
                return;
            }
            // one object an event while both sampled-allocation keywords are on: its size as the heap counts it
            long aligned = d.ObjectCountForTypeSample == 1 ? (size + 7) & ~7L : size;
            current.SampledAll += size;
            current.AlignedAll += aligned;
            current.SampledCount += d.ObjectCountForTypeSample;
            current.ByThread[d.ThreadID] = current.ByThread.GetValueOrDefault(d.ThreadID) + size;
            if (d.ThreadID == mainThread)
            {
                current.SampledMain += size;
                current.AlignedMain += aligned;
                frameAccumulator += aligned;
            }
        };
        src.Clr.GCAllocationTick += d =>
        {
            if (current is not null) current.TickBytes += d.AllocationAmount64;
        };
        src.Clr.GCStart += d =>
        {
            int depth = Math.Clamp(d.Depth, 0, 2);
            totalGcs[depth]++;
            if (current is not null) current.TraceGcs[depth]++;
        };
        src.Process();
        Console.WriteLine($"trace: {segments.Count} measured segments, main thread {mainThread}, {allCount} objects ({allSampled} B) sampled, {groups.Count} groups");
        Console.WriteLine("trace: the bench's events: " + string.Join(", ", benchEvents.Select(kv => $"{kv.Key} {kv.Value}")));

        // the stacks: the first frame of the game's own code and the allocating frame, each resolved once
        using var reader = new SymbolReader(TextWriter.Null, symbols) { SecurityCheck = _ => true };
        var sites = new Dictionary<int, (string Ours, string Line, string Leaf, string Root)>();
        var lines = new Dictionary<CodeAddressIndex, string>();
        int lineFailures = 0;
        (string Ours, string Line, string Leaf, string Root) Site(int stack)
        {
            if (sites.TryGetValue(stack, out var s)) return s;
            string ours = "(none of ours)", line = "", leaf = "(no stack)", root = "";
            var cs = (CallStackIndex)stack;
            bool first = true, found = false;
            for (int depth = 0; cs != CallStackIndex.Invalid && depth < 256; depth++, cs = log.CallStacks.Caller(cs))
            {
                var ca = log.CallStacks.CodeAddressIndex(cs);
                string module = log.CodeAddresses.ModuleFileIndex(ca) is var mf && mf != ModuleFileIndex.Invalid ? log.ModuleFiles[mf].Name : "?";
                var mi = log.CodeAddresses.MethodIndex(ca);
                string name = mi != MethodIndex.Invalid ? log.CodeAddresses.Methods.FullMethodName(mi) : $"{module}!0x{log.CodeAddresses.Address(ca):x}";
                if (first) { leaf = name; first = false; }
                if (module.StartsWith("Sadk.", StringComparison.OrdinalIgnoreCase))
                {
                    if (!found)
                    {
                        found = true;
                        ours = name;
                        if (!lines.TryGetValue(ca, out line!))
                        {
                            line = "";
                            try
                            {
                                if (log.CodeAddresses.GetSourceLine(reader, ca) is { } loc && loc.SourceFile is { } file)
                                    line = $"{Csv.RepoPath(file.BuildTimeFilePath)}:{loc.LineNumber}";
                            }
                            catch (Exception) { }
                            if (line.Length == 0) lineFailures++;
                            lines[ca] = line;
                        }
                    }
                    root = name;
                }
            }
            s = (ours, line, leaf, root);
            sites[stack] = s;
            return s;
        }

        string TypeName(ulong id, int depth = 0)
        {
            if (!typeNames.TryGetValue(id, out var t)) return $"(type 0x{id:x})";
            if (t.Parameters.Length == 0 || depth > 4) return t.Name;
            string bare = t.Name.Contains('`') ? t.Name[..t.Name.IndexOf('`')] : t.Name;
            return $"{bare}<{string.Join(",", t.Parameters.Select(p => TypeName(p, depth + 1)))}>";
        }

        // the threads named by the root-most frame of ours their allocations most often come through
        var threadRoots = new Dictionary<int, Dictionary<string, long>>();
        foreach (var (key, (_, b)) in groups)
        {
            if (key.Stack < 0) continue;
            var site = Site(key.Stack);
            if (site.Root.Length == 0) continue;
            if (!threadRoots.TryGetValue(key.Thread, out var roots)) threadRoots[key.Thread] = roots = new();
            roots[site.Root] = roots.GetValueOrDefault(site.Root) + b;
        }
        string ThreadLabel(int thread) =>
            thread == mainThread ? "main"
            : threadRoots.TryGetValue(thread, out var r) && r.Count > 0
                ? (r.MaxBy(kv => kv.Value).Key is var top && top.Contains("Sadk.Session.SimHost", StringComparison.Ordinal) ? "sim" : "worker") + $" {thread}"
                : $"other {thread}";

        // the groups by segment, thread, type and frame of ours
        var bySite = new Dictionary<(int Seg, string Thread, string Type, string Ours, string Line, string Leaf), (long Count, long Bytes)>();
        foreach (var (key, (count, b)) in groups)
        {
            var site = key.Stack >= 0 ? Site(key.Stack) : ("(no stack)", "", "(no stack)", "");
            var k = (key.Segment, ThreadLabel(key.Thread), TypeName(key.Type), site.Item1, site.Item2, site.Item3);
            var v = bySite.GetValueOrDefault(k);
            bySite[k] = (v.Count + count, v.Bytes + b);
        }
        var segByIndex = segments.ToDictionary(s => s.Index);

        // sites.csv: everything, the biggest first
        var siteRows = new List<string> { "segment_index,segment,sim,thread,type,first_frame_ours,source_line,allocating_frame,count,bytes,bytes_per_frame,count_per_frame" };
        foreach (var ((seg, thread, type, ours, line, leaf), (count, b)) in bySite.OrderBy(kv => kv.Key.Seg).ThenByDescending(kv => kv.Value.Bytes))
        {
            var s = segByIndex.GetValueOrDefault(seg);
            int frames = s?.Frames ?? 0;
            siteRows.Add(Csv.Row(seg, s?.Name ?? "(outside the segments)", s is null ? "" : s.Running ? "running" : "paused", thread, type, ours, line, leaf, count, b,
                frames > 0 ? (double)b / frames : 0.0, frames > 0 ? (double)count / frames : 0.0));
        }
        File.WriteAllLines(Path.Combine(outFolder, "sites.csv"), siteRows);

        // detail.csv: as sites.csv, with the call path through the game's own frames (each with its line), the entry (the
        // outermost frame of ours that is not generated glue), the largest single object, and for the main thread in a
        // measured segment the frames it allocated in and its worst frame
        var pathLines = new Dictionary<CodeAddressIndex, string>();
        var paths = new Dictionary<int, (string Path, string Entry)>();
        (string Path, string Entry) PathOf(int stack)
        {
            if (paths.TryGetValue(stack, out var known)) return known;
            var ours = new List<string>();
            var cs = (CallStackIndex)stack;
            for (int depth = 0; cs != CallStackIndex.Invalid && depth < 256; depth++, cs = log.CallStacks.Caller(cs))
            {
                var ca = log.CallStacks.CodeAddressIndex(cs);
                string module = log.CodeAddresses.ModuleFileIndex(ca) is var mf && mf != ModuleFileIndex.Invalid ? log.ModuleFiles[mf].Name : "?";
                if (!module.StartsWith("Sadk.", StringComparison.OrdinalIgnoreCase)) continue;
                var mi = log.CodeAddresses.MethodIndex(ca);
                string name = mi != MethodIndex.Invalid ? log.CodeAddresses.Methods.FullMethodName(mi) : $"{module}!0x{log.CodeAddresses.Address(ca):x}";
                int paren = name.IndexOf('(');
                if (paren > 0) name = name[..paren];
                if (!pathLines.TryGetValue(ca, out var line))
                {
                    line = "";
                    try
                    {
                        if (log.CodeAddresses.GetSourceLine(reader, ca) is { } loc && loc.SourceFile is { } file)
                            line = $"{Csv.RepoPath(file.BuildTimeFilePath)}:{loc.LineNumber}";
                    }
                    catch (Exception) { }
                    pathLines[ca] = line;
                }
                ours.Add(line.Length > 0 ? $"{name} {line}" : name);
            }
            string entry = "";
            for (int i = ours.Count - 1; i >= 0; i--)
            {
                string f = ours[i];
                if (f.Contains(".InvokeGodotClassMethod", StringComparison.Ordinal) || f.Contains(".InvokeGodotClassStaticMethod", StringComparison.Ordinal)
                    || f.Contains(".RaiseGodotClassSignalCallbacks", StringComparison.Ordinal)) continue;
                entry = f;
                break;
            }
            var r = (string.Join(" < ", ours.Take(14)), entry);
            paths[stack] = r;
            return r;
        }
        var detail = new Dictionary<(int Seg, string Thread, string Type, string Ours, string Line, string Leaf, string Path, string Entry),
            (long Count, long Bytes, long Largest, Dictionary<int, long>? Frames)>();
        foreach (var (key, (count, b)) in groups)
        {
            var site = key.Stack >= 0 ? Site(key.Stack) : ("(no stack)", "", "(no stack)", "");
            var (path, entry) = key.Stack >= 0 ? PathOf(key.Stack) : ("", "");
            var k = (key.Segment, ThreadLabel(key.Thread), TypeName(key.Type), site.Item1, site.Item2, site.Item3, path, entry);
            var v = detail.GetValueOrDefault(k);
            var frames = v.Frames;
            if (perFrame.TryGetValue(key, out var byFrame))
            {
                frames ??= new Dictionary<int, long>();
                foreach (var (f, fb) in byFrame) frames[f] = frames.GetValueOrDefault(f) + fb;
            }
            detail[k] = (v.Count + count, v.Bytes + b, Math.Max(v.Largest, largestObject.GetValueOrDefault(key)), frames);
        }
        var detailRows = new List<string> { "segment_index,segment,sim,thread,type,first_frame_ours,source_line,allocating_frame,count,bytes,largest_object,frames_present,worst_frame_bytes,worst_frame,entry,path_ours" };
        foreach (var (k, v) in detail.OrderBy(kv => kv.Key.Seg).ThenByDescending(kv => kv.Value.Bytes))
        {
            var s = segByIndex.GetValueOrDefault(k.Seg);
            long worstBytes = -1;
            int worstFrame = -1, present = -1;
            if (v.Frames is { } fr)
            {
                present = fr.Count;
                foreach (var (f, fb) in fr) if (fb > worstBytes) { worstBytes = fb; worstFrame = f; }
            }
            detailRows.Add(Csv.Row(k.Seg, s?.Name ?? "(outside the segments)", s is null ? "" : s.Running ? "running" : "paused", k.Thread, k.Type, k.Ours, k.Line, k.Leaf,
                v.Count, v.Bytes, v.Largest, present, worstBytes, worstFrame, k.Entry, k.Path));
        }
        File.WriteAllLines(Path.Combine(outFolder, "detail.csv"), detailRows);

        // lines.csv: the main thread in the measured segments by the source line of the first frame of ours, all its types
        // together, with its frames summed per frame: the frames it allocated in and its worst single frame are the line's own
        var byLine = new Dictionary<(int Seg, string Line), (long Count, long Bytes, Dictionary<int, long> Frames, Dictionary<string, long> Types)>();
        foreach (var (key, (count, b)) in groups)
        {
            if (key.Segment < 0 || key.Thread != mainThread) continue;
            var site = key.Stack >= 0 ? Site(key.Stack) : ("(no stack)", "", "(no stack)", "");
            var k = (key.Segment, site.Item2.Length > 0 ? site.Item2 : site.Item1);
            if (!byLine.TryGetValue(k, out var v)) v = (0, 0, new Dictionary<int, long>(), new Dictionary<string, long>(StringComparer.Ordinal));
            if (perFrame.TryGetValue(key, out var byFrame))
                foreach (var (f, fb) in byFrame) v.Frames[f] = v.Frames.GetValueOrDefault(f) + fb;
            string type = TypeName(key.Type);
            v.Types[type] = v.Types.GetValueOrDefault(type) + b;
            byLine[k] = (v.Count + count, v.Bytes + b, v.Frames, v.Types);
        }
        var lineRows = new List<string> { "segment_index,segment,sim,source_line,count,bytes,frames,frames_present,worst_frame_bytes,worst_frame,types" };
        foreach (var (k, v) in byLine.OrderBy(kv => kv.Key.Seg).ThenByDescending(kv => kv.Value.Bytes))
        {
            var s = segByIndex.GetValueOrDefault(k.Seg);
            long worstBytes = 0;
            int worstFrame = -1;
            foreach (var (f, fb) in v.Frames) if (fb > worstBytes) { worstBytes = fb; worstFrame = f; }
            lineRows.Add(Csv.Row(k.Seg, s?.Name ?? "?", s is null ? "" : s.Running ? "running" : "paused", k.Item2, v.Count, v.Bytes, s?.Frames ?? 0,
                v.Frames.Count, worstBytes, worstFrame, string.Join("; ", v.Types.OrderByDescending(t => t.Value).Take(6).Select(t => $"{t.Key} {t.Value}"))));
        }
        File.WriteAllLines(Path.Combine(outFolder, "lines.csv"), lineRows);

        // worst-frames.csv: each measured segment's frame with the most main-thread bytes, by the lines that made it
        var worstRows = new List<string> { "segment_index,segment,sim,frame,frame_bytes,source_line,bytes" };
        foreach (var s in segments)
        {
            var total = new Dictionary<int, long>();
            foreach (var (k, v) in byLine)
                if (k.Seg == s.Index)
                    foreach (var (f, fb) in v.Frames) total[f] = total.GetValueOrDefault(f) + fb;
            if (total.Count == 0) continue;
            var (frame, frameBytes) = total.MaxBy(t => t.Value);
            foreach (var (k, v) in byLine.Where(kv => kv.Key.Seg == s.Index && kv.Value.Frames.ContainsKey(frame)).OrderByDescending(kv => kv.Value.Frames[frame]))
                worstRows.Add(Csv.Row(s.Index, s.Name, s.Running ? "running" : "paused", frame, frameBytes, k.Item2, v.Frames[frame]));
        }
        File.WriteAllLines(Path.Combine(outFolder, "worst-frames.csv"), worstRows);

        // frames.csv: the bench's reading against the trace's sum, per frame of the main thread
        var frameRows = new List<string> { "segment_index,segment,sim,frame,counter_bytes,sampled_aligned_bytes,difference" };
        foreach (var s in segments)
            for (int i = 0; i < s.FrameCounter.Count; i++)
                frameRows.Add(Csv.Row(s.Index, s.Name, s.Running ? "running" : "paused", i, s.FrameCounter[i], s.FrameSampled[i], s.FrameSampled[i] - s.FrameCounter[i]));
        File.WriteAllLines(Path.Combine(outFolder, "frames.csv"), frameRows);

        // threads.csv: per segment and thread
        var threadRows = new List<string> { "segment_index,segment,sim,thread,bytes" };
        foreach (var s in segments)
            foreach (var (thread, b) in s.ByThread.OrderByDescending(kv => kv.Value))
                threadRows.Add(Csv.Row(s.Index, s.Name, s.Running ? "running" : "paused", ThreadLabel(thread), b));
        foreach (var (thread, b) in outside.OrderByDescending(kv => kv.Value))
            threadRows.Add(Csv.Row(-1, "(outside the segments)", "", ThreadLabel(thread), b));
        File.WriteAllLines(Path.Combine(outFolder, "threads.csv"), threadRows);

        // segments.csv and the summary: the calibration
        static double Gap(long sampled, long counter) => counter == 0 ? (sampled == 0 ? 0 : double.PositiveInfinity) : 100.0 * (sampled - counter) / counter;
        // the sampled sums twice: as the events give each object's size, and rounded up to the heap's 8-byte alignment (what the
        // counters count; the per-frame comparison uses the aligned sums)
        var segRows = new List<string> { "segment_index,segment,sim,frames,counter_main,sampled_main_aligned,gap_main_aligned_pct,sampled_main_raw,gap_main_raw_pct,counter_total,sampled_total_aligned,gap_total_aligned_pct,sampled_total_raw,gap_total_raw_pct,allocation_tick_bytes,sampled_objects,gen0,gen1,gen2,trace_gc0,trace_gc1,trace_gc2,frames_differing,largest_frame_difference" };
        var sb = new StringBuilder();
        sb.AppendLine($"trace {Path.GetFileName(trace)}: {log.EventCount} events, {log.EventsLost} lost, {log.SessionDuration.TotalSeconds:F1} s; main thread {mainThread}");
        sb.AppendLine($"sampled allocation events: {allCount} objects, {allSampled} B in all; {unknownStacks} B without a stack; {lineFailures} frames of ours without a source line");
        sb.AppendLine($"collections in the trace: gen0 {totalGcs[0]}, gen1 {totalGcs[1]}, gen2 {totalGcs[2]}");
        sb.AppendLine();
        sb.AppendLine("Sampled sums: \"aligned\" rounds each object's size up to 8 bytes (the heap's alignment, what the counters count), \"raw\" is the events' own size.");
        sb.AppendLine();
        sb.AppendLine("| # | segment | sim | frames | main counter B | main sampled aligned B | gap | main raw gap | process counter B | process sampled aligned B | gap | process raw gap | alloc ticks B | gen0/1/2 counter | gen0/1/2 trace | frames differing |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var s in segments)
        {
            int differing = 0;
            long largest = 0;
            for (int i = 0; i < s.FrameCounter.Count; i++)
            {
                long diff = s.FrameSampled[i] - s.FrameCounter[i];
                if (diff != 0) differing++;
                if (Math.Abs(diff) > Math.Abs(largest)) largest = diff;
            }
            segRows.Add(Csv.Row(s.Index, s.Name, s.Running ? "running" : "paused", s.Frames, s.CounterMain, s.AlignedMain, Gap(s.AlignedMain, s.CounterMain),
                s.SampledMain, Gap(s.SampledMain, s.CounterMain), s.CounterTotal, s.AlignedAll, Gap(s.AlignedAll, s.CounterTotal), s.SampledAll,
                Gap(s.SampledAll, s.CounterTotal), s.TickBytes, s.SampledCount, s.Gen0, s.Gen1, s.Gen2,
                s.TraceGcs[0], s.TraceGcs[1], s.TraceGcs[2], differing, largest));
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"| {s.Index} | {s.Name} | {(s.Running ? "running" : "paused")} | {s.Frames} | {s.CounterMain} | {s.AlignedMain} | {Gap(s.AlignedMain, s.CounterMain):F3} % | {Gap(s.SampledMain, s.CounterMain):F2} % | {s.CounterTotal} | {s.AlignedAll} | {Gap(s.AlignedAll, s.CounterTotal):F3} % | {Gap(s.SampledAll, s.CounterTotal):F2} % | {s.TickBytes} | {s.Gen0}/{s.Gen1}/{s.Gen2} | {s.TraceGcs[0]}/{s.TraceGcs[1]}/{s.TraceGcs[2]} | {differing} (largest {largest} B) |"));
        }
        File.WriteAllLines(Path.Combine(outFolder, "segments.csv"), segRows);
        sb.AppendLine();
        foreach (var s in segments)
        {
            sb.AppendLine(FormattableString.Invariant($"== {s.Index} {s.Name} ({(s.Running ? "running" : "paused")}): main thread {s.SampledMain / Math.Max(1, s.Frames)} B a frame sampled; by thread: ")
                + string.Join(", ", s.ByThread.OrderByDescending(kv => kv.Value).Select(kv => FormattableString.Invariant($"{ThreadLabel(kv.Key)} {kv.Value} B"))));
            foreach (var ((_, thread, type, ours, line, leaf), (count, b)) in bySite.Where(kv => kv.Key.Seg == s.Index && kv.Key.Thread == "main")
                         .OrderByDescending(kv => kv.Value.Bytes).Take(12))
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"  {(double)b / Math.Max(1, s.Frames),10:F0} B/frame {(double)count / Math.Max(1, s.Frames),8:F1} obj/frame  {type}  at {ours} {line}  (allocating: {leaf})"));
        }
        File.WriteAllText(Path.Combine(outFolder, "summary.txt"), sb.ToString());

        // big.csv: every single object of at least --big bytes, with its whole stack (the game's own frames with their lines)
        string FullStack(int stack)
        {
            var frames = new List<string>();
            var cs = (CallStackIndex)stack;
            for (int depth = 0; cs != CallStackIndex.Invalid && depth < 256; depth++, cs = log.CallStacks.Caller(cs))
            {
                var ca = log.CallStacks.CodeAddressIndex(cs);
                string module = log.CodeAddresses.ModuleFileIndex(ca) is var mf && mf != ModuleFileIndex.Invalid ? log.ModuleFiles[mf].Name : "?";
                var mi = log.CodeAddresses.MethodIndex(ca);
                string name = mi != MethodIndex.Invalid ? log.CodeAddresses.Methods.FullMethodName(mi) : $"{module}!0x{log.CodeAddresses.Address(ca):x}";
                if (module.StartsWith("Sadk.", StringComparison.OrdinalIgnoreCase) && lines.TryGetValue(ca, out var known) && known.Length > 0) name += " " + known;
                else if (module.StartsWith("Sadk.", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        if (log.CodeAddresses.GetSourceLine(reader, ca) is { } loc && loc.SourceFile is { } file)
                            name += $" {Csv.RepoPath(file.BuildTimeFilePath)}:{loc.LineNumber}";
                    }
                    catch (Exception) { }
                }
                frames.Add(name);
            }
            return string.Join(" <- ", frames);
        }
        var bigRows = new List<string> { "time_ms,thread,type,bytes,segment_index,segment,frame_in_segment,stack" };
        foreach (var b in big)
            bigRows.Add(Csv.Row(b.Ms, ThreadLabel(b.Thread), TypeName(b.Type), b.Size, b.Segment, b.After, b.Frame, FullStack(b.Stack)));
        File.WriteAllLines(Path.Combine(outFolder, "big.csv"), bigRows);
        Console.WriteLine($"trace: {big.Count} objects of at least {bigBytes} B in big.csv");

        // stacks.txt (--stacks-of=<text>): the whole stacks of the allocations in the segments whose type or allocating method
        // contains one of the texts (separated by |), the twenty biggest stacks of each text, for a site whose own frames do not
        // say what allocates below them
        if (args.Skip(2).FirstOrDefault(a => a.StartsWith("--stacks-of=", StringComparison.Ordinal)) is { } stacksArg)
        {
            var text = new StringBuilder();
            foreach (string wanted in stacksArg["--stacks-of=".Length..].Split('|'))
            {
                var byStack = new Dictionary<int, (long Count, long Bytes, string Type, string Segments)>();
                foreach (var (key, g) in groups)
                {
                    if (key.Segment < 0) continue;
                    string type = TypeName(key.Type);
                    if (!type.Contains(wanted, StringComparison.Ordinal) && !Site(key.Stack).Leaf.Contains(wanted, StringComparison.Ordinal)) continue;
                    var s = byStack.GetValueOrDefault(key.Stack, (0, 0, type, ""));
                    string segment = segments.FirstOrDefault(x => x.Index == key.Segment)?.Name ?? "?";
                    byStack[key.Stack] = (s.Count + g.Count, s.Bytes + g.Bytes, s.Type,
                        s.Segments.Contains(segment, StringComparison.Ordinal) ? s.Segments : (s.Segments.Length == 0 ? segment : s.Segments + " " + segment));
                }
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"== {wanted}: {byStack.Count} stacks")).AppendLine();
                foreach (var (stack, s) in byStack.OrderByDescending(p => p.Value.Bytes).Take(20))
                    text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{s.Bytes} B, {s.Count} objects, {s.Type}, in {s.Segments}"))
                        .AppendLine("    " + FullStack(stack).Replace(" <- ", "\n    <- ", StringComparison.Ordinal)).AppendLine();
                Console.WriteLine($"trace: {byStack.Count} stacks with \"{wanted}\"");
            }
            File.WriteAllText(Path.Combine(outFolder, "stacks.txt"), text.ToString());
        }
        Console.WriteLine($"trace: report in {outFolder} ({(DateTime.UtcNow - started).TotalSeconds:F0} s)");
        return 0;
    }
}
