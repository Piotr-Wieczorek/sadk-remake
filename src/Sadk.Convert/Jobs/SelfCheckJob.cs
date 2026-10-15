using Sadk.Formats.Settings;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Checks that belong to no single output (docs/remake/assets.md §4.2). The per-file checks are the readers
/// themselves (container CRCs, every <c>.KEX</c> and <c>.pfx</c> and map to its last byte); this job runs the settler palette
/// test vector: the first palette of a process for <c>bavarian_carrier</c> takes the variants of animation-models.md
/// §3.15 part 4. A failure fails the job, which the report lists.
/// </summary>
sealed class SelfCheckJob : ConversionJob
{
    public static readonly IJobFactory Factory = new SelfCheckFactory();

    static readonly int[] ExpectedVariants = { 15, 10, 14, 14, 3, 11, 11, 2, 1, 10, 0, 10, 14, 12, 2, 2 };

    SelfCheckJob(IReadOnlyList<string> dependencies) : base("selfcheck:settler-palette", Array.Empty<string>())
    {
        Dependencies = dependencies;
    }

    public override string Kind => "selfcheck";

    public override void Run(ConversionContext ctx)
    {
        var settings = GameSettings.Load(ctx.Install.Data);
        var colours = SettlerColours.Load(settings);
        var gen = new PaletteGenerator();
        gen.Build(colours, "bavarian_carrier");
        if (!gen.LastVariants.SequenceEqual(ExpectedVariants))
            throw new InvalidDataException($"settler palette: variants {string.Join(",", gen.LastVariants)}, expected {string.Join(",", ExpectedVariants)}");
    }

    sealed class SelfCheckFactory : IJobFactory
    {
        public IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed)
        {
            var deps = install.Files.Select(f => f.Path)
                .Where(p => p.StartsWith("game/character/", StringComparison.OrdinalIgnoreCase) && p.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .ToList();
            yield return new SelfCheckJob(deps);
        }
    }
}
