using Godot;
using Sadk.Convert;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// The installation differs from the original (docs/remake/assets.md §4.1): the list of changed, missing and added
/// files, and the choice to ignore it. Ignoring is remembered for exactly these differences.
/// </summary>
public partial class DifferencesScreen : PanelContainer
{
    readonly TaskCompletionSource<bool> choice = new();

    public DifferencesScreen(VerificationResult v)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(1100, 0), ThemeTypeVariation = ThemeVariations.ScreenColumn };
        box.AddChild(new Label
        {
            Text = v.Edition is null
                ? "The remake does not know an original installation of this language and patch level, so its files could not be checked."
                : $"This installation differs from the original game ({v.Differences.Count} files).",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        box.AddChild(new Label
        {
            Text = "Files that still read correctly were converted and will be used. "
                   + (v.SimulationIsOriginal
                       ? "The game rules are the original's; only presentation files differ."
                       : "Files that decide the game rules differ: network games will see that this base game is not the original one, and matches with unmodified players will not start."),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        var list = new ItemList { CustomMinimumSize = new Vector2(1100, 420) };
        foreach (var d in v.Differences) list.AddItem(d.ToString());
        if (v.Differences.Count > 0) box.AddChild(list);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ButtonRow };
        var ignore = new Button { Text = "Ignore and continue" };
        var quit = new Button { Text = "Quit" };
        ignore.Pressed += () => choice.TrySetResult(true);
        quit.Pressed += () => choice.TrySetResult(false);
        buttons.AddChild(ignore);
        buttons.AddChild(quit);
        box.AddChild(buttons);
        var center = new CenterContainer();
        center.AddChild(box);
        AddChild(center);
    }

    /// <summary>
    /// True when the player chose to ignore the differences.
    /// </summary>
    public Task<bool> Choice => choice.Task;
}
