using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Sadk.Tests.Mods;

/// <summary>
/// The one table of a mod's content kinds (<see cref="ModContentKinds"/>) gives every shipped mod the match-set decision and
/// the content hash the four folder rules gave before it; and a match setting is not read through <see cref="ModSettings"/>.
/// </summary>
public sealed class ModContentKindsTests
{
    static string Repository()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Base", "core.game"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("src/Base/core.game");
    }

    /// <summary>
    /// The built-in mods, the shipped mods and the test mods of the repository.
    /// </summary>
    static IEnumerable<ModSource> ShippedMods()
    {
        var root = Repository();
        var builtIns = Directory.GetDirectories(Path.Combine(root, "src", "Base"))
            .Where(d => File.Exists(Path.Combine(d, "mod.xml"))).Select(ModSource.BuiltIn).ToList();
        foreach (var folder in new[] { Path.Combine(root, "src", "Mods"), Path.Combine(root, "tests", "TestMods") })
            foreach (var m in ModCatalog.Scan(Array.Empty<ModSource>(), folder, Array.Empty<string>()).Mods)
                yield return m;
        foreach (var m in builtIns) yield return m;
    }

    // ---- the four folder rules as they were before the table (ModCatalog.ChangesSimulationIn, ContentHashOf; ModSet.DataFiles,
    // DefinitionFiles), the reference the table must equal

    static bool OldChangesSimulation(ModManifest manifest, VfsLayer files) =>
        manifest.HasSimulationCode
        || new[] { "data/data.lua", "data/data-updates.lua", "data/data-final-fixes.lua" }.Any(f => files.TryGet(LogicalPath.Key(f), out _))
        || files.Entries.Any(e => e.Key.StartsWith("defs/", StringComparison.Ordinal) && e.Key.EndsWith(".xml", StringComparison.Ordinal)
                                  && e.Key.IndexOf('/', "defs/".Length) < 0)
        || files.Entries.Any(e => e.Key.StartsWith("scripts/", StringComparison.Ordinal));

    static string OldContentHash(ModManifest manifest, VfsLayer files)
    {
        var parts = manifest.SimulationSources.Concat(manifest.ClientSources).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var client = manifest.ClientAssemblies.Select(LogicalPath.Key).ToHashSet(StringComparer.Ordinal);
        var keys = new SortedSet<string>(StringComparer.Ordinal) { "mod.xml" };
        foreach (var e in files.Entries)
            if (e.Key.StartsWith("data/", StringComparison.Ordinal) || e.Key.StartsWith("defs/", StringComparison.Ordinal)
                || e.Key.StartsWith("scripts/", StringComparison.Ordinal)
                || (e.Key.StartsWith("bin/", StringComparison.Ordinal) && e.Key.EndsWith(".dll", StringComparison.Ordinal) && e.Key.IndexOf('/', 4) < 0
                    && !client.Contains(e.Key) && !parts.Contains(Path.GetFileNameWithoutExtension(e.Key))))
                keys.Add(e.Key);
        foreach (var a in manifest.SimulationAssemblies) keys.Add(LogicalPath.Key(a));
        foreach (var part in manifest.SimulationSources)
            foreach (var e in SourceCompiler.FilesOf(manifest, files, part)) keys.Add(e.Key);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var key in keys)
        {
            if (!files.TryGet(key, out var entry)) continue;
            var bytes = files.ReadAllBytes(entry);
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes($"{key}\0{bytes.Length}\0"));
            hash.AppendData(bytes);
        }
        return System.Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    [Fact]
    public void EveryShippedModHasTheSameMatchSetDecisionAndContentHash()
    {
        int count = 0;
        foreach (var m in ShippedMods())
        {
            using var files = m.OpenFiles();
            Assert.True(OldChangesSimulation(m.Manifest, files) == m.ChangesSimulationIn(files), $"{m.Id}: the match-set decision changed");
            Assert.True(OldContentHash(m.Manifest, files) == ModSource.ContentHashOf(m.Manifest, files), $"{m.Id}: the content hash changed");
            count++;
        }
        Assert.True(count >= 20, $"only {count} mods found");
    }

    [Theory]
    [InlineData("data/data.lua", "data-stage scripts", true)]
    [InlineData("data/data-final-fixes.lua", "data-stage scripts", true)]
    [InlineData("data/settings.lua", "data folder", false)]
    [InlineData("defs/tribes.xml", "definitions", true)]
    [InlineData("defs/more/tribes.xml", "definitions folder", false)]
    [InlineData("scripts/lib.lua", "scripts", true)]
    [InlineData("bin/helper.dll", "libraries", false)]
    public void AKeyHasTheFirstKindThatMatchesIt(string key, string kind, bool affects)
    {
        Assert.Equal(kind, ModContentKinds.Of(key)?.Name);
        Assert.Equal(affects, ModContentKinds.AffectsSimulation(key));
        Assert.True(ModContentKinds.InHash(key));
    }

    [Theory]
    [InlineData("assets/look.png")]
    [InlineData("patches/menu.xml")]
    [InlineData("bin/sub/helper.dll")]
    [InlineData("maps/a.s2m")]
    public void AFileOfNoKindDoesNotReachTheSimulation(string key) => Assert.Null(ModContentKinds.Of(key));

    sealed class Stage : ISettingsStage
    {
        public void Declare(ModSettings s)
        {
            s.Bool("match", true, SettingScope.Match);
            s.Bool("user", true, SettingScope.User);
            s.Int("startup", 3, SettingScope.Startup);
        }
    }

    sealed class Squatter : ISettingsStage
    {
        public void Declare(ModSettings s) => s.Bool("other.taken", true, SettingScope.User);
    }

    [Fact]
    public void AMatchSettingReadThroughModSettingsThrows()
    {
        var settings = new ModSettings();
        settings.Declare("mymod", new Stage());
        settings.SetValues(new[] { ("mymod.match", "false") });
        Assert.Throws<InvalidOperationException>(() => settings.Get<bool>("mymod.match"));
        Assert.Throws<InvalidOperationException>(() => settings.Value("mymod.match"));
        Assert.False(settings.GetMatchDefault<bool>("mymod.match"));
        Assert.False((bool)settings.NextValue("mymod.match"));
        Assert.False(Sadk.Engine.Simulation.MatchSettings.From(settings).Get<bool>("mymod.match"));
        Assert.True(settings.Get<bool>("mymod.user"));
        Assert.Equal(3, settings.Get<int>("mymod.startup"));
        Assert.Throws<InvalidOperationException>(() => settings.GetMatchDefault<bool>("mymod.user"));
        Assert.Throws<KeyNotFoundException>(() => settings.Get<bool>("mymod.none"));
    }

    [Fact]
    public void AModCannotDeclareASettingInAnotherModsNamespace()
    {
        var settings = new ModSettings();
        Assert.Throws<ArgumentException>(() => settings.Declare("mymod", new Squatter()));
        Assert.False(settings.Has("other.taken"));
    }
}
