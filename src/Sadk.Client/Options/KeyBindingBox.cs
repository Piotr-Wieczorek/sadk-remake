using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Options;

/// <summary>
/// The remake's own key binding control in the options panel (the original has none: its keys are fixed,
/// camera-input-cutscenes.md §3.9): the combo boxes' frame (template <c>t_combo</c>'s shape) with the action's first binding in
/// the combo boxes' caption font (<c>Body_Arial</c>). A click waits for the next key or mouse button, which becomes the action's
/// only binding (<see cref="InputActions.Rebind"/>, kept in <c>settings.xml &lt;Input&gt;</c>); Esc while waiting leaves the binding
/// as it was; a right click puts the action back to its default keys.
/// </summary>
public sealed partial class KeyBindingBox : Control, IUiWidget
{
    /// <summary>
    /// The widget kind (<c>controltype="keybinding"</c>, the remake's own: the options' key rows).
    /// </summary>
    public const string Kind = "keybinding";

    Label? text;
    bool waiting, armed;

    /// <summary>
    /// The input action shown and rebound.
    /// </summary>
    public string Action { get; set; } = "";

    /// <summary>
    /// The text shown while waiting for a key.
    /// </summary>
    public const string WaitingKey = "!engine.options.keys.press";

    public void Setup(UiBuilder ui, UiElement e)
    {
        MouseFilter = MouseFilterEnum.Stop;
        ui.Shape(this, e.Child("shape"), e);
        text = new Label
        {
            Name = "Binding", MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            VerticalAlignment = VerticalAlignment.Center, ClipText = true,
        };
        UiFonts.StyleLayout(text, e.Child("button").Attr("font") ?? "Body_Arial");
        text.SetAnchorsPreset(LayoutPreset.FullRect);
        // the caption's left edge of comboboxSettings (the button's text offset −92 from its 19-wide arrow's middle: 7.5 in)
        text.OffsetLeft = 7;
        AddChild(text);
        Refresh();
    }

    /// <summary>
    /// The action's first binding as text, or <c>-</c> without one.
    /// </summary>
    public static string Describe(InputBinding? b)
    {
        return b is null ? "-" : b.Text;
    }

    public void Refresh()
    {
        if (text is null) return;
        if (waiting)
        {
            text.Text = TranslationServer.Translate(WaitingKey);
            return;
        }
        var list = InputSettings.Current.Of(Action);
        text.Text = Describe(list is { Count: > 0 } ? list[0] : null);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && !waiting)
        {
            AcceptEvent();
            Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
            waiting = true;
            armed = false;
            Refresh();
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && !waiting)
        {
            AcceptEvent();
            InputActions.ResetToDefault(Action);
            Refresh();
        }
    }

    public override void _Input(InputEvent e)
    {
        if (!waiting) return;
        // the click that started the wait ends with its release; the binding is the next press
        if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } && !armed)
        {
            armed = true;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventKey { Pressed: true, Echo: false } key)
        {
            GetViewport().SetInputAsHandled();
            waiting = false;
            if (key.PhysicalKeycode != Key.Escape && key.Keycode != Key.Escape)
                InputActions.Rebind(Action, new InputEvent[]
                {
                    new InputEventKey
                    {
                        PhysicalKeycode = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode,
                        ShiftPressed = key.ShiftPressed, CtrlPressed = key.CtrlPressed, AltPressed = key.AltPressed, MetaPressed = key.MetaPressed,
                    },
                });
            Refresh();
        }
        else if (e is InputEventMouseButton { Pressed: true } mb && armed)
        {
            GetViewport().SetInputAsHandled();
            waiting = false;
            InputActions.Rebind(Action, new InputEvent[] { new InputEventMouseButton { ButtonIndex = mb.ButtonIndex } });
            Refresh();
        }
    }
}
