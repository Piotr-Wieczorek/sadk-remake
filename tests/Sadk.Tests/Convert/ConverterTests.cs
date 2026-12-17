using Sadk.Convert;

namespace Sadk.Tests.Convert;

/// <summary>
/// The pipeline on a small fake installation: plan, run, record, start check, incremental run.
/// </summary>
public sealed class ConverterTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-conv-" + Guid.NewGuid().ToString("N"));
    string Install => Path.Combine(root, "install");
    string Output => Path.Combine(root, "out");

    public ConverterTests()
    {
        Write("game/settings/engine.ini", "[x]\r\na=1\r\n");
        Write("game/language/de/ui.txt", "key\tWärme\r\n", latin1: true);
        Write("game/settings/properties_filterlist.ini", "ignored");
        Write("game/sound/uiClick0.wav", "");
        File.WriteAllBytes(Path.Combine(Install, "data/game/sound/uiClick0.wav"), Sadk.Formats.Audio.WavFile.WritePcm16(new short[] { 1, -1, 2 }, 1, 44100));
    }

    void Write(string path, string text, bool latin1 = false)
    {
        var p = Path.Combine(Install, "data", path);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, latin1 ? System.Text.Encoding.Latin1.GetBytes(text) : System.Text.Encoding.UTF8.GetBytes(text));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    [Fact]
    public async Task FirstRunThenUpToDateThenOnlyTheChangedJob()
    {
        var install = Installation.Open(Install);
        Assert.Equal(CheckState.FirstStart, StartCheck.Run(install, Output).State);

        var result = await Converter.RunAsync(install, Output);
        // only the palette self-check fails: the fake installation has no settler settings
        Assert.Equal(new[] { "selfcheck:settler-palette" },
            ConversionRecord.Load(Output)!.Jobs.Where(j => j.Error is not null).Select(j => j.Name));
        Assert.Equal("Wärme", File.ReadAllText(Path.Combine(Output, "data/game/language/de/ui.txt")).Split('\t')[1].Trim());
        Assert.False(File.Exists(Path.Combine(Output, "data/game/settings/properties_filterlist.ini")));
        Assert.True(File.Exists(Path.Combine(Output, "conversion.json")));
        Assert.False(File.Exists(Path.Combine(Output, "conversion.journal")));

        // the failed job runs again at every start; nothing else does
        const string failing = "selfcheck:settler-palette";
        var check = StartCheck.Run(Installation.Open(Install), Output);
        Assert.Equal(CheckState.Stale, check.State);
        Assert.Equal(new[] { failing }, check.JobsToRun);
        Assert.StartsWith($"{failing}: failed last time", Assert.Single(check.Reasons));

        // a touched file with the same content stays valid; a changed one makes its job stale
        File.SetLastWriteTimeUtc(Path.Combine(Install, "data/game/settings/engine.ini"), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(new[] { failing }, StartCheck.Run(Installation.Open(Install), Output).JobsToRun);
        Write("game/language/de/ui.txt", "key\tKälte\r\n", latin1: true);
        check = StartCheck.Run(Installation.Open(Install), Output);
        Assert.Equal(CheckState.Stale, check.State);
        Assert.Equal(new[] { failing, "text:game/language/de/ui.txt" }, check.JobsToRun.Order(StringComparer.Ordinal));

        result = await Converter.RunAsync(Installation.Open(Install), Output, check.JobsToRun);
        Assert.Equal(2, result.Ran);
        Assert.Contains("Kälte", File.ReadAllText(Path.Combine(Output, "data/game/language/de/ui.txt")));
        Assert.Equal(new[] { failing }, StartCheck.Run(Installation.Open(Install), Output).JobsToRun);
    }

    /// <summary>
    /// A job that failed once (a full disk, a locked file) is stale at the next start, though its sources and its (empty)
    /// outputs are as recorded, and up to date once it succeeded.
    /// </summary>
    [Fact]
    public async Task AJobThatFailedOnceRunsAgainAndThenIsUpToDate()
    {
        await Converter.RunAsync(Installation.Open(Install), Output);
        const string job = "text:game/language/de/ui.txt";
        var record = ConversionRecord.Load(Output)!;
        var failed = record.Jobs.Single(j => j.Name == job);
        failed.Error = "disk full";
        failed.Outputs.Clear();
        record.Save(Output);

        var check = StartCheck.Run(Installation.Open(Install), Output);
        Assert.Contains(job, check.JobsToRun);
        Assert.Contains($"{job}: failed last time: disk full", check.Reasons);
        await Converter.RunAsync(Installation.Open(Install), Output, check.JobsToRun);
        Assert.Null(ConversionRecord.Load(Output)!.Jobs.Single(j => j.Name == job).Error);
        Assert.DoesNotContain(job, StartCheck.Run(Installation.Open(Install), Output).JobsToRun);
    }

    [Heavy]
    [Fact]
    public async Task ADeletedSourceRemovesItsOutputs()
    {
        await Converter.RunAsync(Installation.Open(Install), Output);
        File.Delete(Path.Combine(Install, "data/game/settings/engine.ini"));
        var check = StartCheck.Run(Installation.Open(Install), Output);
        Assert.Equal(CheckState.Stale, check.State);
        var result = await Converter.RunAsync(Installation.Open(Install), Output, check.JobsToRun);
        Assert.Equal(1, result.Removed);
        Assert.False(File.Exists(Path.Combine(Output, "data/game/settings/engine.ini")));
    }
}
