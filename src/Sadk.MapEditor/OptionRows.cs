using Godot;
using Sadk.Engine;

namespace Core.MapEditor;

/// <summary>
/// Rows of the current tool's panel (docs/remake/map-editor.md §2): an option's name with its control, kept in step with the
/// value when something else changes it (Ctrl + scroll changes the radius while the slider shows it).
/// </summary>
[ModApi(Since = "0.3")]
public static class OptionRows
{
    /// <summary>
    /// A name, a slider of whole numbers and the value: the slider sets the value; the row follows <paramref name="get"/> when
    /// <paramref name="tools"/> announces a change.
    /// </summary>
    public static Control Slider(string text, int min, int max, Func<int> get, Action<int> set, ToolOptions? tools = null)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(110, 0) });
        var slider = new HSlider
        {
            MinValue = min, MaxValue = max, Step = 1, Value = get(), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(120, 0),
        };
        var value = new Label { Text = get().ToString(), CustomMinimumSize = new Vector2(32, 0), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        slider.ValueChanged += v =>
        {
            set((int)v);
            value.Text = get().ToString();
        };
        row.AddChild(slider);
        row.AddChild(value);
        if (tools is not null)
        {
            void Follow()
            {
                slider.SetValueNoSignal(get());
                value.Text = get().ToString();
            }
            tools.Changed += Follow;
            row.TreeExiting += () => tools.Changed -= Follow;
        }
        return row;
    }

    /// <summary>
    /// A check box with a name.
    /// </summary>
    public static CheckBox Check(string text, bool on, Action<bool> set)
    {
        var box = new CheckBox { Text = text, ButtonPressed = on };
        box.Toggled += v => set(v);
        return box;
    }
}
