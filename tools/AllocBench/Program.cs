// The allocation bench's tools (docs/development.md "Allocation bench"):
//
//   AllocBench scan <assembly folder> <out.csv> [assembly name ...]
//       the static sites of the client assemblies that make managed garbage or may (Mono.Cecil, with file and line from the
//       portable PDBs beside the assemblies): newobj of reference types, newarr, box, the string to StringName and NodePath
//       conversions, Godot calls that return arrays, collections, strings or wrapper objects, Godot.Collections constructors,
//       Callable.From, calls through params Variant[]; and, beside the list, a Variant made from a value it keeps on the heap.
//       Default assemblies: Sadk.Client, Sadk.Presentation, Sadk.Game, Sadk.MainMenu, Sadk.MapEditor.
//
//   AllocBench finalizable <assembly folder> <out.txt>
//       every type of the folder's assemblies with a finalizer of its own or inherited, one full name a line
//   AllocBench trace <file.nettrace> <out folder> [--symbols=<folder>] [--big=<bytes>] [--stacks-of=<text>|<text>...]
//       the report over a trace of an --alloc-bench run made with the sampled allocation events (every allocation, both
//       keywords on): bytes and counts by segment, thread, type and the first frame in the game's own code, per frame of the
//       main thread, the collections, and the calibration against the bench's byte counters. Writes segments.csv, sites.csv,
//       detail.csv, lines.csv, worst-frames.csv, big.csv, frames.csv, threads.csv and summary.txt (stacks.txt with
//       --stacks-of) into the folder; the trace's .etlx is made there once and kept.

return args.Length switch
{
    > 0 when args[0] == "scan" => Scan.Run(args[1..]),
    > 0 when args[0] == "trace" => TraceReport.Run(args[1..]),
    > 0 when args[0] == "finalizable" => Scan.Finalizable(args[1..]),
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("usage: AllocBench scan <assembly folder> <out.csv> [assembly ...] | AllocBench finalizable <assembly folder> <out.txt> | AllocBench trace <file.nettrace> <out folder> [--symbols=<folder>] [--big=<bytes>] [--stacks-of=<text>|<text>...]");
    return 2;
}

/// <summary>
/// CSV fields as the tools write them: quoted when they hold a comma, a quote or a line break.
/// </summary>
static class Csv
{
    public static string Field(string? s)
    {
        s ??= "";
        return s.IndexOfAny([',', '"', '\n', '\r']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>
    /// A source path as the build recorded it (the export's scratch copy), from its <c>src/</c> or <c>tools/</c> on, as the
    /// repository has it.
    /// </summary>
    static readonly string[] Roots = { "/src/", "/tools/", "/tests/" };

    public static string RepoPath(string path)
    {
        path = path.Replace('\\', '/');
        foreach (var root in Roots)
            if (path.LastIndexOf(root, StringComparison.Ordinal) is var i and >= 0) return path[(i + 1)..];
        return path;
    }

    public static string Row(params object?[] fields) =>
        string.Join(",", fields.Select(f => f switch
        {
            null => "",
            double d => d.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            float x => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            IFormattable v => Field(v.ToString(null, System.Globalization.CultureInfo.InvariantCulture)),
            _ => Field(f.ToString()),
        }));
}
