using Godot;
using Sadk.Convert;
using Sadk.Engine.Text;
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
            Text = v.Edition is null ? "!engine.differences.unknown" : Locale.Format("!engine.differences.count", v.Differences.Count),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        box.AddChild(new Label
        {
            Text = Locale.Fetch("!engine.differences.used") + " "
                   + Locale.Fetch(v.SimulationIsOriginal ? "!engine.differences.presentation" : "!engine.differences.rules"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        var list = new ItemList { CustomMinimumSize = new Vector2(1100, 420) };
        foreach (var d in v.Differences) list.AddItem(d.ToString());
        if (v.Differences.Count > 0) box.AddChild(list);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ButtonRow };
        var ignore = new Button { Text = "!engine.differences.ignore" };
        var quit = new Button { Text = "!engine.quit" };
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
