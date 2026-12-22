using System.Globalization;
using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Core.Game.Rendering.Options;

/// <summary>
/// A setting as one control of the options shows it (docs/remake/mods.md §6.2): its descriptor, the control's name in the layout,
/// its label and, for a list, each value with its entry's text; made from an engine section's setting (<see cref="OfEngine"/>)
/// or a mod's (<see cref="OfMod"/>). The control kind is chosen by what the item is (<see cref="OptionsControlKinds.Of"/>), not
/// by its name.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class OptionsItem
{
    /// <summary>
    /// What the setting is (an engine setting's <see cref="SettingInfo.Descriptor"/> or a mod's declaration).
    /// </summary>
    public required SettingDescriptor Descriptor { get; init; }

    /// <summary>
    /// The control's element name in the layout (<c>gfxShadows</c>, <c>modcore_game_camera_style</c>).
    /// </summary>
    public required string ControlName { get; init; }

    /// <summary>
    /// The label's text key, or its text as shown.
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// The values a list offers in their order, each with its entry's text key or text; null for a setting that is no list.
    /// </summary>
    public IReadOnlyList<(object Value, string Text)>? Choices { get; init; }

    /// <summary>
    /// Whether a setting no other kind shows is an edit field (a mod's); an engine setting without a kind is not shown.
    /// </summary>
    public bool FreeText { get; init; }

    /// <summary>
    /// An engine section's setting: named <c>&lt;section's prefix&gt;&lt;property&gt;</c>, labelled by its text key; an enum
    /// lists its values by their text keys, a number with offered values those values (by their keys where a table has them).
    /// </summary>
    public static OptionsItem OfEngine(SettingsSectionEntry section, SettingInfo s, Func<string, bool> hasText) => new()
    {
        Descriptor = section.Descriptor(s),
        ControlName = section.ControlPrefix + s.Name,
        Label = s.TextKey,
        Choices = s.Type.IsEnum ? Enum.GetValues(s.Type).Cast<object>().Select(v => (v, s.ValueKey(v))).ToList()
            : s.IsInteger && s.Choices is { Length: > 0 } choices
                ? choices.Select(c => ((object)c, hasText(s.ChoiceKey(c)) ? s.ChoiceKey(c) : c.ToString(CultureInfo.InvariantCulture))).ToList()
            : null,
    };

    /// <summary>
    /// A mod's setting: named <c>mod&lt;name&gt;</c>, labelled <c>!&lt;name&gt;</c> where a table has it, else by its
    /// description or name; a list of choices offers them by <c>!&lt;name&gt;.&lt;choice&gt;</c> where a table has it.
    /// </summary>
    public static OptionsItem OfMod(SettingDescriptor d, Func<string, bool> hasText) => new()
    {
        Descriptor = d,
        ControlName = "mod" + OptionsLayout.KeyName(d.Name),
        Label = hasText("!" + d.Name) ? "!" + d.Name : d.Description.Length > 0 ? d.Description : d.Name,
        Choices = d.Choices is { Count: > 0 } choices
            ? choices.Select((c, i) => (d.ChoiceValue(i), hasText($"!{d.Name}.{c}") ? $"!{d.Name}.{c}" : c)).ToList()
            : null,
        FreeText = true,
    };
}

/// <summary>
/// How a bound control reads and changes its setting: <see cref="Get"/> the value to show, <see cref="Set"/> a value the player
/// chose (the panel's own checks: none while it shows values, none that the descriptor refuses).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record OptionsValue(Func<object> Get, Action<object> Set);

/// <summary>
/// A kind of control of the options (docs/remake/mods.md §6.2): which items it shows, its layout element (made from the options
/// layout's own templates, so that it looks as the original's), and how the built control is bound to its setting. The base
/// kinds (<see cref="OptionsControlKinds.Base"/>) show a switch, a list, a range and a free text; a mod registers its own on
/// <see cref="OptionsControlKinds.Registry"/>, tried before them.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class OptionsControlKind
{
    /// <summary>
    /// Whether this kind shows the item.
    /// </summary>
    public abstract bool Shows(OptionsItem item);

    /// <summary>
    /// The item's control as a layout element named <see cref="OptionsItem.ControlName"/>.
    /// </summary>
    public abstract XElement Element(OptionsItem item);

    /// <summary>
    /// Binds the control the layout built from <see cref="Element"/>; returns what shows the setting's value again (after the
    /// panel shows its values and after a change), or null.
    /// </summary>
    public abstract Action? Bind(Control control, OptionsItem item, OptionsValue value);
}

