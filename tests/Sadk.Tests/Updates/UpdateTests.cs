using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Sadk.Engine.Updates;

namespace Sadk.Tests.Updates;

/// <summary>
/// A release's updates (docs/development.md "Releases"): the release a game folder is (<c>build.json</c>), GitHub's release
/// object, the download's checks, the archives, and the install over a game folder that keeps the player's files.
/// </summary>
public sealed class UpdateTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("sadk-update-");

    public void Dispose() => dir.Delete(true);

    string At(params string[] parts) => Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());

    const string BuildJson = """
        {"repository":"S2-modders/sadk-remake","tag":"v0.3.1-1f1b0c94","commit":"1f1b0c94","built":"2026-12-15T09:30:25Z","asset":"windows-x86_64.zip"}
        """;

    static string ReleaseJson(string tag, string published) => $$"""
        {"tag_name":"{{tag}}","published_at":"{{published}}","html_url":"https://github.com/S2-modders/sadk-remake/releases/tag/{{tag}}",
         "body":"Map editor: sea routes run straight\n\nMore lines.\n\n---\nUnpack the archive anywhere.",
         "assets":[
           {"name":"sadk-remake-0.3.2-aaaaaaaa-linux-x86_64.tar.gz","browser_download_url":"https://github.com/o/r/l.tar.gz","size":10,"digest":"sha256:00"},
           {"name":"sadk-remake-0.3.2-aaaaaaaa-windows-x86_64.zip","browser_download_url":"https://github.com/o/r/w.zip","size":20,"digest":"sha256:ABCDEF"},
           {"name":"sadk-remake-0.3.2-aaaaaaaa-macos-universal.zip","browser_download_url":"http://example.com/m.zip","size":30}
         ]}
        """;

    static GameBuild Build => GameBuild.Parse(BuildJson)!;

    [Fact]
    public void BuildJsonNamesTheReleaseAndWhereNewerOnesAre()
    {
        Assert.Equal(new GameBuild("S2-modders/sadk-remake", "v0.3.1-1f1b0c94", "1f1b0c94", new DateTimeOffset(2026, 12, 15, 9, 30, 25, TimeSpan.Zero),
            "windows-x86_64.zip"), Build);
        Assert.Equal("1f1b0c94", (Build with { Commit = "1f1b0c94aa55" }).ShortCommit);
        Assert.Equal("", (Build with { Commit = "" }).ShortCommit);
        File.WriteAllText(At(GameBuild.FileName), BuildJson);
        Assert.Equal(Build, GameBuild.Load(dir.FullName));
        // a game folder without one is no release; a repository that is not owner/name, a missing field, no JSON: none either
        Assert.Null(GameBuild.Load(At("nowhere")));
        Assert.Null(GameBuild.Parse(BuildJson.Replace("S2-modders/sadk-remake", "x/y/../z?")));
        Assert.Null(GameBuild.Parse(BuildJson.Replace("\"asset\"", "\"other\"")));
        Assert.Null(GameBuild.Parse("not json"));
    }

    [Fact]
    public void AReleaseIsNewerWithAnotherTagPublishedAfterTheBuild()
    {
        Assert.True(GameRelease.Parse(ReleaseJson("v0.3.2-aaaaaaaa", "2026-12-16T10:00:00Z"))!.IsNewerThan(Build));
        // the build's own release (published just after the workflow packed it), and an older one still marked the latest
        Assert.False(GameRelease.Parse(ReleaseJson("v0.3.1-1f1b0c94", "2026-12-15T09:31:00Z"))!.IsNewerThan(Build));
        Assert.False(GameRelease.Parse(ReleaseJson("v0.3.0-bbbbbbbb", "2026-12-01T10:00:00Z"))!.IsNewerThan(Build));
    }

    [Fact]
    public void AReleaseOffersEachPlatformItsArchiveOverHttpsOnly()
    {
        var release = GameRelease.Parse(ReleaseJson("v0.3.2-aaaaaaaa", "2026-12-16T10:00:00Z"))!;
        var asset = release.AssetFor(Build)!;
        Assert.Equal("sadk-remake-0.3.2-aaaaaaaa-windows-x86_64.zip", asset.Name);
        Assert.Equal(20, asset.Size);
        Assert.Equal("abcdef", asset.Sha256);
        Assert.Null(release.AssetFor(Build with { Asset = "macos-universal.zip" }));   // offered over plain http: left out
        Assert.Equal("Map editor: sea routes run straight", release.Summary);
        Assert.Null(GameRelease.Parse("""{"tag_name":"v1"}"""));
    }

    [Fact]
    public async Task ADownloadIsCheckedForItsSizeAndDigest()
    {
        var bytes = Encoding.UTF8.GetBytes("the archive's bytes");
        var sha = System.Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var http = new HttpClient(new Serve(bytes));
        var file = At("a.zip");
        var reports = new List<long>();
        await GameReleases.DownloadAsync(http, new ReleaseAsset("a.zip", new Uri("https://example.com/a.zip"), bytes.Length, sha), file,
            new SyncProgress(reports), CancellationToken.None);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(bytes.Length, reports.Last());

        var wrongDigest = new ReleaseAsset("a.zip", new Uri("https://example.com/a.zip"), bytes.Length, new string('0', 64));
        await Assert.ThrowsAsync<InvalidDataException>(() => GameReleases.DownloadAsync(http, wrongDigest, file, null, CancellationToken.None));
        Assert.False(File.Exists(file));
        var wrongSize = new ReleaseAsset("a.zip", new Uri("https://example.com/a.zip"), bytes.Length + 1, null);
        await Assert.ThrowsAsync<InvalidDataException>(() => GameReleases.DownloadAsync(http, wrongSize, file, null, CancellationToken.None));
    }

    [Theory]
    [InlineData("game.zip")]
    [InlineData("game.tar.gz")]
    public void UnpackingGivesTheOneGameFolderWithItsExecutableStillOne(string name)
    {
        var archive = At(name);
        const UnixFileMode executable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead
            | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        if (name.EndsWith(".zip"))
        {
            using var zip = ZipFile.Open(archive, ZipArchiveMode.Create);
            var entry = zip.CreateEntry("SAdK Remake/SAdK_Remake.x86_64");
            entry.ExternalAttributes = (0b1000 << 12 | (int)executable) << 16;   // a regular file, rwxr-xr-x, as zip writes it
            using (var w = new StreamWriter(entry.Open())) w.Write("elf");
            using (var w = new StreamWriter(zip.CreateEntry("SAdK Remake/engine/a.txt").Open())) w.Write("a");
        }
        else
        {
            using var file = File.Create(archive);
            using var gzip = new GZipStream(file, CompressionLevel.Fastest);
            using var tar = new TarWriter(gzip);
            tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "SAdK Remake/") { Mode = executable });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "SAdK Remake/SAdK_Remake.x86_64")
                { Mode = executable, DataStream = new MemoryStream(Encoding.UTF8.GetBytes("elf")) });
        }
        var game = GameInstall.Unpack(archive, At("new"));
        Assert.Equal(At("new", "SAdK Remake"), game);
        Assert.Equal("elf", File.ReadAllText(Path.Combine(game, "SAdK_Remake.x86_64")));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(Path.Combine(game, "SAdK_Remake.x86_64")).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public void TheDownloadMarkComesOffEveryEntryOfTheGameFolder()
    {
        // what macOS's mark would sit on in a macOS game folder: the bundle, its executable, a hidden entry, the folders beside it
        var root = At("new");
        string[] folders =
        {
            "SAdK Remake", "SAdK Remake/SAdK Remake.app", "SAdK Remake/SAdK Remake.app/Contents",
            "SAdK Remake/SAdK Remake.app/Contents/MacOS", "SAdK Remake/SAdK Remake.app/Contents/_CodeSignature", "SAdK Remake/engine",
        };
        string[] files =
        {
            "SAdK Remake/SAdK Remake.app/Contents/MacOS/SAdK Remake", "SAdK Remake/SAdK Remake.app/Contents/_CodeSignature/CodeResources",
            "SAdK Remake/.hidden", "SAdK Remake/engine/a.txt", "SAdK Remake/build.json",
        };
        foreach (var f in folders) Directory.CreateDirectory(Path.Combine(root, f));
        foreach (var f in files) File.WriteAllText(Path.Combine(root, f), "x");
        var cleared = new List<string>();
        GameInstall.ClearQuarantine(root, cleared.Add);
        Assert.Equal(folders.Concat(files).Select(e => Path.Combine(root, e.Replace('/', Path.DirectorySeparatorChar))).Append(root).Order(StringComparer.Ordinal),
            cleared.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnArchiveWithoutOneGameFolderIsRefused()
    {
        var archive = At("loose.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            zip.CreateEntry("a.txt");
            zip.CreateEntry("b/c.txt");
        }
        Assert.Throws<InvalidDataException>(() => GameInstall.Unpack(archive, At("new")));
    }

    // the old game folder: the old build's files and mods, a retired mod, and the player's settings, profiles and mods
    void OldGame(string game)
    {
        Write(game, "SAdK Remake.exe", "old");
        Write(game, "SAdK Remake.pck", "old");
        Write(game, "build.json", "old");
        Write(game, "data_Sadk.Game_windows_x86_64/Sadk.Engine.dll", "old");
        Write(game, "data_Sadk.Game_windows_x86_32/Sadk.Engine.dll", "old");
        Write(game, "engine/gone.txt", "old");
        Write(game, "mods/demo/old.cs", "old");
        Write(game, "mods/refined/mod.xml", "old");
        Write(game, "settings.xml", "mine");
        Write(game, "profiles/default.xml", "mine");
        Write(game, "mods/mymod/mod.xml", "mine");
        Write(game, "mods/received/theirs/mod.xml", "mine");
    }

    void NewGame(string game)
    {
        Write(game, "SAdK Remake.exe", "new");
        Write(game, "SAdK Remake.pck", "new");
        Write(game, "build.json", "new");
        Write(game, "data_Sadk.Game_windows_x86_64/Sadk.Engine.dll", "new");
        Write(game, "engine/shader.gdshaderinc", "new");
        Write(game, "base/core.game/mod.xml", "new");
        Write(game, "sdk/Mod.props", "new");
        Write(game, "mods/demo/new.cs", "new");
        Write(game, "mods/archery/mod.xml", "new");
    }

    static void Write(string game, string file, string text)
    {
        var path = Path.Combine(game, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    static string? Read(string game, string file) => File.Exists(Path.Combine(game, file)) ? File.ReadAllText(Path.Combine(game, file)) : null;

    [Fact]
    public void AnInstallReplacesTheGamesOwnFilesAndKeepsThePlayers()
    {
        string game = At("game"), staged = At("game", GameInstall.StagingFolder, "new", "SAdK Remake");
        OldGame(game);
        NewGame(staged);
        GameInstall.Install(staged, game);

        foreach (var file in new[] { "SAdK Remake.exe", "SAdK Remake.pck", "build.json", "data_Sadk.Game_windows_x86_64/Sadk.Engine.dll",
                                     "engine/shader.gdshaderinc", "base/core.game/mod.xml", "sdk/Mod.props", "mods/demo/new.cs", "mods/archery/mod.xml" })
            Assert.Equal("new", Read(game, file));
        // the old build's leftovers: a file its folders no longer have, another data_ folder, a shipped mod's old file, a retired mod
        foreach (var file in new[] { "engine/gone.txt", "data_Sadk.Game_windows_x86_32/Sadk.Engine.dll", "mods/demo/old.cs", "mods/refined/mod.xml" })
            Assert.Null(Read(game, file));
        foreach (var file in new[] { "settings.xml", "profiles/default.xml", "mods/mymod/mod.xml", "mods/received/theirs/mod.xml" })
            Assert.Equal("mine", Read(game, file));
        Assert.False(Directory.Exists(Path.Combine(game, GameInstall.StagingFolder, "previous")));
    }

    [Fact]
    public void AFailedInstallLeavesTheOldGame()
    {
        string game = At("game"), staged = At("game", GameInstall.StagingFolder, "new", "SAdK Remake");
        OldGame(game);
        NewGame(staged);
        void Copy(string from, string to)
        {
            if (Path.GetFileName(from) == "sdk") throw new IOException("the disk is full");
            GameInstall.CopyEntry(from, to);
        }
        Assert.Throws<IOException>(() => GameInstall.Install(staged, game, Copy));

        foreach (var file in new[] { "SAdK Remake.exe", "SAdK Remake.pck", "build.json", "data_Sadk.Game_windows_x86_32/Sadk.Engine.dll",
                                     "engine/gone.txt", "mods/demo/old.cs", "mods/refined/mod.xml" })
            Assert.Equal("old", Read(game, file));
        foreach (var file in new[] { "engine/shader.gdshaderinc", "base/core.game/mod.xml", "sdk/Mod.props", "mods/archery/mod.xml" })
            Assert.Null(Read(game, file));
        Assert.Equal("mine", Read(game, "settings.xml"));
    }

    [Fact]
    public void TheRetiredModsAreTheExportPlugins()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        var plugin = File.ReadAllText(Path.Combine(dir!, "src", "Sadk.Game", "addons", "sadk_export", "game_folders.gd"));
        var list = Regex.Match(plugin, @"const RETIRED_MODS: Array\[String\] = \[([^\]]*)\]").Groups[1].Value;
        Assert.Equal(Regex.Matches(list, "\"([^\"]+)\"").Select(m => m.Groups[1].Value), GameInstall.RetiredMods);
    }

    sealed class Serve(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }

    // Progress<T> posts to a synchronization context; the test wants the reports at once
    sealed class SyncProgress(List<long> into) : IProgress<long>
    {
        public void Report(long value) => into.Add(value);
    }
}
