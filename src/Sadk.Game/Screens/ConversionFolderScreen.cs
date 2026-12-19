using Godot;
using Sadk.Convert;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// First start: where the converted game files are kept (docs/remake/assets.md §3), in the start's look
/// (<see cref="StartPage"/>, over the installation's loading picture). The choice goes into the game folder's
/// <c>settings.xml</c>; each installation gets a subfolder of its own.
/// </summary>
public partial class ConversionFolderScreen : StartPage
{
    readonly TaskCompletionSource<string?> choice = new();
    readonly LineEdit path = new() { ThemeTypeVariation = ThemeVariations.StartField, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    readonly Label info = null!;

    public ConversionFolderScreen() { }

    /// <param name="suggested">the folder offered first</param>
    /// <param name="install">the installation to convert (its loading picture lies under the card)</param>
    public ConversionFolderScreen(string suggested, Installation? install = null) : base(install)
    {
        Text("!engine.conversion.where");
        var row = new HBoxContainer { ThemeTypeVariation = ThemeVariations.ButtonRow };
        path.Text = suggested;
        path.TextChanged += _ => UpdateInfo();
        var browse = Button("!engine.conversion.choose");
        row.AddChild(path);
        row.AddChild(browse);
        Body.AddChild(row);
        info = Text("", ThemeVariations.StartNote);
        var ok = Button("!engine.continue");
        var quit = Button("!engine.quit");
        Buttons(ok, quit);
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
        dialog.DirSelected += dir => { path.Text = dir; UpdateInfo(); };
        AddChild(dialog);
        browse.Pressed += () => dialog.PopupCentered(new Vector2I(900, 600));
        ok.Pressed += Accept;
        quit.Pressed += () => choice.TrySetResult(null);
        UpdateInfo();
    }

    /// <summary>
    /// The chosen folder, or null when the player quits.
    /// </summary>
    public Task<string?> Choice => choice.Task;

    void UpdateInfo()
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path.Text));
            var drive = string.IsNullOrEmpty(root) ? null : new DriveInfo(root);
            info.Text = drive is { IsReady: true } ? Locale.Format("!engine.conversion.free", drive.AvailableFreeSpace / (1024.0 * 1024 * 1024)) : "";
        }
        catch (Exception) { info.Text = ""; }
    }

    void Accept()
    {
        try
        {
            var dir = Path.GetFullPath(path.Text.Trim());
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            choice.TrySetResult(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            info.Text = Locale.Format("!engine.conversion.unusable", e.Message);
        }
    }
}
