using Godot;

namespace Sadk.Game.Screens;

/// Development menu until the game's own main menu (built from the original's XML layouts, architecture §6) exists.
public partial class MenuScreen : PanelContainer
{
    public MenuScreen(Boot boot)
    {
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(360, 0) };
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(new Label { Text = "SAdK Remake – development build", HorizontalAlignment = HorizontalAlignment.Center });
        box.AddChild(new Label
        {
            Text = string.Join("\n", GameAssets.Vfs.Layers.Select(l => $"{l.Name}: {l.Count} files")),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        void Add(string text, Action pressed)
        {
            var b = new Button { Text = text };
            b.Pressed += pressed;
            box.AddChild(b);
        }
        Add("Asset browser", () => boot.Show(new AssetBrowserScreen(boot)));
        Add("Mods", () => boot.Show(new ModsScreen(boot)));
        Add("Check all assets", async () =>
        {
            var check = new AssetCheckScreen();
            boot.Show(check);
            await check.Run(boot);
            var back = new Button { Text = "Back", Position = new Vector2(20, 20) };
            back.Pressed += () => boot.Show(new MenuScreen(boot));
            check.AddChild(back);
        });
        Add("Quit", () => boot.GetTree().Quit());
        var center = new CenterContainer();
        center.AddChild(box);
        AddChild(center);
    }
}
