using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The save files' names (<see cref="SaveGame.FileExtensionFor(SimulationCatalog)"/>): <c>.aav</c> for a match of the base game or of mods that
/// change only the presentation, the remake's extended <c>.aavx</c> when a mod of the match set changes the simulation
/// (<see cref="SimulationCatalog.ExtendedBy"/>); both keyed as a <c>.aav</c> (<see cref="SaveGame.ContainerName"/>), so a save
/// can be renamed; a save found by its name under either extension.
/// </summary>
public sealed class SaveFileTests
{
    [Fact]
    public void ASimulationModMakesTheSaveExtended()
    {
        var baseGame = SimulationCatalog.Build(new[] { SimKit.CoreGame }, matchSet: new[] { ("core.game", "0.1.0") });
        Assert.Empty(baseGame.ExtendedBy);
        Assert.Equal(".aav", SaveGame.FileExtensionFor(baseGame));

        // the match set lists only the mods that change the simulation (ModSet.MatchSet); a presentation mod is not in it
        var modded = SimulationCatalog.Build(new[] { SimKit.CoreGame, SimulationSource.Of("fleet") },
            matchSet: new[] { ("core.game", "0.1.0"), ("fleet", "1.0.0") });
        Assert.Equal(new[] { "fleet" }, modded.ExtendedBy);
        Assert.Equal(".aavx", SaveGame.FileExtensionFor(modded));

        // a catalog without a mod set (tests, tools) has no match set
        Assert.Empty(SimKit.Catalog(SimKit.CoreGame).ExtendedBy);
    }

    [Fact]
    public void AnExtendedSaveIsKeyedAsAnAavAndReadsUnderAnyName()
    {
        Assert.Equal("Spiel.aav", SaveGame.ContainerName(Path.Combine("x", "Spiel.aavx")));
        Assert.Equal("Spiel.aav", SaveGame.ContainerName("Spiel.aav"));
        Assert.Equal("map.s2m", SaveGame.ContainerName("map.s2m"));
        var folder = Folder();
        try
        {
            var plain = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            var path = Path.Combine(folder, "eins.aavx");
            SaveGame.WriteFile(path, plain);
            var renamed = Path.Combine(folder, "zwei.aavx");
            File.Move(path, renamed);
            Assert.Equal(plain, Sadk.Formats.Container.SadkContainer.Decrypt(File.ReadAllBytes(renamed), SaveGame.ContainerName(renamed)));
            // the same container as a .aav's: a renamed .aavx is a .aav
            File.Copy(renamed, Path.Combine(folder, "drei.aav"));
            Assert.Equal(plain, Sadk.Formats.Container.SadkContainer.ReadFile(Path.Combine(folder, "drei.aav")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ASaveIsFoundByItsNameUnderEitherExtension()
    {
        var folder = Folder();
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.aav"), "");
            File.WriteAllText(Path.Combine(folder, "b.aavx"), "");
            File.WriteAllText(Path.Combine(folder, "c.aav"), "");
            File.WriteAllText(Path.Combine(folder, "c.aavx"), "");
            File.SetLastWriteTimeUtc(Path.Combine(folder, "c.aav"), new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
            File.WriteAllText(Path.Combine(folder, "d.sav"), "");
            Assert.Equal(new[] { "a", "b", "c" }, SaveGame.Names(folder).OrderBy(n => n));
            Assert.Equal(Path.Combine(folder, "b.aavx"), SaveGame.Find(folder, "b"));
            // both: the newer
            Assert.Equal(Path.Combine(folder, "c.aavx"), SaveGame.Find(folder, "c"));
            Assert.Null(SaveGame.Find(folder, "d"));
            SaveGame.Delete(folder, "c");
            Assert.Null(SaveGame.Find(folder, "c"));
            Assert.True(SaveGame.IsSaveFile("x.AAVX"));
            Assert.False(SaveGame.IsSaveFile("x.sav"));
        }
        finally { Directory.Delete(folder, true); }
    }

    static string Folder()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "savefile-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
