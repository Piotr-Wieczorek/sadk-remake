using Godot;
using Sadk.Engine.Text;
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
            Text = expected is null ? "!engine.install.notfound" : Locale.Format("!engine.install.moved", expected),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        box.AddChild(new Label { Text = "!engine.install.prompt", HorizontalAlignment = HorizontalAlignment.Center });
        var choose = new Button { Text = "!engine.install.choose", SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        var quit = new Button { Text = "!engine.quit", SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        var error = new Label { HorizontalAlignment = HorizontalAlignment.Center, ThemeTypeVariation = ThemeVariations.ErrorText };
        box.AddChild(choose);
        box.AddChild(quit);
        box.AddChild(error);
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
        dialog.DirSelected += dir =>
        {
            if (Sadk.Convert.Installation.LooksLikeInstall(dir)) chosen(dir);
            else error.Text = Locale.Format("!engine.install.nodata", dir);
        };
        AddChild(dialog);
        choose.Pressed += () => dialog.PopupCentered(new Vector2I(900, 600));
        quit.Pressed += () => GetTree().Quit();
        var center = new CenterContainer();
        center.AddChild(box);
        AddChild(center);
    }
}
