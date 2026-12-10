using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The tool panel's rows for what a copy puts down (<see cref="PasteOptions"/>; Copy and Rotate, docs/remake/map-editor.md
/// §4.3): a check box per category, flip x and y where the mode turns copies over, and the height. Ambient sounds and caves are
/// shown switched off: the editor does not edit them yet.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PasteOptionsPanel
{
    readonly Func<PasteOptions> options;
    readonly Action changed;
    readonly List<(CheckBox Box, Func<PasteOptions, bool> Get)> checks = new();
    OptionButton? height;
    bool filling;

    /// <param name="options">the options the rows show and change</param>
    /// <param name="changed">called after a row changed them</param>
    public PasteOptionsPanel(Func<PasteOptions> options, Action changed)
    {
        this.options = options;
        this.changed = changed;
    }

    /// <summary>
    /// The rows, in one column (the tool panel is narrow); with <paramref name="flips"/> the check boxes flip x and flip y.
    /// </summary>
    public Control Build(bool flips)
    {
        var box = new VBoxContainer();
        checks.Clear();
        void Check(string text, Func<PasteOptions, bool> get, Action<PasteOptions, bool> set, bool enabled = true)
        {
            var c = OptionRows.Check(text, get(options()), on =>
            {
                if (filling) return;
                set(options(), on);
                changed();
            });
            c.Disabled = !enabled;
            checks.Add((c, get));
            box.AddChild(c);
        }
        Check("!core.mapeditor.copy.patterns", o => o.Patterns, (o, v) => o.Patterns = v);
        Check("!core.mapeditor.copy.deposits", o => o.Deposits, (o, v) => o.Deposits = v);
        Check("!core.mapeditor.copy.animals", o => o.Animals, (o, v) => o.Animals = v);
        Check("!core.mapeditor.copy.doodads", o => o.Doodads, (o, v) => o.Doodads = v);
        Check("!core.mapeditor.copy.blocking", o => o.BlockingDoodads, (o, v) => o.BlockingDoodads = v);
        Check("!core.mapeditor.copy.resources", o => o.Resources, (o, v) => o.Resources = v);
        Check("!core.mapeditor.copy.ambients", o => o.Ambients, (o, v) => o.Ambients = v, enabled: false);
        Check("!core.mapeditor.copy.caves", o => o.Caves, (o, v) => o.Caves = v, enabled: false);
        if (flips)
        {
            Check("!core.mapeditor.copy.flipx", o => o.FlipX, (o, v) => o.FlipX = v);
            Check("!core.mapeditor.copy.flipy", o => o.FlipY, (o, v) => o.FlipY = v);
        }

        var heightRow = new HBoxContainer();
        heightRow.AddChild(new Label { Text = "!core.mapeditor.copy.height", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        height = new OptionButton();
        foreach (var h in Enum.GetValues<HeightPaste>())
            height.AddItem(Locale.Fetch($"!core.mapeditor.copy.height.{h.ToString().ToLowerInvariant()}"), (int)h);
        height.ItemSelected += i =>
        {
            if (filling) return;
            options().Height = (HeightPaste)(int)i;
            changed();
        };
        heightRow.AddChild(height);
        box.AddChild(heightRow);
        Fill();
        return box;
    }

    /// <summary>
    /// The rows show the options again (a preset was taken over).
    /// </summary>
    public void Fill()
    {
        filling = true;
        var o = options();
        foreach (var (box, get) in checks) box.SetPressedNoSignal(get(o));
        height?.Select((int)o.Height);
        filling = false;
    }
}
