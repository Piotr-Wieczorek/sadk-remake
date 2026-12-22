using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Import;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The maps of DnG itself (docs/remake/map-editor.md §6.5) in <c>~/sadk_dng_maps/*.s2m</c> (or <c>SADK_DNG_MAPS</c>), when they
/// are there: every one reads to its end, converts, saves in both formats and starts a match that runs. Check map's errors are the
/// map's own and are listed, not failed (DnG's map pack has one: <c>sig5.s2m</c>, whose map maker put stones on a start position);
/// such a map saves but starts no match. No DnG map is committed; while the folder is missing or empty the test passes without a map.
/// The maps are dealt out to <see cref="Parts"/> cases, which run in parallel.
/// </summary>
public sealed class DngImportSampleTests(ITestOutputHelper output) : IDisposable
{
    const int Parts = 6;

    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-dngsample-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    /// <summary>
    /// The folder of DnG's maps.
    /// </summary>
    public static string Folder => Environment.GetEnvironmentVariable("SADK_DNG_MAPS") is { Length: > 0 } e
        ? e
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_dng_maps");

    // a part's maps: every Parts-th of them all
    static List<string> Maps(int part) =>
        Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder, "*.s2m", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Where((_, i) => i % Parts == part).ToList()
            : [];

    [Heavy]
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void EveryDngMapImportsChecksSavesAndPlays(int part)
    {
        var maps = Maps(part);
        if (!MatchKit.Available || maps.Count == 0)
        {
            output.WriteLine($"no DnG maps in {Folder}");
            return;
        }
        var registry = MatchKit.Registry;
        var catalog = MatchKit.Catalog();
        var rules = DngImportTests.Rules();
        Directory.CreateDirectory(root);
        var failed = new List<string>();
        var ownErrors = new List<string>();
        foreach (var file in maps)
        {
            string name = EditorMaps.Sanitize(Path.GetFileNameWithoutExtension(file));
            try
            {
                var dng = DngImport.Read(file, registry);
                var (s, report) = DngImport.Convert(dng, name, catalog, registry, rules);
                output.WriteLine($"{Path.GetFileName(file)}: {(dng.Encrypted ? "container" : "plain")}, map info {report.MapInfoVersion}, logic {report.LogicVersion}, {report.Width} x {report.Height}");
                foreach (var c in report.Converted) output.WriteLine($"  converted {c.Kind} {c.Count}");
                foreach (var c in report.Swapped) output.WriteLine($"  swapped {c.Kind} {c.From} -> {c.To} {c.Count}");
                foreach (var c in report.LeftOut) output.WriteLine($"  left out {c.Kind} {c.Reason} {c.Count} {c.Detail}");

                s.Edit.Begin("refresh");
                s.Edit.RefreshForSave();
                s.History.Add(s.Edit.End());
                var exported = EditorWorlds.ExportMap(s.World, s.Opened);
                var input = new MapCheckInput(s.World, exported, registry) { Name = name, Catalog = catalog };
                var problems = new List<MapProblem>([.. MapChecks.Starts(input), .. MapChecks.MapInfo(input), .. MapChecks.Harbours(input), .. MapChecks.Objects(input)]);
                foreach (var p in problems) output.WriteLine($"  check {p.Level}: {p.Text} {p.Cell}");
                bool hasErrors = problems.Any(p => p.Level == ProblemLevel.Error);
                if (hasErrors) ownErrors.Add($"{Path.GetFileName(file)}: {string.Join("; ", problems.Where(p => p.Level == ProblemLevel.Error).Select(p => $"{p.Text} {p.Cell}"))}");

                var original = MapPackages.Build(name, exported, null, null, new Dictionary<string, byte[]>(), null, MapFormat.Original);
                var files = OriginalFiles.Of(name, original, null);
                if (SadkContainer.GameOf(files[name + ".s2m"]) != ContainerGame.Adk) throw new InvalidDataException("the original files hold no AdK map");
                File.WriteAllBytes(Path.Combine(root, name + ".sadkmap"), MapPackages.Build(name, exported, null, null, new Dictionary<string, byte[]>(), null));
                using var vfs = new VirtualFileSystem();
                vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, root));
                var loaded = MatchMaps.Load(vfs, registry, EditorMaps.LogicalPath(name));
                if (exported.Info.StartPositions.Count == 0 || hasErrors)
                {
                    output.WriteLine(hasErrors ? "  Check map's errors: no match" : "  no start positions: no match");
                    continue;
                }
                // DnG's nations are left to the match setup: the slots name AdK's tribes
                string[] tribes = ["bavarians", "scots", "egyptians"];
                var slots = string.Join(",", Enumerable.Range(0, Math.Min(8, exported.Info.StartPositions.Count))
                    .Select(i => (i == 0 ? "human:" : "computer:") + tribes[i % tribes.Length]));
                var world = MatchKit.Build(loaded, MatchSetups.ForMap(loaded, registry, slots), catalog);
                MatchKit.Host(world).Step(30);
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or IOException
                                          or IndexOutOfRangeException or KeyNotFoundException)
            {
                output.WriteLine($"{Path.GetFileName(file)}: {e}");
                failed.Add($"{Path.GetFileName(file)}: {e.Message}");
            }
        }
        output.WriteLine($"{maps.Count} maps; {failed.Count} failed; {ownErrors.Count} with Check map's errors of their own:");
        foreach (var e in ownErrors) output.WriteLine("  " + e);
        Assert.Empty(failed);
    }
}
