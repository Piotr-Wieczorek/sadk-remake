using System.Globalization;
using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Options;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// What a set-up row's slot column builds a control from (<see cref="SlotControlKind.Element"/>): the templates core.game's
/// layout patch adds to the set-up layouts (<c>patches/slot-settings.xml</c>: <see cref="ComboTemplate"/>,
/// <see cref="EditTemplate"/>) and the step between two of the column's controls, the step of the row's own kind and tribe
/// combos (<c>PlayerType</c> at y 3, <c>PlayerTribe</c> at y 22: 19, [known: data] <c>menufreegame.xml</c>,
/// <c>lobbySetupGameDialog.xml</c>), read from the template's <c>spacing</c>.
/// </summary>
/// <param name="Spacing">the y step from one control to the next</param>
[ModApi(Since = "0.4")]
public sealed record SlotColumnPlace(float Spacing)
{
    /// <summary>
    /// The template of a combo box of the column (the row's own <c>MatchmakingCombobox</c>, 106 × 18).
    /// </summary>
    public const string ComboTemplate = "SlotSettingCombo";

    /// <summary>
    /// The template of an edit field of the column (106 × 18).
    /// </summary>
    public const string EditTemplate = "SlotSettingEdit";

    /// <summary>
    /// The control's place: <paramref name="index"/> steps below the column's top.
    /// </summary>
    public XElement Deployment(int index) =>
        new("deployment", new XAttribute("offset", string.Create(CultureInfo.InvariantCulture, $"0 {index * Spacing}")));
}

/// <summary>
/// A kind of control of the set-ups' slot column (docs/remake/mods.md §6.2, the slot scope): which slot settings it shows
/// (<see cref="OptionsItem"/>, as the options make one of a mod's setting), its layout element in the column (made from
/// the column's templates, <see cref="SlotColumnPlace"/>, so that it looks like the row's own combos), and how the built
/// control is bound to the slot's value. The base kinds (<see cref="SlotControlKinds.Base"/>) show a switch, a list, a range's
/// steps and a free text; a mod registers its own on <see cref="SlotControlKinds.Registry"/>, tried before them.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class SlotControlKind
{
    /// <summary>
    /// Whether this kind shows the item.
    /// </summary>
    public abstract bool Shows(OptionsItem item);

    /// <summary>
    /// The item's control as a layout element named <see cref="OptionsItem.ControlName"/>, the <paramref name="index"/>th of the
    /// column (<see cref="SlotColumnPlace.Deployment"/>). Its tip is the item's label: the column's controls have no captions,
    /// as the row's own combos have none.
    /// </summary>
    public abstract XElement Element(OptionsItem item, SlotColumnPlace place, int index);

    /// <summary>
    /// Binds the control the layout built from <see cref="Element"/>; returns what shows the slot's value again (after the
    /// row's refresh), or null.
    /// </summary>
    public abstract Action? Bind(Control control, OptionsItem item, OptionsValue value);

    /// <summary>
    /// A combo box of the column: the template <see cref="SlotColumnPlace.ComboTemplate"/> with <paramref name="entries"/>.
    /// </summary>
    public static XElement Combo(string name, IReadOnlyList<string> entries, string tip, SlotColumnPlace place, int index)
    {
        var e = new XElement(name, new XAttribute("controltype", "comboboxnew"), new XAttribute("template", SlotColumnPlace.ComboTemplate),
            new XAttribute("size", entries.Count.ToString(CultureInfo.InvariantCulture)));
        for (int i = 0; i < entries.Count; i++) e.Add(new XAttribute($"string{i}", entries[i]));
        e.Add(place.Deployment(index), new XElement("button", new XElement("tip", new XAttribute("description", tip))));
        return e;
    }

    /// <summary>
    /// An edit field of the column: the template <see cref="SlotColumnPlace.EditTemplate"/>.
    /// </summary>
    public static XElement Edit(string name, string tip, SlotColumnPlace place, int index) =>
        new(name, new XAttribute("controltype", "editex"), new XAttribute("template", SlotColumnPlace.EditTemplate), place.Deployment(index),
            new XElement("tip", new XAttribute("description", tip)));
}

