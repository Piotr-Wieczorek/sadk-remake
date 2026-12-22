using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The player's own saves of the remake load with the base game alone: those of earlier builds as well (a building record
/// from before <c>core.game.village.remakestate</c> keeps that state at its end, <see cref="VillageSystem"/>'s load), and a
/// save of a match whose mods are off now either loads and names them (<see cref="World.MissingMods"/>) or fails with a
/// message that names them. The saves are every <c>*.aav</c> and <c>*.aavx</c> of the folder <c>SADK_REMAKE_SAVES</c> names, or
/// of <c>~/sadk_saves_remake</c>; without such a folder its one case returns at once.
/// </summary>
public class RemakeSaveFileTests
{
    static string? Folder =>
        Environment.GetEnvironmentVariable("SADK_REMAKE_SAVES") is { Length: > 0 } named ? named
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_saves_remake") is var home && Directory.Exists(home) ? home : null;

    public static IEnumerable<object[]> Saves() =>
        Folder is { } folder && Directory.Exists(folder)
            ? SaveGame.FileExtensions.SelectMany(e => Directory.GetFiles(folder, "*" + e)).Where(SaveGame.IsSaveFile)
                .OrderBy(f => f, StringComparer.Ordinal).Select(f => new object[] { Path.GetFileName(f) })
            : new[] { new object[] { "(no saves folder)" } };

    [Heavy]
    [Theory]
    [MemberData(nameof(Saves))]
    public void ARemakeSaveLoadsOrNamesTheModsItNeeds(string file)
    {
        if (!MatchKit.Available || Folder is not { } folder) return;
        var save = SaveGame.ReadFile(Path.Combine(folder, file), MatchKit.Registry);
        Assert.True(save.RemakeOffset >= 0, "not a save of the remake");
        var saved = save.Identity?.Mods?.Select(m => m.Id).Where(id => id != "core.game").ToList() ?? new List<string>();
        World world;
        try { world = World.Load(MatchKit.Catalog(), MatchKit.Registry, save); }
        catch (SaveFormatException e) when (saved.Count > 0)
        {
            Assert.Contains("not loaded now", e.Message);
            Assert.All(saved, id => Assert.Contains(id, e.Message));
            return;
        }
        Assert.Equal(save.Tick, world.Tick);
        Assert.NotEmpty(world.System<VillageSystem>().Buildings);
        Assert.NotEmpty(world.System<SettlerSystem>().All);
        // a catalog without a mod set has no match set: every mod the save names is missing
        Assert.Equal(saved, world.MissingMods.Where(id => id != "core.game"));
        var host = MatchKit.Host(world);
        host.Step(100);
        Assert.Equal(save.Tick + 100, world.Tick);
    }
}
