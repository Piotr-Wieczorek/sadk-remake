using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Ui;

/// <summary>
/// A small ring of choices opened at a point of the screen (a mod's choice for a control, e.g. a slot's level): one round button
/// per choice on a circle around the point, the first at the top and the others clockwise, in the theme's look
/// (<see cref="ThemeVariations.RadialMenuButton"/>); a click on a button chooses it, a click beside them, the right button or
/// Escape closes the ring without a choice. The buttons are named <c>choice0</c>, <c>choice1</c>, … (for the script runner's
/// <c>core.game.pointer?widget=</c>). The original has no such widget; it is the engine's, so mods share one look.
/// <code><![CDATA[
/// UiRadialMenu.Open(button, button.GetGlobalRect().GetCenter(), new UiRadialMenu.Choice[]
/// {
///     new(icon0, "!mymod.auto", "!mymod.auto_tip", Current: true),
///     new(icon1, "", "!mymod.level1_tip"),
/// }, chosen => Send(chosen));
/// ]]></code>
/// </summary>
[ModApi]
public sealed partial class UiRadialMenu : Control
{
    /// <summary>
    /// One choice: its icon (null: none), a caption under it (a text key, empty for none), its tooltip (a text key) and whether
    /// it is the choice in force (drawn pressed).
    /// </summary>
    public sealed record Choice(Texture2D? Icon, string Caption, string Tooltip, bool Current = false);

    /// <summary>
    /// A button's size in pixels (the good buttons' 40).
    /// </summary>
    public const float ButtonSize = 40f;

    readonly List<Button> buttons = new();
    Action<int>? chosen;
    bool closed;

    /// <summary>
    /// The choice's buttons, in the order of the choices.
    /// </summary>
    public IReadOnlyList<Button> Buttons => buttons;

    /// <summary>
    /// The centre of the ring, in screen pixels (moved so the ring stays on the screen).
    /// </summary>
    public Vector2 Centre { get; private set; }

    /// <summary>
    /// The ring closed, with a choice or without.
    /// </summary>
    public event Action? Closed;

    /// <summary>
    /// The radius of a ring of <paramref name="count"/> buttons: the buttons' centres apart by a button and a quarter, at least
    /// a button from the centre.
    /// </summary>
    public static float Radius(int count) =>
        count < 2 ? ButtonSize : Math.Max(ButtonSize, 1.25f * ButtonSize / (2f * MathF.Sin(MathF.PI / count)));

    /// <summary>
    /// The centres of <paramref name="count"/> buttons around (0, 0) at <paramref name="radius"/>: the first straight up, the
    /// others clockwise at equal angles.
    /// </summary>
    public static Vector2[] Places(int count, float radius)
    {
        var places = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            float a = -MathF.PI / 2f + i * 2f * MathF.PI / count;
            places[i] = new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
        }
        return places;
    }

    /// <summary>
    /// The centre moved into <paramref name="screen"/> so a ring of <paramref name="radius"/> lies inside it.
    /// </summary>
    public static Vector2 Fit(Vector2 centre, float radius, Vector2 screen)
    {
        float margin = radius + ButtonSize / 2f;
        return new Vector2(Math.Clamp(centre.X, margin, Math.Max(margin, screen.X - margin)),
            Math.Clamp(centre.Y, margin, Math.Max(margin, screen.Y - margin)));
    }

    /// <summary>
    /// Opens a ring over the screen of <paramref name="host"/> around <paramref name="centre"/> (screen pixels);
    /// <paramref name="onChosen"/> gets the index of the choice clicked. The ring closes itself.
    /// </summary>
    public static UiRadialMenu Open(Control host, Vector2 centre, IReadOnlyList<Choice> choices, Action<int> onChosen)
    {
        var menu = new UiRadialMenu { Name = "RadialMenu", TopLevel = true, ZIndex = 100, MouseFilter = MouseFilterEnum.Stop, chosen = onChosen };
        var screen = host.GetViewportRect().Size;
        menu.Position = Vector2.Zero;
        menu.Size = screen;
        float radius = Radius(choices.Count);
        menu.Centre = Fit(centre, radius, screen);
        var places = Places(choices.Count, radius);
        for (int i = 0; i < choices.Count; i++)
        {
            var c = choices[i];
            var b = new Button
            {
                Name = $"choice{i}", ThemeTypeVariation = ThemeVariations.RadialMenuButton, Icon = c.Icon, ExpandIcon = true, IconAlignment = HorizontalAlignment.Center,
                ToggleMode = true, ButtonPressed = c.Current, TooltipText = c.Tooltip, Size = new Vector2(ButtonSize, ButtonSize),
                Position = menu.Centre + places[i] - new Vector2(ButtonSize, ButtonSize) / 2f, FocusMode = FocusModeEnum.None,
            };
            int index = i;
            b.Pressed += () => menu.Choose(index);
            menu.AddChild(b);
            menu.buttons.Add(b);
            if (c.Caption.Length == 0) continue;
            var caption = new Label
            {
                Text = c.Caption, ThemeTypeVariation = ThemeVariations.MiniSilk, MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center, Size = new Vector2(ButtonSize, 0),
                Position = new Vector2(0, ButtonSize - 12f),
            };
            b.AddChild(caption);
        }
        host.AddChild(menu);
        return menu;
    }

    /// <summary>
    /// Chooses the choice <paramref name="index"/> and closes the ring.
    /// </summary>
    public void Choose(int index)
    {
        if (closed) return;
        var then = chosen;
        Close();
        then?.Invoke(index);
    }

    /// <summary>
    /// Closes the ring without a choice.
    /// </summary>
    public void Close()
    {
        if (closed) return;
        closed = true;
        chosen = null;
        QueueFree();
        Closed?.Invoke();
    }

    public override void _GuiInput(InputEvent e)
    {
        // a press beside the buttons (they take their own) closes the ring
        if (e is InputEventMouseButton { Pressed: true })
        {
            AcceptEvent();
            Close();
        }
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape } or InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
        {
            GetViewport().SetInputAsHandled();
            Close();
        }
    }
}
