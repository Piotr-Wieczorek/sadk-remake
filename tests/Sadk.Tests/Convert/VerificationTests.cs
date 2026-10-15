using Sadk.Convert;
using Sadk.Convert.Reference;

namespace Sadk.Tests.Convert;

/// <summary>
/// The comparison of an installation with a reference edition, on a small fake installation.
/// </summary>
public sealed class VerificationTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-verify-" + Guid.NewGuid().ToString("N"));
    string Install => Path.Combine(root, "install");
    string Output => Path.Combine(root, "out");

    public VerificationTests()
    {
        Write("game/settings/engine.ini", "[x]\r\na=1\r\n");
        Write("game/settings/network.ini", "[Lobby]\r\npatchlevel = 9212\r\n");
        Write("game/scripts/properties/data.lua", "x = 1\r\n");
        Write("game/language/de/ui.txt", "key\tvalue\r\n");
        Write("game/settings/properties_filterlist.ini", "ignored");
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

    static Dictionary<string, string> Hashes(Installation install) => install.Files.ToDictionary(f => f.Path, f =>
    {
        using var s = File.OpenRead(install.FullPath(f.Path));
        return System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s)).ToLowerInvariant();
    });

    [Fact]
    public void AnUnmodifiedInstallationHasNoDifferences()
    {
        var install = Installation.Open(Install);
        var edition = ReferenceEdition.Create(install, "test", "test", Array.Empty<(string, string)>());
        var v = InstallVerification.Run(install, Hashes(install), new[] { edition });
        Assert.Equal("test", v.Edition);
        Assert.Empty(v.Differences);
        Assert.True(v.ContentIsOriginal);
        Assert.True(v.SimulationIsOriginal);
        Assert.False(v.HasWarnings);
    }

    [Fact]
    public void ChangedMissingAndAddedFilesAreListedIgnoredOnesAreNot()
    {
        var edition = ReferenceEdition.Create(Installation.Open(Install), "test", "test", Array.Empty<(string, string)>());
        Write("game/scripts/properties/data.lua", "x = 2\r\n");                  // changed, decides the rules
        File.Delete(Path.Combine(Install, "data/game/settings/engine.ini"));      // missing
        Write("game/language/de/extra.txt", "a\tb\r\n");                          // added
        Write("game/settings/properties_filterlist.ini", "changed but ignored");
        var install = Installation.Open(Install);
        var v = InstallVerification.Run(install, Hashes(install), new[] { edition });
        Assert.Equal(new[]
        {
            "added: game/language/de/extra.txt",
            "changed: game/scripts/properties/data.lua (simulation)",
            "missing: game/settings/engine.ini",
        }, v.Differences.Select(d => d.ToString()));
        Assert.False(v.ContentIsOriginal);
        Assert.False(v.SimulationIsOriginal);
    }

    [Fact]
    public void APresentationChangeKeepsTheSimulationHash()
    {
        var edition = ReferenceEdition.Create(Installation.Open(Install), "test", "test", Array.Empty<(string, string)>());
        Write("game/language/de/ui.txt", "key\tother\r\n");
        var install = Installation.Open(Install);
        var v = InstallVerification.Run(install, Hashes(install), new[] { edition });
        Assert.False(v.ContentIsOriginal);
        Assert.True(v.SimulationIsOriginal);
    }

    [Fact]
    public void ReferenceEditionsRoundTrip()
    {
        var edition = ReferenceEdition.Create(Installation.Open(Install), "test", "test", Array.Empty<(string, string)>());
        var bytes = edition.Write();
        Assert.Equal(bytes, edition.Write());
        var back = ReferenceEdition.Read(new MemoryStream(bytes));
        Assert.Equal(edition.Files, back.Files);
        Assert.Equal("9212", back.PatchLevel);
    }

    [Fact]
    public async Task AcceptedDifferencesAreNotAskedAgain()
    {
        await Converter.RunAsync(Installation.Open(Install), Output);
        var record = ConversionRecord.Load(Output)!;
        Assert.NotNull(record.Verification);
        Assert.True(record.Verification!.HasWarnings);   // no built-in edition knows this fake installation
        Assert.False(record.DifferencesSettled);
        Converter.AcceptDifferences(Output);
        Assert.True(Converter.Reverify(Installation.Open(Install), Output)!.DifferencesSettled);
    }

    [Fact]
    public void OtherDifferencesGiveAnotherHash()
    {
        var edition = ReferenceEdition.Create(Installation.Open(Install), "test", "test", Array.Empty<(string, string)>());
        Write("game/language/de/ui.txt", "key	first\r\n");
        var install = Installation.Open(Install);
        var first = InstallVerification.Run(install, Hashes(install), new[] { edition }).DifferenceHash;
        Write("game/language/de/ui.txt", "key	second\r\n");
        Assert.NotEqual(first, InstallVerification.Run(install, Hashes(install), new[] { edition }).DifferenceHash);   // the same file, other content
        Write("game/settings/engine.ini", "[x]\r\na=2\r\n");
        Assert.NotEqual(first, InstallVerification.Run(install, Hashes(install), new[] { edition }).DifferenceHash);
    }
}
