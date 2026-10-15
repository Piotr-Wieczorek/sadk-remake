using Godot;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// First start: where the converted game files are kept (docs/remake/assets.md §3). The choice goes into the game
/// folder's <c>settings.xml</c>; each installation gets a subfolder of its own.
/// </summary>
public partial class ConversionFolderScreen : PanelContainer
{
    readonly TaskCompletionSource<string?> choice = new();
    readonly LineEdit path = new() { CustomMinimumSize = new Vector2(760, 0) };
    readonly Label info = new() { HorizontalAlignment = HorizontalAlignment.Center };

    public ConversionFolderScreen(string suggested)
    {
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ScreenColumn };
        box.AddChild(new Label
        {
            Text = "!engine.conversion.where",
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        path.Text = suggested;
        path.TextChanged += _ => UpdateInfo();
        var browse = new Button { Text = "!engine.conversion.choose" };
        row.AddChild(path);
        row.AddChild(browse);
        box.AddChild(row);
        box.AddChild(info);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ButtonRow };
        var ok = new Button { Text = "!engine.continue" };
        var quit = new Button { Text = "!engine.quit" };
        buttons.AddChild(ok);
        buttons.AddChild(quit);
        box.AddChild(buttons);
        var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true };
        dialog.DirSelected += dir => { path.Text = dir; UpdateInfo(); };
        AddChild(dialog);
        browse.Pressed += () => dialog.PopupCentered(new Vector2I(900, 600));
        ok.Pressed += Accept;
        quit.Pressed += () => choice.TrySetResult(null);
        var center = new CenterContainer();
        center.AddChild(box);
        AddChild(center);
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
