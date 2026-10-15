using Godot;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// No installation (docs/remake/assets.md §4.1 step 3): says which folder was expected and lets the player choose
/// the folder of the original game (the one that holds <c>data</c>).
/// </summary>
public partial class InstallScreen : PanelContainer
{
    public InstallScreen(string? expected, Action<string> chosen)
    {
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ScreenColumn };
        box.AddChild(new Label
        {
            Text = expected is null
                ? "The original game (Die Siedler – Aufbruch der Kulturen) was not found."
                : $"The original game is no longer in\n{expected}",
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        box.AddChild(new Label { Text = "The remake reads the installed original. Choose its folder (the one that holds \"data\").", HorizontalAlignment = HorizontalAlignment.Center });
        var choose = new Button { Text = "Choose folder …", SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        var quit = new Button { Text = "Quit", SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        var error = new Label { HorizontalAlignment = HorizontalAlignment.Center, ThemeTypeVariation = ThemeVariations.ErrorText };
        box.AddChild(choose);
        box.AddChild(quit);
        box.AddChild(error);
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
        dialog.DirSelected += dir =>
        {
            if (Sadk.Convert.Installation.LooksLikeInstall(dir)) chosen(dir);
            else error.Text = $"{dir} holds no data/game folder.";
        };
        AddChild(dialog);
        choose.Pressed += () => dialog.PopupCentered(new Vector2I(900, 600));
        quit.Pressed += () => GetTree().Quit();
        var center = new CenterContainer();
        center.AddChild(box);
        AddChild(center);
    }
}
