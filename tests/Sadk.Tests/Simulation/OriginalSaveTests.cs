using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Saves of the original load as a world (save-format.md; the map part with its ships, <c>NNavy::Ship::Load</c> S 005bb0f0,
/// then the logic part read to its last byte, <see cref="World.Load(SimulationCatalog, Sadk.Engine.Registry.Registry, SaveGame, MapScriptSource)"/>), run on, and save and load again as the remake's own.
/// The saves are the player's: every <c>*.aav</c> of the folder the variable <c>SADK_ORIGINAL_SAVES</c> names, or of
/// <c>~/sadk_saves_original</c>; without such a folder the test returns at once.
/// </summary>
public class OriginalSaveTests
{
    internal static string? Folder =>
        Environment.GetEnvironmentVariable("SADK_ORIGINAL_SAVES") is { Length: > 0 } named ? named
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_saves_original") is var home && Directory.Exists(home) ? home : null;

    public static IEnumerable<object[]> Saves() =>
        Folder is { } folder && Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.aav").OrderBy(f => f, StringComparer.Ordinal).Select(f => new object[] { Path.GetFileName(f) })
            : Array.Empty<object[]>();

    [Heavy]
    [Theory]
    [MemberData(nameof(Saves))]
    public void ASaveOfTheOriginalLoadsRunsAndSavesAsTheRemakesOwn(string file)
    {
        if (!MatchKit.Available || Folder is not { } folder) return;
        var save = SaveGame.ReadFile(Path.Combine(folder, file), MatchKit.Registry);
        Assert.True(save.RemakeOffset < 0, "not a save of the original");
        var world = World.Load(MatchKit.Catalog(), MatchKit.Registry, save);
        Assert.Equal(save.Tick, world.Tick);
        // a map editor's save or a network match's at its start may hold no settler outside the buildings yet
        Assert.NotEmpty(world.System<VillageSystem>().Buildings);
        // every ship of the map part is in the navy, and each route's ships are ships
        var navy = world.System<NavySystem>();
        Assert.Equal(save.Map.Ships.Count, navy.Ships.Count);
        Assert.All(navy.Routes.SelectMany(r => r.Ships), id => Assert.NotNull(navy.ShipById(id)));
        // nothing but the remake's own sections is missing
        Assert.All(world.BuildWarnings, w => Assert.True(w.StartsWith("the save has no section of core.game.") || w.Contains("spawn point ids"), w));

        var host = MatchKit.Host(world);
        host.Step(300);
        Assert.Equal(save.Tick + 300, world.Tick);

        // saved by the remake it is a save of the remake's, which loads and saves to itself
        var bytes = host.Save();
        var again = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        // the original's checksum records, and the save again byte for byte; not the state hash: it counts a stock's running total,
        // which no save carries and a load rebuilds from the entries (Stock.TotalUnits; a clamp may have left it above them;
        // docs/known-bugs.md "A load does not keep two values the state hash holds")
        Assert.Equal(SimKit.Records(world), SimKit.Records(again));
        Assert.Equal(bytes, MatchKit.Host(again).Save());
    }
}
