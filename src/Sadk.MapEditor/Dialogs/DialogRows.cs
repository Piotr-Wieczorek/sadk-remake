using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Dialogs;

/// <summary>
/// Rows the Edit and Generate dialogs share (docs/remake/map-editor.md §3): a grid of names and controls, a number, a choice and a
/// seed (§3.7: "Probability and Noise draw from a seed shown in the dialog"). Texts starting with <c>!</c> are text keys.
/// </summary>
[ModApi(Since = "0.3")]
public static class DialogRows
{
    /// <summary>
    /// A grid of two columns: each row a name and its control (the control fills the width).
    /// </summary>
    public static GridContainer Grid(params (string Label, Control Control)[] rows)
    {
        var grid = new GridContainer { Columns = 2 };
        foreach (var (label, control) in rows) Row(grid, label, control);
        return grid;
    }

    /// <summary>
    /// Adds a row of a name and its control to a grid of two columns.
    /// </summary>
    public static void Row(GridContainer grid, string label, Control control)
    {
        grid.AddChild(new Label { Text = Fetch(label), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        grid.AddChild(control);
    }

    /// <summary>
    /// A number between <paramref name="min"/> and <paramref name="max"/> in steps of <paramref name="step"/>.
    /// </summary>
    public static SpinBox Number(double min, double max, double step, double value, Action<double> set)
    {
        var box = new SpinBox { MinValue = min, MaxValue = max, Step = step, Value = value, AllowGreater = false, AllowLesser = false };
        box.ValueChanged += v => set(v);
        return box;
    }

    /// <summary>
    /// A choice among texts (text keys or plain); <paramref name="set"/> gets the chosen index.
    /// </summary>
    public static OptionButton Choice(IEnumerable<string> texts, int selected, Action<int> set)
    {
        var box = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        foreach (var t in texts) box.AddItem(Fetch(t));
        if (selected >= 0 && selected < box.ItemCount) box.Select(selected);
        box.ItemSelected += i => set((int)i);
        return box;
    }

    /// <summary>
    /// A seed: the number, and a button that draws a new one from <paramref name="random"/> (the editor's own random numbers,
    /// <see cref="EditorContext.ToolRandom"/>, never the simulation's). The same seed gives the same result.
    /// </summary>
    public static HBoxContainer Seed(Random random, Func<int> get, Action<int> set)
    {
        var row = new HBoxContainer();
        var number = new SpinBox { MinValue = 0, MaxValue = int.MaxValue, Step = 1, Value = get(), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        number.ValueChanged += v => set((int)v);
        row.AddChild(number);
        var again = new Button { Text = Locale.Fetch("!core.mapeditor.dialog.newseed"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        again.Pressed += () => number.Value = random.Next();
        row.AddChild(again);
        return row;
    }

    static string Fetch(string text) => text.StartsWith('!') ? Locale.Fetch(text) : text;
}
