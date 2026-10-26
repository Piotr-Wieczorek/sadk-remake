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

        var check = StartCheck.Run(Installation.Open(Install), Output);
        Assert.Equal(CheckState.UpToDate, check.State);

        // a touched file with the same content stays valid; a changed one makes its job stale
        File.SetLastWriteTimeUtc(Path.Combine(Install, "data/game/settings/engine.ini"), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(CheckState.UpToDate, StartCheck.Run(Installation.Open(Install), Output).State);
        Write("game/language/de/ui.txt", "key\tKälte\r\n", latin1: true);
        check = StartCheck.Run(Installation.Open(Install), Output);
        Assert.Equal(CheckState.Stale, check.State);
        Assert.Equal(new[] { "text:game/language/de/ui.txt" }, check.JobsToRun);

        result = await Converter.RunAsync(Installation.Open(Install), Output, check.JobsToRun);
        Assert.Equal(1, result.Ran);
        Assert.Contains("Kälte", File.ReadAllText(Path.Combine(Output, "data/game/language/de/ui.txt")));
        Assert.Equal(CheckState.UpToDate, StartCheck.Run(Installation.Open(Install), Output).State);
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
