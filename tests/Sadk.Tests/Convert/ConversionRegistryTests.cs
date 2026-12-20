using Sadk.Convert;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Convert;

/// <summary>
/// The conversion's open registry (<see cref="ConversionRegistry"/>, docs/remake/assets.md §4.2): the engine's kinds as the
/// closed table had them, a mod's kind claiming after them into its own folder, the record's owners, and the start check
/// that leaves a mod's jobs alone when the mod is not there.
/// </summary>
public sealed class ConversionRegistryTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-convreg-" + Guid.NewGuid().ToString("N"));
    string Install => Path.Combine(root, "install");
    string Output => Path.Combine(root, "out");

    public ConversionRegistryTests()
    {
        Write("game/settings/engine.ini", "[x]\r\na=1\r\n");
        Write("game/language/de/ui.txt", "key\tvalue\r\n");
        Write("tools/presets/one.lep", "preset one");   // the engine ignores it
        Write("tools/notes/two.note", "note two");      // no kind of the engine takes it
        Write("tools/notes/old.bak", "a backup");
    }

    void Write(string path, string text)
    {
        var p = Path.Combine(Install, "data", path);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    /// <summary>
    /// The engine's kinds in the closed table's claim order with the versions it gave them, its ignore rules, and the
    /// registry made from an empty scope equal to the base one.
    /// </summary>
    [Fact]
    public void TheEnginesKindsAreTheTablesInClaimOrderWithTheirVersions()
    {
        var expected = new (string, int)[]
        {
            ("map", 3), ("font", 2), ("texture", 3), ("image", 1), ("model", 1), ("sound", 1), ("text", 1), ("effect", 1),
            ("npc", 1), ("xml", 1), ("copy", 1), ("lua", 1), ("selfcheck", 1),
        };
        Assert.Equal(expected, ConversionRegistry.Base.Kinds.Select(k => (k.Kind.Name, k.Kind.Version)));
        Assert.All(ConversionRegistry.Base.Kinds, k => Assert.Equal(EngineIds.Owner, k.Owner));
        Assert.Equal(19, ConversionRegistry.Base.Ignored.Count);
        Assert.Equal(new[] { EngineIds.Owner }, ConversionRegistry.Base.Owners);
        using var scope = new RegistrySet("test");
        Assert.Equal(ConversionRegistry.Base.Kinds, ConversionRegistry.Of(scope).Kinds);
        Assert.True(new IgnoreRule("uninstall/*", "x").Matches("uninstall/pics/a.bmp"));
        Assert.True(new IgnoreRule("*.LEP", "x").Matches("tools/presets/one.lep"));
        Assert.False(new IgnoreRule("game/language/*/info.txt", "x").Matches("game/language/de/fonts/info.txt"));
    }

    sealed class NoteJob : ConversionJob
    {
        public NoteJob(string path) : base("testmod.notes:" + path, new[] { path }) { }
        public override string Kind => "testmod.notes";
        public override void Run(ConversionContext ctx) =>
            ctx.Write(this, "mods/testmod/" + Sources[0] + ".txt", System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(ctx.Read(Sources[0])).ToUpperInvariant()));
    }

    const string Failing = "selfcheck:settler-palette";

    static ConversionKind Notes(int version) =>
        new("testmod.notes", version, new PerFileFactory(p => PerFileFactory.HasExtension(p, ".note", ".lep", ".bak"), (_, p) => new NoteJob(p)));

    /// <summary>
    /// A mod's kind claims after the engine's, from what they left and from what the engine's rules took out, less what its
    /// own rules take; its outputs go to its folder and its jobs carry its owner. A run and a check without the mod leave its
    /// jobs as they are; with it, the second run converts nothing; its version raised makes its jobs stale and no other.
    /// </summary>
    [Fact]
    public async Task AModsKindConvertsIntoItsFolderAndIsLeftAloneWithoutTheMod()
    {
        using var scope = new RegistrySet("test");
        var kind = scope.Register(ConversionKinds.Registry, "testmod.notes", Notes(1), "testmod");
        scope.Register(ConversionKinds.Ignored, "testmod.backups", new IgnoreRule("*.bak", "backups"), "testmod");
        var install = Installation.Open(Install);
        var withMod = ConversionRegistry.Of(scope);
        Assert.Equal("testmod", withMod.Find("testmod.notes")!.Owner);
        var report = new ConversionReport();
        var plan = Converter.Plan(install, report, withMod);
        Assert.Equal(new[] { "testmod.notes:tools/notes/two.note", "testmod.notes:tools/presets/one.lep" },
            plan.Where(j => j.Owner == "testmod").Select(j => j.Name).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "tools/notes/old.bak (backups; testmod)" }, report.Topics.Single(t => t.Topic == "not converted: ignored").Lines);
        Assert.DoesNotContain(report.Topics, t => t.Topic == "not converted: no converter");
        // the base plan is the same jobs as without any registry
        Assert.Equal(Converter.Plan(install).Select(j => j.Name), plan.Where(j => j.Owner == EngineIds.Owner).Select(j => j.Name));

        await Converter.RunAsync(install, Output, registry: withMod);
        var upper = Path.Combine(ConversionRegistry.OwnerFolder(Output, "testmod"), "mods/testmod/tools/notes/two.note.txt");
        Assert.Equal("NOTE TWO", File.ReadAllText(upper));
        Assert.False(File.Exists(Path.Combine(Output, "data/mods/testmod/tools/notes/two.note.txt")));
        var record = ConversionRecord.Load(Output)!;
        var job = record.Jobs.Single(j => j.Name == "testmod.notes:tools/notes/two.note");
        Assert.Equal("testmod", job.Owner);
        Assert.Equal(1, job.Version);
        Assert.Equal("mods/testmod/mods/testmod/tools/notes/two.note.txt", Assert.Single(job.Outputs).Path);
        Assert.Null(record.Jobs.Single(j => j.Name == "copy:game/settings/engine.ini").Owner);
        Assert.Equal(1, record.KindVersions["testmod.notes"]);

        // up to date with and without the mod (but for the palette check, which fails on a fake installation every time); a
        // run without it keeps its jobs and outputs
        Assert.Equal(new[] { Failing }, StartCheck.Run(Installation.Open(Install), Output, withMod).JobsToRun);
        Assert.Equal(new[] { Failing }, StartCheck.Run(Installation.Open(Install), Output).JobsToRun);
        var again = await Converter.RunAsync(Installation.Open(Install), Output, StartCheck.Run(Installation.Open(Install), Output, withMod).JobsToRun, registry: withMod);
        Assert.Equal(1, again.Ran);
        Assert.Equal(0, again.Removed);
        var full = await Converter.RunAsync(Installation.Open(Install), Output);
        Assert.Equal(0, full.Removed);
        Assert.True(File.Exists(upper));
        Assert.Contains(ConversionRecord.Load(Output)!.Jobs, j => j.Owner == "testmod");
        Assert.Equal(1, ConversionRecord.Load(Output)!.KindVersions["testmod.notes"]);
        Assert.Equal(new[] { Failing }, StartCheck.Run(Installation.Open(Install), Output, withMod).JobsToRun);

        // the mod's version raised: its jobs and no other
        kind.Dispose();
        scope.Register(ConversionKinds.Registry, "testmod.notes", Notes(2), "testmod");
        var check = StartCheck.Run(Installation.Open(Install), Output, ConversionRegistry.Of(scope));
        Assert.Equal(new[] { Failing, "testmod.notes:tools/notes/two.note", "testmod.notes:tools/presets/one.lep" }, check.JobsToRun.Order(StringComparer.Ordinal));
        Assert.Contains("testmod.notes:tools/notes/two.note: testmod.notes converter version 1 → 2", check.Reasons);

        // the mod loaded without its kind: its jobs are gone, and so are their outputs
        scope.RemoveOwner("testmod");
        var without = ConversionRegistry.Of(scope, new[] { "testmod" });
        check = StartCheck.Run(Installation.Open(Install), Output, without);
        Assert.Equal(CheckState.Stale, check.State);
        var removed = await Converter.RunAsync(Installation.Open(Install), Output, check.JobsToRun, registry: without);
        Assert.Equal(2, removed.Removed);
        Assert.False(File.Exists(upper));
        Assert.DoesNotContain(ConversionRecord.Load(Output)!.Jobs, j => j.Owner == "testmod");
    }

    /// <summary>
    /// A mod's kind under the name of an engine's kind is left out (the engine's kinds are fixed), and a factory that makes a
    /// job of another kind than its own fails the plan.
    /// </summary>
    [Fact]
    public void AKindUnderAnEnginesNameIsLeftOutAndAFactoryMakesItsOwnKindOnly()
    {
        using var scope = new RegistrySet("test");
        scope.Register(ConversionKinds.Registry, "texture", new ConversionKind("texture", 9, Notes(1).Factory), "testmod");
        var registry = ConversionRegistry.Of(scope);
        Assert.Equal(3, registry.Version("texture"));
        Assert.Contains(registry.Problems, p => p.Contains("texture of testmod"));
        scope.RemoveOwner("testmod");
        scope.Register(ConversionKinds.Registry, "testmod.wrong", new ConversionKind("testmod.wrong", 1, Notes(1).Factory), "testmod");
        var e = Assert.Throws<InvalidOperationException>(() => Converter.Plan(Installation.Open(Install), registry: ConversionRegistry.Of(scope)));
        Assert.Contains("testmod.wrong of testmod made the job", e.Message);
    }
}
