using Godot;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// No installation (docs/remake/assets.md §4.1 step 3): says which folder was expected and lets the player choose
/// the folder of the original game (the one that holds <c>data</c>), in the start's look (<see cref="StartPage"/>).
/// </summary>
public partial class InstallScreen : StartPage
{
    public InstallScreen() { }

    public InstallScreen(string? expected, Action<string> chosen)
    {
        Text(expected is null ? "!engine.install.notfound" : Locale.Format("!engine.install.moved", expected));
        Text("!engine.install.prompt");
        var choose = Button("!engine.install.choose");
        var quit = Button("!engine.quit");
        Buttons(choose, quit);
        var error = Text("", ThemeVariations.ErrorText);
        error.Visible = false;
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
        dialog.DirSelected += dir =>
        {
            if (Sadk.Convert.Installation.LooksLikeInstall(dir)) chosen(dir);
            else
            {
                error.Text = Locale.Format("!engine.install.nodata", dir);
                error.Visible = true;
            }
        };
        AddChild(dialog);
        choose.Pressed += () => dialog.PopupCentered(new Vector2I(900, 600));
        quit.Pressed += () => GetTree().Quit();
    }
}
