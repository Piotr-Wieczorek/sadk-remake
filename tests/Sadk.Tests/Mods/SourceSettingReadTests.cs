using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The game's analyzers over a source mod (docs/remake/mods.md §6.2, §7.5): the game runs <c>sdk/analyzers/Sadk.Analyzers.dll</c>
/// over every part as the SDK's <c>Mod.props</c> runs it over a built mod, so a simulation part that reads a setting by its name
/// is refused (SADK1003), a client part may, and the open-by-default rule (core.game's own, SADK1001) checks neither.
/// </summary>
public sealed class SourceSettingReadTests : IDisposable
{
    readonly string cache = Path.Combine(Path.GetTempPath(), $"sadk-source-settings-{Environment.ProcessId}-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(cache)) Directory.Delete(cache, true);
    }

    const string Reader = """
        using Sadk.Engine.Mods;

        namespace Reader;

        public sealed class Depth
        {
            public int Of(ModSettings s) => s.Get<int>("reader.depth");

            // S 00401000: a private method citing the original, which only core.game's own rule closes
            static int Cited() => 1;
        }
        """;

    SourceBuild Build(bool client)
    {
        var compiler = new SourceCompiler(cache, generators: new[] { typeof(Sadk.Analyzers.SettingReadAnalyzer).Assembly.Location });
        return compiler.Build("reader", new SourcePart(client ? "Reader.View" : "Reader", "src/"),
            new[] { ("src/Depth.cs", System.Text.Encoding.UTF8.GetBytes(Reader)) }, compiler.EngineReferences(client), client);
    }

    [Fact]
    public void ASimulationPartThatReadsASettingByItsNameIsRefused()
    {
        var build = Build(client: false);
        Assert.False(build.Succeeded);
        Assert.Contains(build.Diagnostics, d => d.Message.StartsWith("error SADK1003", StringComparison.Ordinal));
        Assert.DoesNotContain(build.Diagnostics, d => d.Message.Contains("SADK1001", StringComparison.Ordinal));
    }

    [Fact]
    public void AClientPartMay()
    {
        var build = Build(client: true);
        Assert.True(build.Succeeded, string.Join("\n", build.Diagnostics));
        Assert.DoesNotContain(build.Diagnostics, d => d.Message.Contains("SADK10", StringComparison.Ordinal));
    }
}
