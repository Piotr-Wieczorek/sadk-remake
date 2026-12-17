using System.Diagnostics;

namespace Sadk.Tests.Mods;

/// <summary>
/// The SDK's <c>Mod.props</c> (shipped in the game's <c>sdk/</c> folder) copies a mod's <c>data/</c> (its data-stage Lua files,
/// mods.md §6.3) into the game's <c>mods/&lt;id&gt;/</c> with the rest of the mod.
/// </summary>
public sealed class SdkCopyTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-sdkcopy-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    // the configuration the tests (and with them the solution) were built in
#if DEBUG
    const string Configuration = "Debug";
#else
    const string Configuration = "Release";
#endif

    static string Repository()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Sdk", "example"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("src/Sdk/example");
    }

    [Heavy]
    [Fact]
    public void TheSdkCopiesTheModsDataFolderAndDropsAStaleFile()
    {
        var project = Path.Combine(Repository(), "src", "Sdk", "example", "Example.Tribe.csproj");
        var mod = Path.Combine(root, "mod");
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(mod, "data", "lib"));
        File.Copy(Path.Combine(Path.GetDirectoryName(project)!, "mod.xml"), Path.Combine(mod, "mod.xml"));
        File.WriteAllText(Path.Combine(mod, "data", "data.lua"), "-- the data stage");
        File.WriteAllText(Path.Combine(mod, "data", "lib", "helpers.lua"), "return {}");
        Directory.CreateDirectory(Path.Combine(game, "mods", "example.tribe", "data"));
        File.WriteAllText(Path.Combine(game, "mods", "example.tribe", "data", "old.lua"), "-- gone from the mod");

        // the copy target alone, after the solution's build of the example in the tests' own configuration (its assembly is there)
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var a in new[] { "msbuild", project, "-t:CopyModToGame", "-nologo", "-v:q", $"-p:ModRoot={mod}/", $"-p:GameFolder={game}", $"-p:Configuration={Configuration}" })
            start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, output);

        var copied = Path.Combine(game, "mods", "example.tribe");
        Assert.Equal("-- the data stage", File.ReadAllText(Path.Combine(copied, "data", "data.lua")));
        Assert.True(File.Exists(Path.Combine(copied, "data", "lib", "helpers.lua")));
        Assert.False(File.Exists(Path.Combine(copied, "data", "old.lua")));
        Assert.True(File.Exists(Path.Combine(copied, "mod.xml")));
    }
}