/// <summary>
/// The control kinds of the options (<see cref="OptionsControlKind"/>): the mods' registered ones in their order, then the base
/// kinds.
/// <code><![CDATA[
/// ctx.Register(OptionsControlKinds.Registry, "mymod.colour", new ColourControl());   // shows the settings ColourControl.Shows takes
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class OptionsControlKinds
{
    /// <summary>
    /// The mods' control kinds, in the order registered.
    /// </summary>
    public static readonly RegistryKey<OptionsControlKind> Registry = new("core.game.optionsControls", RegistryTie.Registration);

    /// <summary>
    /// The base kinds in their order: a switch (a <c>bool</c>: a combo box of off and on), a list (an enum, a mod's choices, an
    /// engine number's offered values: a combo box), a range (a number with a range: a slider with its typed value), a free text
    /// (a mod's other settings: an edit field).
    /// </summary>
    public static IReadOnlyList<OptionsControlKind> Base { get; } =
        new OptionsControlKind[] { new SwitchControl(), new ListControl(), new RangeControl(), new TextControl() };

    /// <summary>
    /// The kind that shows an item: the first registered one that shows it, else the first base kind; null for none.
    /// </summary>
    public static OptionsControlKind? Of(OptionsItem item) =>
        Registry.Current.Entries.Select(e => e.Value).Concat(Base).FirstOrDefault(k => k.Shows(item));

    sealed class SwitchControl : OptionsControlKind
    {
        public override bool Shows(OptionsItem item) => item.Descriptor.Default is bool;

        public override XElement Element(OptionsItem item) => OptionsLayout.Combo(item.ControlName, OptionsLayout.OffOn, item.Label);

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value)
        {
            if (control is not UiCombo combo) return null;
            combo.ItemSelected += i => value.Set(i == 1);
            return () => combo.Selected = (bool)value.Get() ? 1 : 0;
        }
    }

    sealed class ListControl : OptionsControlKind
    {
        public override bool Shows(OptionsItem item) => item.Choices is { Count: > 0 };

        public override XElement Element(OptionsItem item) =>
            OptionsLayout.Combo(item.ControlName, item.Choices!.Select(c => c.Text).ToList(), item.Label);

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value)
        {
            if (control is not UiCombo combo) return null;
            var choices = item.Choices!;
            combo.ItemSelected += i =>
            {
                if (i >= 0 && i < choices.Count) value.Set(choices[i].Value);
            };
            // a value by its text, so that a choice's name and the value it stands for match
            return () =>
            {
                var shown = SettingValue.Format(value.Get());
                int at = -1;
                for (int i = 0; i < choices.Count && at < 0; i++)
                    if (SettingValue.Format(choices[i].Value) == shown) at = i;
                combo.Selected = at;
            };
        }
    }

    sealed class RangeControl : OptionsControlKind
    {
        public override bool Shows(OptionsItem item) => item.Descriptor.IsNumber && item.Descriptor.HasRange;

        public override XElement Element(OptionsItem item)
        {
            var d = item.Descriptor;
            var (snap, format) = OptionsLayout.SliderOf(d);
            return OptionsLayout.RangeSlider(item.ControlName, item.Label, d.Min, d.Max, snap, format);
        }

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value)
        {
            if (control is not UiSlider slider) return null;
            var d = item.Descriptor;
            double Number() => Convert.ToDouble(value.Get(), CultureInfo.InvariantCulture);
            slider.ValueChanged += v => value.Set(OptionsLayout.SettingValue(d, v));
            void Show() => slider.SetValue(OptionsLayout.SliderValue(d, Number()), notify: false);
            var typed = BindTyped(slider, d, OptionsLayout.SliderOf(d).Format, Number, x => value.Set(d.FromNumber(d.Default is int ? Math.Round(x) : x)));
            return typed is null ? Show : () =>
            {
                Show();
                typed();
            };
        }

        // the typed value (OptionsLayout.TypedValue): the field shows the setting's value, a number typed into it within the range
        // sets the setting as typed (not snapped to the slider's positions) and moves the slider; what is not a number of the range
        // changes nothing, and the field shows the value again when it loses the focus
        static Action? BindTyped(UiSlider slider, SettingDescriptor d, string format, Func<double> number, Action<double> set)
        {
            double min = d.Min, max = d.Max;
            if (slider.FindChild(OptionsLayout.TypedValue, false, false) is not UiEdit edit || !(max > min)) return null;
            bool typing = false;
            // the shown text is rounded by the format: showing it must not set it
            void Show()
            {
                if (typing) return;
                typing = true;
                try { edit.SetText(UiSlider.Printf(format, number())); }
                finally { typing = false; }
            }
            edit.TextChanged += text =>
            {
                if (typing) return;
                if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) || x < min || x > max) return;
                typing = true;
                try
                {
                    set(x);
                    slider.SetValue((float)((number() - min) / (max - min)), notify: false);
                }
                finally { typing = false; }
            };
            // the slider's own handler set the value before this one
            slider.ValueChanged += _ => Show();
            edit.FocusExited += Show;
            return () =>
            {
                if (!edit.HasFocus()) Show();
            };
        }
    }

    sealed class TextControl : OptionsControlKind
    {
        public override bool Shows(OptionsItem item) => item.FreeText;

        public override XElement Element(OptionsItem item) => OptionsLayout.Edit(item.ControlName, item.Label);

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value)
        {
            if (control is not UiEdit edit) return null;
            edit.TextChanged += text =>
            {
                if (item.Descriptor.Parse(text) is { } v) value.Set(v);
            };
            return () => edit.SetText(SettingValue.Format(value.Get()));
        }
    }
}
