using System.Runtime.CompilerServices;
using Sadk.Presentation.Diagnostics;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Ui;

/// <summary>
/// The start's loading panel (<see cref="StartStages"/>, <see cref="LoadingScreen"/>): the bar moves forward stage by stage and
/// stays short of the full bar until <c>!completed</c>, every status line has a text in every language of the engine's own
/// tables (the start shows them before core.game is loaded), and a sweep asked for at a change of mode is folded into the
/// loading screen's own (<see cref="MemorySweep.Cancel"/>).
/// </summary>
public sealed class LoadingScreenTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    [Fact]
    public void TheStartsBarMovesForwardAndStopsShortOfTheEnd()
    {
        var stages = Enum.GetValues<StartStages.Stage>();
        Assert.Equal(0f, StartStages.Fraction(stages[0]));
        for (int i = 1; i < stages.Length; i++) Assert.True(StartStages.Fraction(stages[i]) > StartStages.Fraction(stages[i - 1]), $"{stages[i]}");
        Assert.True(StartStages.Fraction(stages[^1]) < 1f);
    }

    [Fact]
    public void EveryStatusLineOfTheStartHasATextInEveryEngineLanguage()
    {
        var folder = Path.Combine(Repo(), "src", "Sadk.Presentation", "assets", "game", "language");
        var languages = Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, "engine.txt"))).ToList();
        Assert.True(languages.Count >= 2, "the engine's tables: English and German");
        var keys = Enum.GetValues<StartStages.Stage>().Select(StartStages.Status).Distinct().ToList();
        foreach (var language in languages)
        {
            var table = File.ReadAllLines(Path.Combine(language, "engine.txt"))
                .Select(l => l.Split('\t', 2)).Where(p => p.Length == 2 && p[1].Trim().Length > 0).Select(p => p[0]).ToHashSet();
            foreach (var key in keys) Assert.True(table.Contains(key), $"{Path.GetFileName(language)}/engine.txt lacks {key}");
        }
    }

    [Fact]
    public void ASweepAskedForBeforeIsFoldedIntoTheScreensOwn()
    {
        MemorySweep.After("the change to a mode");
        Assert.True(MemorySweep.Cancel());
        Assert.False(MemorySweep.Cancel());
    }
}
