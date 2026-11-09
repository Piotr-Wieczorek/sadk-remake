using System.Globalization;
using Godot;
using Sadk.Engine.Settings;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The controls of a <see cref="SettingsSection"/>, made from its <see cref="SettingsSchema"/> (the options screen's tabs,
/// the map view's quick switches, any mod's panel): a check box for a switch, a list for an enum or listed numbers, a
/// slider with a number field for a number with a range, a field otherwise. A change is written into the section and announced
/// (<see cref="SettingsSection.NotifyChanged"/>), so it applies at once and the game saves it; a change made elsewhere
/// shows here as well. The settings of one child element with more than one shown setting get a heading.
/// <para>
/// Texts are keys of the text tables, which the controls translate (<see cref="SettingsSectionAttribute"/> names them): a
/// label <c>&lt;prefix&gt;.&lt;element&gt;.&lt;attribute&gt;</c>, a heading <c>&lt;prefix&gt;.&lt;element&gt;</c>, an enum value
/// <c>&lt;prefix&gt;.&lt;enum type&gt;.&lt;value&gt;</c>, a listed number <c>&lt;label&gt;.&lt;number&gt;</c> where a table has it (else the
/// number), a hint <c>&lt;label&gt;.tip</c> where a table has it.
/// </para>
/// </summary>
public partial class SettingsForm : VBoxContainer
{
    readonly SettingsSection section = null!;
    readonly List<(SettingInfo Info, Action Refresh)> rows = new();
    bool applying;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public SettingsForm() { }

    /// <param name="section">the settings shown and changed</param>
    /// <param name="tab">only the settings of this tab (<see cref="SettingAttribute.Tab"/>; empty: the section's untabbed
    /// ones); null: all</param>
    /// <param name="only">only these settings (property names), in this order; null: all of the tab</param>
    /// <param name="except">settings left out (property names)</param>
    /// <param name="headings">group headings for elements with more than one shown setting</param>
    public SettingsForm(SettingsSection section, string? tab = null, IReadOnlyList<string>? only = null,
        IReadOnlyCollection<string>? except = null, bool headings = true)
    {
        this.section = section;
        var schema = SettingsSchema.Of(section.GetType());
        Name = schema.Element;
        ThemeTypeVariation = ThemeVariations.FormColumn;
        IEnumerable<SettingInfo> shown = only is null
            ? schema.Settings.Where(s => tab is null || s.Tab == tab)
            : only.Select(n => schema.Find(n) ?? throw new ArgumentException($"{schema.Type.Name} has no setting {n}"));
        var list = shown.Where(s => except is null || !except.Contains(s.Name)).ToList();
        string? element = null;
        foreach (var s in list)
        {
            // the section's own element has no heading (the tab or the screen names it)
            if (headings && s.Element.Length > 0 && s.Element != element && list.Count(o => o.Element == s.Element) > 1)
            {
                if (GetChildCount() > 0) AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
                AddChild(Heading(s.HeadingKey));
            }
            element = s.Element;
            AddRow(s);
        }
    }

    /// <summary>
    /// A heading in the forms' style (the original's Chapter Garamond role, <see cref="UiFonts"/>), for rows a screen adds
    /// of its own.
    /// </summary>
    public static Label Heading(string key)
    {
        return UiFonts.Style(new Label { Text = key }, GaramondRole.Chapter);
    }

    /// <summary>
    /// A labelled row in the forms' style, for controls a screen adds of its own.
    /// </summary>
    public static HBoxContainer Row(string labelKey, Control control)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = labelKey, CustomMinimumSize = new Vector2(260, 0), VerticalAlignment = VerticalAlignment.Center });
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(control);
        return row;
    }

    public override void _EnterTree()
    {
        if (section is null) return;
        section.Changed += Refresh;
        Refresh();
    }

    public override void _ExitTree()
    {
        if (section is not null) section.Changed -= Refresh;
    }

    /// <summary>
    /// Shows the section's values again (they changed elsewhere).
    /// </summary>
    public void Refresh()
    {
        if (applying) return;
        foreach (var (_, refresh) in rows) refresh();
    }

    void Changed(SettingInfo s, object value)
    {
        if (Equals(s.Get(section), value)) return;
        s.Set(section, value);
        applying = true;
        try { section.NotifyChanged(); }
        finally { applying = false; }
    }

    void AddRow(SettingInfo s)
    {
        string? tip = Locale.Current?.TryFetch(s.TextKey + ".tip", out _) == true ? s.TextKey + ".tip" : null;
        if (s.Type == typeof(bool))
        {
            var c = new CheckBox { Text = s.TextKey, Name = s.Name, TooltipText = tip ?? "" };
            c.Toggled += v => Changed(s, v);
            rows.Add((s, () => c.SetPressedNoSignal((bool)s.Get(section))));
            AddChild(c);
            return;
        }
        Control control;
        if (s.Type.IsEnum)
        {
            var o = new OptionButton { Name = s.Name };
            var values = Enum.GetValues(s.Type).Cast<object>().ToArray();
            foreach (var v in values) o.AddItem(s.ValueKey(v));
            o.ItemSelected += i => Changed(s, values[i]);
            rows.Add((s, () => o.Select(Array.IndexOf(values, s.Get(section)))));
            control = o;
        }
        else if (s.Choices is { Length: > 0 } choices && s.IsInteger)
        {
            var o = new OptionButton { Name = s.Name };
            var listed = new List<int>(choices);
            void Fill()
            {
                o.Clear();
                foreach (var n in listed)
                {
                    var key = s.ChoiceKey(n);
                    bool named = Locale.Current?.TryFetch(key, out _) == true;
                    o.AddItem(named ? key : n.ToString(CultureInfo.InvariantCulture));
                }
            }
            Fill();
            o.ItemSelected += i => Changed(s, listed[(int)i]);
            rows.Add((s, () =>
            {
                // a value of the file that is not listed is offered as it is
                int v = (int)s.Get(section);
                if (!listed.Contains(v)) { listed.Add(v); listed.Sort(); Fill(); }
                o.Select(listed.IndexOf(v));
            }));
            control = o;
        }
        else if (s.IsNumber && s.HasRange)
        {
            var box = new HBoxContainer();
            var slider = new HSlider { MinValue = s.Min, MaxValue = s.Max, Step = s.Step, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            // the number beside the slider is a field: a value is typed as well as dragged (wide ranges, exact values)
            var typed = new SpinBox
            {
                MinValue = s.Min, MaxValue = s.Max, Step = s.Step, Name = s.Name, CustomMinimumSize = new Vector2(84, 0),
                Alignment = HorizontalAlignment.Right, SelectAllOnFocus = true,
            };
            slider.ValueChanged += v =>
            {
                typed.SetValueNoSignal(v);
                Changed(s, s.FromNumber(v));
            };
            typed.ValueChanged += v =>
            {
                slider.SetValueNoSignal(v);
                Changed(s, s.FromNumber(v));
            };
            rows.Add((s, () =>
            {
                double v = Convert.ToDouble(s.Get(section), CultureInfo.InvariantCulture);
                slider.SetValueNoSignal(v);
                typed.SetValueNoSignal(v);
            }));
            box.AddChild(slider);
            box.AddChild(typed);
            control = box;
        }
        else if (s.IsNumber)
        {
            var spin = new SpinBox { AllowGreater = true, AllowLesser = true, Step = s.Step, Name = s.Name };
            spin.ValueChanged += v => Changed(s, s.FromNumber(v));
            rows.Add((s, () => spin.SetValueNoSignal(Convert.ToDouble(s.Get(section), CultureInfo.InvariantCulture))));
            control = spin;
        }
        else
        {
            var edit = new LineEdit { Name = s.Name };
            edit.TextSubmitted += t => Changed(s, t);
            edit.FocusExited += () => Changed(s, edit.Text);
            rows.Add((s, () => edit.Text = (string)s.Get(section)));
            control = edit;
        }
        control.TooltipText = tip ?? "";
        AddChild(Row(s.TextKey, control));
    }
}
