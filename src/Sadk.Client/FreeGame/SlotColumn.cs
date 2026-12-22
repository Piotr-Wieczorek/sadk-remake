using System.Globalization;
using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Options;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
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
    /// The template of an edit field of the column (106 × 18): the look of the room's own text fields, the password's and the
    /// bet's (<c>PrivateGame</c>, <c>BetGame</c> of <c>lobbySetupGameDialog.xml</c>, template <c>NormalDialog_Button</c>: its
    /// sprite, framed, where the original's edit sprite would stand unseen on the dark row).
    /// </summary>
    public const string EditTemplate = "SlotSettingEdit";

    /// <summary>
    /// The template of the control that opens the rest of a row's settings when the column holds more than fit
    /// (<see cref="SlotColumn.MoreName"/>): the room's text field look, a button as the room's password field is.
    /// </summary>
    public const string MoreTemplate = "SlotSettingMore";

    /// <summary>
    /// The template of the panel the rest stand in (<see cref="SlotColumn.PanelName"/>): the row's own frame.
    /// </summary>
    public const string PanelTemplate = "SlotSettingsPanel";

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
/// one element per setting. The column holds as many controls as its template's height has steps of its spacing (two below a
/// computer's difficulty, <c>PlayerDifficulty</c>, in the set-ups' rows); a row with more settings to show holds one control less and in its last place the
/// control <see cref="MoreName"/>, which opens the rest in a panel of the row's own frame over the rows below, built from the
/// same control kinds (<see cref="SlotColumnRow"/>): the original's rows have no more controls than they show, its combo
/// boxes open their lists over what lies below. A setting for computers only (<see cref="SettingDescriptor.ComputerOnly"/>)
/// stands in a computer's row alone; the rows place what they show again when the slot's kind changes.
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
    /// The name of the control that opens the rest of a row's settings (<see cref="SlotColumnPlace.MoreTemplate"/>).
    /// </summary>
    public const string MoreName = "SlotSettingsMore";

    /// <summary>
    /// The name of the panel the rest stand in while it is open (<see cref="SlotColumnPlace.PanelTemplate"/>).
    /// </summary>
    public const string PanelName = "SlotSettingsPanel";

    /// <summary>
    /// The text key of <see cref="MoreName"/>'s caption, with the count of the settings behind it (<c>{0}</c>).
    /// </summary>
    public const string MoreText = "!core.game.slotcolumn.more";

    /// <summary>
    /// The slot settings the column shows, in the order the mods declared them (the load order, then each mod's own order), each
    /// as the options would show it (<see cref="OptionsItem.OfMod"/>: its label and its choices' texts by their text keys where a
    /// table has them).
    /// </summary>
    public IReadOnlyList<OptionsItem> Items { get; }

    /// <summary>
    /// The column of a mod set's listed slot settings; <paramref name="registry"/> gives a setting of a registry kind's entries
    /// its choices (<see cref="ItemOf"/>).
    /// </summary>
    public SlotColumn(ModSettings settings, Func<string, bool> hasText, Registry? registry = null)
    {
        var order = settings.Declarations.Select((d, i) => (d, i)).ToDictionary(x => x.d.Name, x => x.i, StringComparer.Ordinal);
        Items = settings.OfScope(SettingScope.Slot).Where(d => settings.IsListed(d.Name)).OrderBy(d => order[d.Name])
            .Select(d => ItemOf(d, hasText, registry)).ToList();
    }

    /// <summary>
    /// A slot setting as the column shows it: <see cref="OptionsItem.OfMod"/>'s label and choices, its control named
    /// <c>slot&lt;name&gt;</c>. A setting of a registry kind's entries (<see cref="SettingDescriptor.Entries"/>) lists its default
    /// first, by the text key <c>!&lt;name&gt;.default</c> where a table has it, then the entries the data offers
    /// (<see cref="SetupChoices.Of"/>) by their titles; without <paramref name="registry"/> it is a free text.
    /// </summary>
    public static OptionsItem ItemOf(SettingDescriptor d, Func<string, bool> hasText, Registry? registry = null)
    {
        var item = OptionsItem.OfMod(d, hasText);
        var choices = item.Choices;
        bool freeText = item.FreeText;
        if (d.Entries is { } kind && registry is not null)
        {
            string none = hasText($"!{d.Name}.default") ? $"!{d.Name}.default" : d.Format(d.Default);
            choices = SetupChoices.Of(registry, kind).Select(c => ((object)c.Key, c.Title)).Prepend((d.Default, none)).ToList();
            freeText = false;
        }
        return new OptionsItem
        {
            Descriptor = d, ControlName = "slot" + OptionsLayout.KeyName(d.Name), Label = item.Label, Choices = choices,
            FreeText = freeText,
        };
    }

    /// <summary>
    /// The host's check of a slot value a player sends for its own slot (<c>NetSessionOptions.AcceptSlotValue</c>): a slot
    /// setting the mod set declares, a value of its type that its declaration accepts (a choice, a number within the range), for a
    /// setting of a registry kind's entries a key <paramref name="registry"/> has (<see cref="SetupChoices.Accepts"/>); a setting
    /// for computers only (<see cref="SettingDescriptor.ComputerOnly"/>) never, since a player's own slot is a human's.
    /// </summary>
    public static Func<string, string, bool> Accepts(ModSettings settings, Registry? registry = null) => (name, text) =>
        settings.Find(name) is { Scope: SettingScope.Slot, ComputerOnly: false } d && d.Parse(text) is { } v && d.Accepts(v)
        && (d.Entries is not { } kind || registry is null || SetupChoices.Accepts(registry, kind, d.Format(d.Default), text));

    /// <summary>
    /// How many controls the column holds: its template's height in steps of its spacing (at least one).
    /// </summary>
    public static int Places(float height, float spacing) => spacing > 0 ? Math.Max(1, (int)Math.Floor(height / spacing + 1e-4)) : 1;

    /// <summary>
    /// Whether a row of a computer (<paramref name="computer"/>) or of a human shows the setting: a setting for computers only
    /// (<see cref="SettingDescriptor.ComputerOnly"/>) in a computer's row alone.
    /// </summary>
    public static bool Shows(SettingDescriptor d, bool computer) => !d.ComputerOnly || computer;

    /// <summary>
    /// How many of a row's <paramref name="shown"/> controls stand in the column of <paramref name="places"/>: all where they fit
    /// or the column has no opener (<paramref name="canOpen"/>), else one less than the places, the last place the opener's
    /// (<see cref="MoreName"/>), the rest in its panel.
    /// </summary>
    public static int InColumn(int shown, int places, bool canOpen) => shown > places && canOpen ? Math.Max(0, places - 1) : shown;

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
        var place = PlaceOf(templateOf);
        var container = new XElement(ContainerName, new XAttribute("controltype", "Picture"), new XAttribute("template", Template));
        for (int i = 0; i < Items.Count; i++)
            if (SlotControlKinds.Of(Items[i]) is { } kind) container.Add(kind.Element(Items[i], place, i));
        // the opener of the rest and their panel, used by a row that shows more than its places (SlotColumnRow.Show)
        if (Items.Count > Places(HeightOf(templateOf), place.Spacing))
            container.Add(
                new XElement(MoreName, new XAttribute("controltype", "PictureButton"), new XAttribute("template", SlotColumnPlace.MoreTemplate),
                    new XAttribute("visible", "false"), place.Deployment(0), new XElement("text", new XAttribute("content", ""))),
                new XElement(PanelName, new XAttribute("controltype", "Picture"), new XAttribute("template", SlotColumnPlace.PanelTemplate),
                    new XAttribute("visible", "false")));
        copy.Root!.Element(RowTemplate)!.Add(container);
        return copy;
    }

    static SlotColumnPlace PlaceOf(XElement template) =>
        new(float.TryParse((string?)template.Attribute("spacing"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 19f);

    // the template's deployment height (38 in the set-ups' patch: two places)
    static float HeightOf(XElement template) =>
        ((string?)template.Element("deployment")?.Attribute("size"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, var h]
        && float.TryParse(h, NumberStyles.Float, CultureInfo.InvariantCulture, out var height) ? height : 38f;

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
        var shown = new List<OptionsItem>();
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
            shown.Add(item);
        }
        // the step and the places as the layout built them (the template's spacing and height, at the screen's scale)
        float spacing = controls.Count > 1 ? controls[1].Position.Y - controls[0].Position.Y : container.Size.Y;
        return new SlotColumnRow(container, controls, refresh)
        {
            Items = shown,
            Places = Places(container.Size.Y, spacing),
            Spacing = spacing,
        };
    }
}