/// <summary>
/// The control kinds of the slot column (<see cref="SlotControlKind"/>): the mods' registered ones in their order, then the base
/// kinds.
/// <code><![CDATA[
/// ctx.Register(SlotControlKinds.Registry, "mymod.colour", new ColourSlotControl());   // shows the settings it Shows
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class SlotControlKinds
{
    /// <summary>
    /// The mods' control kinds, in the order registered.
    /// </summary>
    public static readonly RegistryKey<SlotControlKind> Registry = new("core.game.slotControls", RegistryTie.Registration);

    /// <summary>
    /// The base kinds in their order: a switch (a <c>bool</c>: a combo box of off and on), a list (an enum or a mod's choices: a
    /// combo box), a range (a number with a range: a combo box of its steps, <see cref="Steps"/>), a free text (any other: an
    /// edit field).
    /// </summary>
    public static IReadOnlyList<SlotControlKind> Base { get; } =
        new SlotControlKind[] { new SwitchControl(), new ListControl(), new RangeControl(), new TextControl() };

    /// <summary>
    /// The kind that shows an item: the first registered one that shows it, else the first base kind; null for none.
    /// </summary>
    public static SlotControlKind? Of(OptionsItem item) =>
        Registry.Current.Entries.Select(e => e.Value).Concat(Base).FirstOrDefault(k => k.Shows(item));

    /// <summary>
    /// The values a range's combo offers: its offered numbers when the declaration names some, else from the low end to the high
    /// one in its step (without one, the smallest of 1, 2, 5, 10, 20, 25, 50, 100 … that makes at most 16 steps; a whole number's
    /// step at least 1), the ends and the default always among them, ascending.
    /// </summary>
    public static IReadOnlyList<double> Steps(SettingDescriptor d)
    {
        var values = new SortedSet<double>();
        if (d.Offered is { Count: > 0 } offered)
            foreach (var v in offered)
                if (v >= d.Min && v <= d.Max) values.Add(v);
        if (values.Count == 0)
        {
            double step = d.Step is > 0 ? d.Step : NiceStep((d.Max - d.Min) / 16);
            if (d.Default is int or long) step = Math.Max(1, Math.Ceiling(step));
            for (double v = Math.Ceiling(d.Min / step) * step; v < d.Max; v += step) values.Add(Math.Round(v, 6));
        }
        values.Add(d.Min);
        values.Add(d.Max);
        values.Add(Convert.ToDouble(d.Default, CultureInfo.InvariantCulture));
        return values.ToList();
    }

    static double NiceStep(double atLeast)
    {
        if (!(atLeast > 0)) return 1;
        double scale = Math.Pow(10, Math.Floor(Math.Log10(atLeast)));
        foreach (var m in new[] { 1.0, 2.0, 2.5, 5.0, 10.0 })
            if (m * scale >= atLeast) return m * scale;
        return 10 * scale;
    }

    sealed class SwitchControl : SlotControlKind
    {
        public override bool Shows(OptionsItem item) => item.Descriptor.Default is bool;

        public override XElement Element(OptionsItem item, SlotColumnPlace place, int index) =>
            Combo(item.ControlName, OptionsLayout.OffOn, item.Label, place, index);

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value)
        {
            if (control is not UiCombo combo) return null;
            combo.ItemSelected += i => value.Set(i == 1);
            return () => combo.Selected = (bool)value.Get() ? 1 : 0;
        }
    }

    sealed class ListControl : SlotControlKind
    {
        public override bool Shows(OptionsItem item) => item.Choices is { Count: > 0 };

        public override XElement Element(OptionsItem item, SlotColumnPlace place, int index) =>
            Combo(item.ControlName, item.Choices!.Select(c => c.Text).ToList(), item.Label, place, index);

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value) => BindList(control, item.Choices!, value);
    }

    sealed class RangeControl : SlotControlKind
    {
        public override bool Shows(OptionsItem item) => item.Descriptor.IsNumber && item.Descriptor.HasRange;

        public override XElement Element(OptionsItem item, SlotColumnPlace place, int index) =>
            Combo(item.ControlName, Choices(item.Descriptor).Select(c => c.Text).ToList(), item.Label, place, index);

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value) => BindList(control, Choices(item.Descriptor), value);

        static IReadOnlyList<(object Value, string Text)> Choices(SettingDescriptor d) =>
            Steps(d).Select(v => (d.FromNumber(v), SettingValue.Format(d.FromNumber(v)))).ToList();
    }

    sealed class TextControl : SlotControlKind
    {
        public override bool Shows(OptionsItem item) => item.FreeText;

        public override XElement Element(OptionsItem item, SlotColumnPlace place, int index) => Edit(item.ControlName, item.Label, place, index);

        public override Action? Bind(Control control, OptionsItem item, OptionsValue value)
        {
            if (control is not UiEdit edit) return null;
            bool showing = false;
            edit.TextChanged += text =>
            {
                if (showing) return;
                if (item.Descriptor.Parse(text) is { } v && item.Descriptor.Accepts(v)) value.Set(v);
            };
            return () =>
            {
                if (edit.HasFocus()) return;
                showing = true;
                try { edit.SetText(SettingValue.Format(value.Get())); }
                finally { showing = false; }
            };
        }
    }

    // a combo of listed values: the choice sets its value, a value is shown by its text (a value the list lacks: none chosen)
    static Action? BindList(Control control, IReadOnlyList<(object Value, string Text)> choices, OptionsValue value)
    {
        if (control is not UiCombo combo) return null;
        combo.ItemSelected += i =>
        {
            if (i >= 0 && i < choices.Count) value.Set(choices[i].Value);
        };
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

/// <summary>
/// The slot column of the match set-ups (docs/remake/mods.md §6.2, the slot scope): the mod set's listed slot settings
/// (<see cref="ModSettings.IsListed"/>), each a control of its kind (<see cref="SlotControlKinds"/>) in every player row of the
/// free game (<see cref="FreeGamePanel"/>) and of a room (<c>LobbySetupGameDialog</c>), under the row's kind and tribe. A row
/// shows the slot's value (<see cref="Sadk.Engine.Simulation.MatchSlot.Values"/>, else the declared default) and sets it; a value
/// equal to the default is taken away, so a slot holds a value only where it differs (the set-up's bytes stay the original's
/// while every slot keeps the defaults). A set without slot settings changes nothing of the rows.
/// <para>
/// The column's place is data: core.game's layout patch (<c>patches/slot-settings.xml</c>) adds the templates
/// <see cref="Template"/>, <see cref="SlotColumnPlace.ComboTemplate"/> and <see cref="SlotColumnPlace.EditTemplate"/> to both
/// layouts, and <see cref="Into"/> puts a container of <see cref="Template"/> into the row template of a copy of the layout,
/// one element per setting. Three controls fill the room below the tribe in the original's rows; a fourth and more stand
/// below them, over the row's lower edge.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SlotColumn
{
    /// <summary>
    /// The container's template in the set-up layouts: its deployment is the column's place in a row, its <c>spacing</c> the
    /// step between two controls.
    /// </summary>
    public const string Template = "SlotSettingsTemplate";

    /// <summary>
    /// The container's name in a row.
    /// </summary>
    public const string ContainerName = "SlotSettings";

    /// <summary>
    /// The row template of both set-up layouts.
    /// </summary>
    public const string RowTemplate = "PlayerSetupTemplate";

    /// <summary>
    /// The slot settings the column shows, in the order the mods declared them (the load order, then each mod's own order), each
    /// as the options would show it (<see cref="OptionsItem.OfMod"/>: its label and its choices' texts by their text keys where a
    /// table has them).
    /// </summary>
    public IReadOnlyList<OptionsItem> Items { get; }

    /// <summary>
    /// The column of a mod set's listed slot settings.
    /// </summary>
    public SlotColumn(ModSettings settings, Func<string, bool> hasText)
    {
        var order = settings.Declarations.Select((d, i) => (d, i)).ToDictionary(x => x.d.Name, x => x.i, StringComparer.Ordinal);
        Items = settings.OfScope(SettingScope.Slot).Where(d => settings.IsListed(d.Name)).OrderBy(d => order[d.Name])
            .Select(d => ItemOf(d, hasText)).ToList();
    }

    /// <summary>
    /// A slot setting as the column shows it: <see cref="OptionsItem.OfMod"/>'s label and choices, its control named
    /// <c>slot&lt;name&gt;</c>.
    /// </summary>
    public static OptionsItem ItemOf(SettingDescriptor d, Func<string, bool> hasText)
    {
        var item = OptionsItem.OfMod(d, hasText);
        return new OptionsItem
        {
            Descriptor = d, ControlName = "slot" + OptionsLayout.KeyName(d.Name), Label = item.Label, Choices = item.Choices,
            FreeText = item.FreeText,
        };
    }

    /// <summary>
    /// The host's check of a slot value a player sends for its own slot (<c>NetSessionOptions.AcceptSlotValue</c>): a slot
    /// setting the mod set declares, a value of its type that its declaration accepts (a choice, a number within the range).
    /// </summary>
    public static Func<string, string, bool> Accepts(ModSettings settings) => (name, text) =>
        settings.Find(name) is { Scope: SettingScope.Slot } d && d.Parse(text) is { } v && d.Accepts(v);

    /// <summary>
    /// Whether the column has a control to show.
    /// </summary>
    public bool Any => Items.Count > 0;

    /// <summary>
    /// A copy of a set-up layout whose row template holds the column (<see cref="ContainerName"/> of <see cref="Template"/>, an
    /// element per item); the layout itself when the column is empty or the layout lacks the row template or the column's
    /// template (a mod's layout that replaced them: the column is not shown, with a line in the log).
    /// </summary>
    public XDocument? Into(XDocument? layout)
    {
        if (!Any || layout?.Root is not { } root) return layout;
        var templateOf = root.Element(Template);
        if (root.Element(RowTemplate) is null || templateOf is null)
        {
            GD.PrintErr($"core.game.slotcolumn: the layout {root.Name.LocalName} has no {RowTemplate} or {Template}; the slot settings are not shown");
            return layout;
        }
        var copy = new XDocument(layout);
        var place = new SlotColumnPlace(float.TryParse((string?)templateOf.Attribute("spacing"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 19f);
        var container = new XElement(ContainerName, new XAttribute("controltype", "Picture"), new XAttribute("template", Template));
        for (int i = 0; i < Items.Count; i++)
            if (SlotControlKinds.Of(Items[i]) is { } kind) container.Add(kind.Element(Items[i], place, i));
        copy.Root!.Element(RowTemplate)!.Add(container);
        return copy;
    }

    /// <summary>
    /// Binds a built row's column: <paramref name="values"/> gives the slot's values as the set-up holds them, <paramref name="set"/>
    /// takes a setting's new text (null: the default, no value of its own). Returns what shows the slot's values again, null when
    /// the row has no column.
    /// </summary>
    public SlotColumnRow? Bind(Control row, Func<IReadOnlyDictionary<string, string>> values, Action<string, string?> set)
    {
        if (!Any || row.FindChild(ContainerName, false, false) is not Control container) return null;
        var refresh = new List<Action>();
        var controls = new List<Control>();
        foreach (var item in Items)
        {
            if (container.FindChild(item.ControlName, false, false) is not Control control || SlotControlKinds.Of(item) is not { } kind) continue;
            var d = item.Descriptor;
            object Get() => values().TryGetValue(d.Name, out var text) && d.Parse(text) is { } v && d.Accepts(v) ? v : d.Default;
            void Set(object v)
            {
                var text = d.Format(v);
                set(d.Name, text == d.Format(d.Default) ? null : text);
            }
            if (kind.Bind(control, item, new OptionsValue(Get, Set)) is { } show) refresh.Add(show);
            controls.Add(control);
        }
        return new SlotColumnRow(container, controls, refresh);
    }
}

/// <summary>
/// A row's bound slot column (<see cref="SlotColumn.Bind"/>): <see cref="Refresh"/> shows the slot's values again,
/// <see cref="Show"/> shows or hides the column and lets its controls be changed or not.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SlotColumnRow(Control container, IReadOnlyList<Control> controls, IReadOnlyList<Action> refresh)
{
    /// <summary>
    /// The row's controls, in the column's order.
    /// </summary>
    public IReadOnlyList<Control> Controls => controls;

    /// <summary>
    /// Shows the slot's values again.
    /// </summary>
    public void Refresh()
    {
        foreach (var r in refresh) r();
    }

    /// <summary>
    /// The column is shown for a row that holds a player (<paramref name="visible"/>), and can be changed where the row's player may
    /// be changed (<paramref name="editable"/>).
    /// </summary>
    public void Show(bool visible, bool editable)
    {
        if (container.Visible != visible) container.Visible = visible;
        foreach (var c in controls)
        {
            if (c is UiCombo combo) combo.Enabled = editable;
            else c.MouseFilter = editable ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        }
    }
}
