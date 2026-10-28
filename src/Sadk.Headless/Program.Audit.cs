using System.Diagnostics;
using Sadk.Audit;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// <c>audit [--repo=&lt;folder&gt;] [--out=&lt;file&gt;] [--format=md|json]</c>: the accessibility audit over the
    /// repository's sources (Sadk.Audit): where the base game does something a mod could not. The repository is the one
    /// that holds the running program unless --repo names another; its projects must have been built once.
    /// </summary>
    static int AuditCommand(Dictionary<string, string> opts)
    {
        var repo = opts.GetValueOrDefault("repo") is { Length: > 0 } r ? r : RepositoryRoot();
        var format = opts.GetValueOrDefault("format") is { Length: > 0 } f ? f : "md";
        if (format is not ("md" or "json")) return Usage();
        var clock = Stopwatch.StartNew();
        var result = Sadk.Audit.Audit.Run(AuditWorkspace.Load(repo));
        var text = format == "json" ? AuditReport.Json(result) : AuditReport.Markdown(result);
        if (opts.GetValueOrDefault("out") is { Length: > 0 } path)
        {
            File.WriteAllText(path, text);
            Console.WriteLine($"audit of {repo}: {result.Findings.Count} findings in {clock.Elapsed.TotalSeconds:0.0} s, written to {path}");
            foreach (var c in result.Findings.GroupBy(x => x.Category).OrderBy(g => g.Key))
                Console.WriteLine($"  {AuditReport.Title(c.Key)}: {c.Count()}");
        }
        else
        {
            Console.Write(text);
        }
        return 0;
    }

    /// <summary>
    /// The repository the program was built in: the first folder above it that holds <c>Sadk.sln</c>.
    /// </summary>
    static string RepositoryRoot()
    {
        for (var dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (File.Exists(Path.Combine(dir, "Sadk.sln"))) return dir;
        }
        throw new DirectoryNotFoundException("no repository above the program: pass --repo=<folder that holds Sadk.sln>");
    }
}
