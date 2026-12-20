using System.Diagnostics;

namespace Sadk.Tests.Mods;

/// <summary>
/// The SDK's <c>Mod.props</c> (shipped in the game's <c>sdk/</c> folder), the one set of build rules of every mod (mods.md §11,
/// mod-api.md M13): it copies a mod's <c>data/</c> (its data-stage Lua files, mods.md §6.3) into the game's
/// <c>mods/&lt;id&gt;/</c> with the rest of the mod, a mod that ships with the game (<c>src/Mods</c>) as much as the SDK's example;
/// a mod of data alone (<c>ModHasCode</c> false) is copied without a <c>bin/</c>; a project in a folder of the game's
/// <c>mods/</c> (beside a source mod's files) is the game's copy already and copies nothing.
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
        MsBuild(project, "-t:CopyModToGame", $"-p:ModRoot={mod}/", $"-p:GameFolder={game}", $"-p:Configuration={Configuration}");

        var copied = Path.Combine(game, "mods", "example.tribe");
        Assert.Equal("-- the data stage", File.ReadAllText(Path.Combine(copied, "data", "data.lua")));
        Assert.True(File.Exists(Path.Combine(copied, "data", "lib", "helpers.lua")));
        Assert.False(File.Exists(Path.Combine(copied, "data", "old.lua")));
        Assert.True(File.Exists(Path.Combine(copied, "mod.xml")));
    }

    /// <summary>
    /// A mod that ships with the game imports the same file: its definitions, its data stage and its assembly land in the game's
    /// <c>mods/&lt;id&gt;/</c> as the example's do.
    /// </summary>
    [Heavy]
    [Fact]
    public void AShippedModIsCopiedByTheSameRules()
    {
        var project = Path.Combine(Repository(), "src", "Mods", "BalancePatch", "BalancePatch.csproj");
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(game);
        MsBuild(project, "-t:CopyModToGame", $"-p:GameFolder={game}", $"-p:Configuration={Configuration}");

        var copied = Path.Combine(game, "mods", "balance-patch");
        Assert.True(File.Exists(Path.Combine(copied, "mod.xml")));
        Assert.True(File.Exists(Path.Combine(copied, "defs", "gatherers.xml")));
        Assert.True(File.Exists(Path.Combine(copied, "data", "data-updates.lua")));
        Assert.True(File.Exists(Path.Combine(copied, "bin", "BalancePatch.dll")));
    }

    /// <summary>
    /// A mod of data alone: a project that sets <c>ModHasCode</c> false copies its folders, <c>scripts/</c> (the Lua libraries
    /// map scripts require) among them, and the <c>bin/</c> of an older build of it goes from the game's copy.
    /// </summary>
    [Heavy]
    [Fact]
    public void AModOfDataAloneShipsNoAssembly()
    {
        var mod = Path.Combine(root, "datamod");
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(mod, "defs"));
        Directory.CreateDirectory(Path.Combine(mod, "scripts"));
        File.WriteAllText(Path.Combine(mod, "mod.xml"), """<Mod id="datamod" version="1.0.0" />""");
        File.WriteAllText(Path.Combine(mod, "defs", "things.xml"), "<Defs/>");
        File.WriteAllText(Path.Combine(mod, "scripts", "lib.lua"), "return {}");
        var project = WriteProject(mod, "datamod", "<ModHasCode>false</ModHasCode><ModUsesGodot>false</ModUsesGodot>");
        Directory.CreateDirectory(Path.Combine(game, "mods", "datamod", "bin"));
        File.WriteAllText(Path.Combine(game, "mods", "datamod", "bin", "Old.dll"), "");

        MsBuild(project, "-t:CopyModToGame", $"-p:GameFolder={game}");

        var copied = Path.Combine(game, "mods", "datamod");
        Assert.True(File.Exists(Path.Combine(copied, "mod.xml")));
        Assert.True(File.Exists(Path.Combine(copied, "defs", "things.xml")));
        Assert.True(File.Exists(Path.Combine(copied, "scripts", "lib.lua")));
        Assert.False(Directory.Exists(Path.Combine(copied, "bin")));
    }

    /// <summary>
    /// A project in a folder of the game's <c>mods/</c> (a source mod's folder, kept for the editor) is the game's copy: its
    /// build copies nothing, unless it asks to.
    /// </summary>
    [Heavy]
    [Fact]
    public void AProjectInTheGamesModsFolderCopiesNothing()
    {
        var game = Path.Combine(root, "game");
        var mod = Path.Combine(game, "mods", "inplace");
        Directory.CreateDirectory(mod);
        var inGame = WriteProject(mod, "inplace", "<ModUsesGodot>false</ModUsesGodot>");
        var elsewhere = WriteProject(Path.Combine(root, "elsewhere"), "elsewhere", "<ModUsesGodot>false</ModUsesGodot>");

        Assert.Equal("false", MsBuild(inGame, "-getProperty:CopyModToGame", $"-p:GameFolder={game}").Trim());
        Assert.Equal("true", MsBuild(elsewhere, "-getProperty:CopyModToGame", $"-p:GameFolder={game}").Trim());
    }

    /// <summary>
    /// A mod's project outside the repository that imports the repository's <c>src/Sdk/Mod.props</c>, as a mod author's imports
    /// the game's <c>sdk/Mod.props</c>.
    /// </summary>
    static string WriteProject(string folder, string id, string properties)
    {
        Directory.CreateDirectory(folder);
        var props = Path.Combine(Repository(), "src", "Sdk", "Mod.props");
        var path = Path.Combine(folder, id + ".csproj");
        File.WriteAllText(path, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><ModId>{id}</ModId>{properties}</PropertyGroup>
              <Import Project="{props}" />
            </Project>
            """);
        return path;
    }

    /// <summary>
    /// Runs <c>dotnet msbuild</c> over <paramref name="project"/> and returns its output; a failure fails the test with it.
    /// </summary>
    static string MsBuild(string project, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var a in new[] { "msbuild", project, "-nologo", "-v:q" }.Concat(arguments)) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var stderr = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, output + stderr.Result);
        return output;
    }
}