/// <summary>
/// A row's bound slot column (<see cref="SlotColumn.Bind"/>): <see cref="Refresh"/> shows the slot's values again,
/// <see cref="Show"/> shows or hides the column, lets its controls be changed or not and places what the slot's kind shows: a
/// setting for computers only (<see cref="SettingDescriptor.ComputerOnly"/>) in a computer's row alone, and where more remain
/// than the column has places (<see cref="Places"/>), the last place opens the rest (<see cref="SlotColumn.MoreName"/>) in a
/// panel of the row's frame over the rows below (<see cref="PopupLayer"/>), closed by a click beside it.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SlotColumnRow(Control container, IReadOnlyList<Control> controls, IReadOnlyList<Action> refresh)
{
    /// <summary>
    /// The row's controls, in the column's order.
    /// </summary>
    public IReadOnlyList<Control> Controls => controls;

    /// <summary>
    /// The settings of <see cref="Controls"/>, in the same order.
    /// </summary>
    public IReadOnlyList<OptionsItem> Items { get; init; } = Array.Empty<OptionsItem>();

    /// <summary>
    /// How many controls the column shows (<see cref="SlotColumn.Places"/>).
    /// </summary>
    public int Places { get; init; } = int.MaxValue;

    /// <summary>
    /// The step from one control to the next, as the layout built them.
    /// </summary>
    public float Spacing { get; init; } = 19f;

    /// <summary>
    /// Where the rest's panel opens: the screen's top control, as for the combo boxes' lists (the column itself when unset).
    /// </summary>
    public Control? PopupLayer { get; set; }

    /// <summary>
    /// The controls behind <see cref="SlotColumn.MoreName"/> in the row as it is placed now; none while every shown one has a
    /// place.
    /// </summary>
    public IReadOnlyList<Control> Rest => rest;

    /// <summary>
    /// Whether the rest's panel is open.
    /// </summary>
    public bool Open => catcher is not null;

    readonly List<Control> rest = new();
    bool? placedFor;
    Control? catcher;
    UiButton? more;
    Control? panel;
    bool found;

    /// <summary>
    /// Shows the slot's values again.
    /// </summary>
    public void Refresh()
    {
        foreach (var r in refresh) r();
    }

    /// <summary>
    /// The column is shown for a row that holds a player (<paramref name="visible"/>), can be changed where the row's player may
    /// be changed (<paramref name="editable"/>) and holds a computer's settings where the slot is a computer's
    /// (<paramref name="computer"/>).
    /// </summary>
    public void Show(bool visible, bool editable, bool computer = false)
    {
        if (container.Visible != visible) container.Visible = visible;
        if (!visible) Close();
        if (placedFor != computer) Place(computer);
        foreach (var c in controls)
        {
            if (c is UiCombo combo) combo.Enabled = editable;
            else c.MouseFilter = editable ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        }
    }

    void Find()
    {
        if (found) return;
        found = true;
        more = container.FindChild(SlotColumn.MoreName, false, false) as UiButton;
        panel = container.FindChild(SlotColumn.PanelName, false, false) as Control;
        if (more is not null) more.Pressed += Toggle;
    }

    // the shown controls at their places: those the slot's kind shows in order, the last place the opener of the rest where more
    // remain than places (and the column holds the opener), the rest in its panel
    void Place(bool computer)
    {
        Find();
        Close();
        placedFor = computer;
        rest.Clear();
        var shown = new List<Control>();
        for (int i = 0; i < controls.Count; i++)
        {
            bool shows = i >= Items.Count || SlotColumn.Shows(Items[i].Descriptor, computer);
            controls[i].Visible = shows;
            if (shows) shown.Add(controls[i]);
        }
        int inColumn = SlotColumn.InColumn(shown.Count, Places, more is not null && panel is not null);
        float pad = panel is null ? 0 : Math.Max(0, (container.Size.X - (shown.Count > 0 ? shown[0].Size.X : container.Size.X)) / 2 + 4);
        for (int k = 0; k < shown.Count; k++)
        {
            var c = shown[k];
            var parent = k < inColumn ? container : panel!;
            if (c.GetParent() != parent) c.Reparent(parent, false);
            c.Position = k < inColumn ? new Vector2(c.Position.X, k * Spacing) : new Vector2(pad, pad + (k - inColumn) * Spacing);
            if (k >= inColumn) rest.Add(c);
        }
        if (more is not null)
        {
            more.Visible = rest.Count > 0;
            more.Position = new Vector2(more.Position.X, inColumn * Spacing);
            if (more.Label is { } caption)
            {
                caption.AutoTranslateMode = Control.AutoTranslateModeEnum.Disabled;
                caption.Text = Sadk.Engine.Text.Locale.Format(SlotColumn.MoreText, rest.Count);
            }
        }
        if (panel is not null && rest.Count > 0)
            panel.Size = new Vector2(rest[0].Size.X + 2 * pad, 2 * pad + (rest.Count - 1) * Spacing + rest[^1].Size.Y);
    }

    /// <summary>
    /// Opens the rest's panel, or closes it while it is open: the opener's press (<see cref="SlotColumn.MoreName"/>), and the
    /// unattended runs' (<c>core.game.freegame.row?more=true</c>, <c>core.game.lan.room?more=true</c>).
    /// </summary>
    public void ToggleRest() => Toggle();

    void Toggle()
    {
        if (catcher is not null) { Close(); return; }
        if (panel is null || more is null || rest.Count == 0) return;
        var layer = PopupLayer ?? container;
        // a full-screen catcher under the panel: a click beside it closes the panel, as beside a combo box's list
        catcher = new Control { Name = "SlotSettingsCatcher", MouseFilter = Control.MouseFilterEnum.Stop };
        catcher.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        catcher.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { Pressed: true }) Close();
        };
        layer.AddChild(catcher);
        var at = more.GetGlobalRect().Position - layer.GetGlobalRect().Position
                 + new Vector2((more.Size.X - panel.Size.X) / 2, more.Size.Y);
        panel.Reparent(catcher, false);
        panel.Position = at;
        panel.Visible = true;
        UiCombo.LiftAboveScreenBottom(layer, new[] { panel });
    }

    void Close()
    {
        if (catcher is null) return;
        if (panel is not null)
        {
            panel.Visible = false;
            panel.Reparent(container, false);
        }
        catcher.QueueFree();
        catcher = null;
    }
}
