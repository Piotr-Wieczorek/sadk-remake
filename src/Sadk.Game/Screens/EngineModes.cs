using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// <c>engine.shell</c> (docs/remake/mods.md §11a): the game's own screen when no mod enters a mode at the start or a mod's
/// mode fails: the reason, the mods screen, quit.
/// </summary>
public sealed class ShellMode : Mode
{
    public override object? Enter(Intent intent)
    {
        var box = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(480, 0), ThemeTypeVariation = ThemeVariations.ScreenColumn,
        };
        box.AddChild(UiFonts.Style(new Label { Text = "SAdK Remake", HorizontalAlignment = HorizontalAlignment.Center, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled },
            GaramondRole.Head));
        box.AddChild(new Label
        {
            Text = intent.String("reason") ?? "!engine.shell.nomode",
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        void Add(string text, string key)
        {
            var b = UiFonts.Button(text);
            b.Pressed += () => Intents.Emit(key);
            box.AddChild(b);
        }
        Add("!engine.shell.mods", EngineIds.Mods);
        Add("!engine.quit", EngineIds.Quit);
        var center = new CenterContainer();
        center.AddChild(box);
        var panel = new PanelContainer();
        panel.AddChild(center);
        return panel;
    }
}

/// <summary>
/// <c>engine.mods</c>: the mods screen. It belongs to the game, not to a mod, so it stays while the mods it lists are
/// unloaded and loaded again.
/// </summary>
public sealed class ModsMode : Mode
{
    public override object? Enter(Intent intent) => new ModsScreen(Intents);
}
