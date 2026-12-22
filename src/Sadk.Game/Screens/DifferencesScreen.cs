using Godot;
using Sadk.Convert;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// The installation differs from the original (docs/remake/assets.md §4.1): the list of changed, missing and added
/// files, and the choice to ignore it, in the start's look (<see cref="StartPage"/>). Ignoring is remembered for exactly
/// these differences.
/// </summary>
public partial class DifferencesScreen : StartPage
{
    readonly TaskCompletionSource<bool> choice = new();

    public DifferencesScreen() { }

    /// <param name="v">the comparison with the original</param>
    /// <param name="install">the installation (its loading picture lies under the card)</param>
    public DifferencesScreen(VerificationResult v, Installation? install = null) : base(install)
    {
        Text(v.Edition is null ? "!engine.differences.unknown" : Locale.Format("!engine.differences.count", v.Differences.Count));
        Text(Locale.Fetch("!engine.differences.used") + " "
             + Locale.Fetch(v.SimulationIsOriginal ? "!engine.differences.presentation" : "!engine.differences.rules"));
        if (v.Differences.Count > 0)
        {
            var list = new ItemList { ThemeTypeVariation = ThemeVariations.StartList, CustomMinimumSize = new Vector2(1000, 360) };
            foreach (var d in v.Differences) list.AddItem(Line(d));
            Body.AddChild(list);
        }
        var ignore = Button("!engine.differences.ignore");
        var quit = Button("!engine.quit");
        ignore.Pressed += () => choice.TrySetResult(true);
        quit.Pressed += () => choice.TrySetResult(false);
        Buttons(ignore, quit);
    }

    // a file's line in the player's language (FileDifference.ToString is the log's and the record's)
    static string Line(FileDifference d)
    {
        var line = Locale.Format($"!engine.differences.{d.Kind}", d.Path);
        return d.AffectsSimulation ? $"{line} {Locale.Fetch("!engine.differences.simulation")}" : line;
    }

    /// <summary>
    /// True when the player chose to ignore the differences.
    /// </summary>
    public Task<bool> Choice => choice.Task;
}
