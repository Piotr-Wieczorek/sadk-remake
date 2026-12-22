using System.Xml.Linq;
using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// A widget of a layout that sets itself up from its element (a kind of <see cref="UiWidgetKinds"/>, or a control a screen
/// builds by name with <see cref="UiBuilder.Build{T}"/>): <see cref="UiBuilder"/> calls <see cref="Setup"/> once the control
/// stands in its parent, named and placed by its deployment, before its children are built. The engine's widgets are each one
/// (<see cref="UiNode"/>, <see cref="UiButton"/>, …), and a mod's kind may derive from one of them and add its members after
/// the base's <c>Setup</c>.
/// <code><![CDATA[
/// public partial class DialWidget : UiNode
/// {
///     public override void Setup(UiBuilder ui, UiElement e)
///     {
///         base.Setup(ui, e);                                   // the shape and the text
///         var needle = ui.Build(e.Child("needle"), this, Size, "picture");
///     }
/// }
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IUiWidget
{
    /// <summary>
    /// Sets the widget up from its element, through the builder that made it (its pictures, members and actions).
    /// </summary>
    void Setup(UiBuilder ui, UiElement e);
}

/// <summary>
/// A combo box of a layout (<c>ComboBoxNew</c>, template <c>comboboxSettings</c>; ingame-ui.md §3.1.9): its box (the shape,
/// a nine-slice), the chosen entry's text on it (the header button's caption, fitted with <c>...</c>), the member <c>button</c> (the arrow) and a drop-down of the member <c>item</c>,
/// one per entry, <c>dropdownoffset</c> below the box's top. The entries are the layout's <c>string0..</c> (<c>size</c> of them,
/// text keys) and those code adds; <c>selection</c> is chosen first. The drop-down goes into <see cref="PopupLayer"/> (the
/// screen's last child, so it draws over the rows below and takes the clicks first), stands where <see cref="DropDownRules"/>
/// puts it and closes on a choice or a click elsewhere. The original's keyboard handling of the list is left out.
/// </summary>
public sealed partial class UiCombo : Control, IUiWidget
{
    readonly List<string> entries = new();
    UiBuilder? ui;
    UiElement? element;
    Label? text;
    Control? dropdown;
    float dropOffset;
    int selected = -1;

    /// <summary>
    /// The font size of the chosen text and the drop-down's rows (the layout's <c>Body_Arial</c>); null keeps the theme's.
    /// </summary>
    public int? FontSize
    {
        get => fontSize;
        set
        {
            fontSize = value;
            if (text is not null && value is { } size) text.AddThemeFontSizeOverride("font_size", size);
        }
    }

    int? fontSize;

    /// <summary>
    /// Where the drop-down opens: the screen's top control (the combo itself when unset).
    /// </summary>
    public Control? PopupLayer { get; set; }

    /// <summary>
    /// The entries' texts (text keys or plain text).
    /// </summary>
    public IReadOnlyList<string> Entries => entries;

    /// <summary>
    /// The chosen entry, −1 none.
    /// </summary>
    public int Selected
    {
        get => selected;
        set
        {
            selected = value >= 0 && value < entries.Count ? value : -1;
            Fit();
        }
    }

    // the width the chosen text is fitted to (SetSelectedIndex S 004cb350)
    int fitWidth = int.MaxValue;

    /// <summary>
    /// The chosen entry's text as <c>Text::SetTextFitted</c> S 004b4e60 fits it: the whole text when it is no wider than the
    /// width, else its longest beginning with <c>...</c> appended that is; null when not even one character with <c>...</c>
    /// fits (the original then leaves the text as it was).
    /// </summary>
    public static string? FitText(string text, int maxWidth, Func<string, float> width)
    {
        if (width(text) <= maxWidth) return text;
        for (int keep = text.Length - 1; keep > 0; keep--)
        {
            var candidate = text[..keep] + "...";
            if (width(candidate) <= maxWidth) return candidate;
        }
        return null;
    }

    void Fit()
    {
        if (text is null) return;
        string full = selected >= 0 ? Sadk.Engine.Text.Locale.Localize(entries[selected]) : "";
        var font = text.GetThemeFont("font");
        int size = text.GetThemeFontSize("font_size");
        text.Text = font is null ? full : FitText(full, fitWidth, t => font.GetStringSize(t, HorizontalAlignment.Left, -1, size).X) ?? text.Text;
    }

    /// <summary>
    /// The player chose an entry: its index.
    /// </summary>
    public event Action<int>? ItemSelected;

    /// <summary>
    /// The tooltip over the box and its arrow: why it is locked, for one; null for the layout's own.
    /// </summary>
    public string? Tip
    {
        set
        {
            TooltipText = value ?? element?.Child("button").Tip ?? "";
            if (GetNodeOrNull<Control>("button") is { } arrow) arrow.TooltipText = TooltipText;
        }
    }

    /// <summary>
    /// The player can open it (the original's enable state, drawn greyed when off).
    /// </summary>
    public bool Enabled
    {
        get => enabled;
        set
        {
            enabled = value;
            Modulate = value ? Colors.White : new Color(0.5f, 0.5f, 0.5f, 1f);
            if (!value) CloseDropdown();
        }
    }

    bool enabled = true;

    /// <summary>
    /// The caption's x in a button of <paramref name="type"/> and <paramref name="width"/> (<c>LayoutCaption</c> S 004afa10): the
    /// style's (<see cref="UiButtonStyle.CaptionX"/>: 32 pixels for the original's types 4 and 5), else half the width.
    /// </summary>
    public static float CaptionX(int type, float width) => UiButtonStyles.Of(type).CaptionX ?? width * 0.5f;

    /// <summary>
    /// The width the chosen entry is fitted to (<c>SetSelectedIndex</c> S 004cb350, 004cb3a4-004cb45d): each term truncated
    /// on its own.
    /// </summary>
    public static int FitWidth(float box, float button, float captionX) => (int)box - (int)button - (int)captionX;

    public void Setup(UiBuilder builder, UiElement e)
    {
        ui = builder;
        element = e;
        MouseFilter = MouseFilterEnum.Stop;
        builder.Shape(this, e.Child("shape"), e);
        dropOffset = e.Float("dropdownoffset", Size.Y);
        var button = e.Child("button");
        // the chosen entry is the header button's caption (SetSelectedIndex S 004cb350 sets the button's text): in the font the
        // button names (the layouts' Body_Arial), at the caption's point (LayoutCaption S 004afa10: the button's centre, 0.001
        // of the screen height higher, then the text's offset; comboboxSettings: 7.5 from the box's left), fitted to the box's
        // width less the button's and less the caption's x in the button. [known] SetSelectedIndex S 004cb350 fits to
        // ftol(box w) − ftol(button w) − ftol(button +0x26c), and +0x26c is the caption Text's pos.x (button +0x254 + 0x18), which
        // LayoutCaption S 004afa10 sets to half the button's width (Deployment::GetHalfSize S 004bbe50), or 32 pixels for the
        // button types 4 and 5 (004afb87, 32.0 @007df104); the button's type is its "type" attribute, 12 when absent
        // (Button::LoadFromXml S 004afed0)
        // [TODO] S 004afa10: the other types' caption fonts and colours (types 0 to 11) are not ported (their place is); no
        // shipped combo box button has a type
        var font = button.Attr("font") ?? e.Child("item").Child("text").Attr("font");
        text = new Label
        {
            Name = "Choice", MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        UiFonts.StyleLayout(text, font);
        AddChild(text);
        var br = button.Rect(Size, builder.Screen);
        var caption = button.Text();
        // the header button's caption at the button's place in the box, at the caption's point of its type
        // (TextPlacement.CaptionPoint: LayoutCaption S 004afa10, then Text::Draw S 004b43c0)
        int type = button.Int("type", 12);
        float captionX = CaptionX(type, br.Size.X);
        // resolved once: the anchor places the caption again whenever the screen or the font changes
        var style = UiButtonStyles.Of(type);
        var offset = caption?.Offset ?? Vector2.Zero;
        UiBuilder.Anchor(text, screen => TextPlacement.Point(br.Position, Vector2.Zero, screen) + TextPlacement.CaptionPoint(br.Size, style, offset, screen),
            caption?.Align ?? "left");
        fitWidth = FitWidth(Size.X, br.Size.X, captionX);
        text.ThemeChanged += Fit;
        if (button.Exists)
        {
            var arrow = (UiButton)builder.Build(button, this, Size, "button");
            arrow.Name = "button";
            if (arrow.Label is not null) arrow.Label.Visible = false;
            if (button.Tip is { Length: > 0 } tip) TooltipText = tip;
            arrow.Pressed += Toggle;
        }
        int size = e.Int("size", 0);
        for (int i = 0; i < size; i++) entries.Add(e.Attr($"string{i}") ?? "");
        Selected = e.Int("selection", 0);
    }

    /// <summary>
    /// Adds an entry (the original's code-added entries: the computer levels, the player's name).
    /// </summary>
    public void Add(string entry)
    {
        entries.Add(entry);
        if (selected < 0) Selected = 0;
    }

    /// <summary>
    /// Removes every entry.
    /// </summary>
    public void Clear() => Truncate(0);

    /// <summary>
    /// Removes the entries after the first <paramref name="count"/>; a chosen one among them is chosen no more.
    /// </summary>
    public void Truncate(int count)
    {
        if (count >= entries.Count) return;
        entries.RemoveRange(count, entries.Count - count);
        if (selected >= count) Selected = -1;
    }

    /// <summary>
    /// The player chooses entry <paramref name="index"/> (a click on its row, or an unattended run).
    /// </summary>
    public void Choose(int index)
    {
        CloseDropdown();
        if (index < 0 || index >= entries.Count) return;
        Selected = index;
        ItemSelected?.Invoke(index);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } mb) return;
        AcceptEvent();
        // the header is the combo box's button: Button::OnMouseButton0Up S 004aecf0 clicks on the release over it, only while it
        // is enabled; the click sounds uiClick0 first (Button::OnClicked S 004b12d0), then the list opens or closes
        if (mb.Pressed || !new Rect2(Vector2.Zero, Size).HasPoint(mb.Position)) return;
        if (!enabled && dropdown is null) return;
        Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
        Toggle();
    }

    void Toggle()
    {
        if (dropdown is not null) { CloseDropdown(); return; }
        if (!enabled || ui is null || element is null || entries.Count == 0) return;
        var layer = PopupLayer ?? this;
        // a full-screen catcher below the rows: a click beside them closes the drop-down
        var catcher = new Control { Name = "ComboDropdown", MouseFilter = MouseFilterEnum.Stop };
        catcher.SetAnchorsPreset(LayoutPreset.FullRect);
        catcher.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { Pressed: true }) CloseDropdown();
        };
        layer.AddChild(catcher);
        dropdown = catcher;
        var at = GetGlobalRect().Position - layer.GetGlobalRect().Position + new Vector2(0, dropOffset);
        var template = element.Child("item");
        var rows = new List<Control>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;
            var row = (UiButton)ui.Build(template, catcher, Size, "button");
            rows.Add(row);
            row.Name = $"item{i}";
            row.Visible = true;
            row.Position = at + new Vector2(0, i * row.Size.Y);
            if (row.Size.X < Size.X) row.Size = new Vector2(Size.X, row.Size.Y);
            // the item's text where the layout puts it (UiButton's caption); a layout without one gets a left-aligned label
            var label = row.Label ?? Fallback(row);
            label.Text = entries[i];
            if (fontSize is { } fs) label.AddThemeFontSizeOverride("font_size", fs);
            row.Pressed += () => Choose(index);
        }
        LayOut(layer, catcher, rows, at);
    }

    /// <summary>
    /// <c>DropDownMenu::LayoutItems</c> S 004b29c0: a list whose last row would reach below the screen's bottom moves up, every
    /// row by the overflow (the original: when the box's top plus <c>dropdownoffset</c> plus the rows' heights pass 1.0 of the
    /// screen, each row's y gains <c>1.0 − listEnd − boxTop</c>), so its last row ends on the screen's bottom.
    /// </summary>
    public static void LiftAboveScreenBottom(Control layer, IReadOnlyList<Control> rows)
    {
        if (rows.Count == 0) return;
        var last = rows[^1];
        float overflow = layer.GetGlobalRect().Position.Y + last.Position.Y + last.Size.Y - layer.GetViewportRect().Size.Y;
        if (overflow <= 0) return;
        foreach (var row in rows) row.Position -= new Vector2(0, overflow);
    }

    /// <summary>
    /// The layouts' vertical scroll bar a drop-down taller than the screen gets (<c>templates.xml</c>'s <c>sliderV</c>, the one
    /// the save list's <c>listbox</c> uses).
    /// </summary>
    public const string ScrollTemplate = "sliderV";

    /// <summary>
    /// The scroll bar of the open drop-down, when it has one (<see cref="DropDownRules.Place"/>).
    /// </summary>
    public UiSliderEx? DropdownScroll { get; private set; }

    // the rows where DropDownRules puts them, in the layer's units: all of them, or the screen's worth with the scroll bar at
    // their right and the wheel over them stepping it; the chosen entry among the rows shown first. Each row stays its entry's:
    // a click on a shown row chooses that entry
    void LayOut(Control layer, Control catcher, List<Control> rows, Vector2 at)
    {
        DropdownScroll = null;
        if (rows.Count == 0) return;
        float rowHeight = rows[0].Size.Y;
        var (top, bottom) = ScreenSpan(layer);
        var place = DropDownRules.Place(at.Y, rowHeight, rows.Count, top, bottom);
        if (place.Visible >= rows.Count)
        {
            for (int i = 0; i < rows.Count; i++) rows[i].Position = new Vector2(at.X, place.Top + i * rowHeight);
            return;
        }
        float width = rows.Max(r => r.Size.X);
        var bar = DropdownScroll = Scrollbar(catcher, new Vector2(at.X + width, place.Top), place.Visible * rowHeight);
        var scroll = bar?.State ?? new SliderExState();
        void Show()
        {
            int first = scroll.Value;
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].Visible = i >= first && i < first + place.Visible;
                rows[i].Position = new Vector2(at.X, place.Top + (i - first) * rowHeight);
            }
        }
        scroll.Moved += Show;
        scroll.SetCount(DropDownRules.Steps(rows.Count, place.Visible));
        scroll.SetValue(DropDownRules.FirstShown(selected, rows.Count, place.Visible), notify: false);
        Show();
        // the wheel over a row steps the list, as over a list box's row (Button::OnMouseWheel S 004aed50); over the bar the
        // bar's own (SliderEx::OnMouseWheel S 004b93a0)
        foreach (var row in rows)
            row.GuiInput += ev =>
            {
                if (ev is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } w) return;
                scroll.StepValue(DropDownRules.WheelStep(w.ButtonIndex == MouseButton.WheelDown), notify: true);
                row.AcceptEvent();
            };
    }

    // the viewport's top and bottom in the layer's units (its transform with the canvas's: a scaled or moved layer too)
    static (float Top, float Bottom) ScreenSpan(Control layer)
    {
        var toLayer = layer.GetGlobalTransformWithCanvas().AffineInverse();
        var screen = layer.GetViewportRect();
        return ((toLayer * screen.Position).Y, (toLayer * screen.End).Y);
    }

    // the scroll bar of the template, its track as high as the rows less its arrows above and below it (the template's arrows
    // stand outside the track: 27 pixels above, 28 below), at the rows' right; null without the template
    UiSliderEx? Scrollbar(Control parent, Vector2 at, float height)
    {
        if (ui is null || ui.Templates.Template(ScrollTemplate) is not { } template) return null;
        var (above, below) = DropDownRules.ArrowRoom(template, ui.Screen);
        float track = MathF.Max(height - above - below, 0f);
        var e = ui.Templates.Element(new XElement("slider", new XAttribute("template", ScrollTemplate),
            new XElement("deployment", new XAttribute("pos", FormattableString.Invariant($"{at.X} {at.Y + above}")),
                new XAttribute("size", FormattableString.Invariant($"{template.Rect(parent.Size, ui.Screen).Size.X} {track}")))));
        return ui.Build(e, parent, parent.Size, "sliderex") as UiSliderEx;
    }

    /// <summary>
    /// The label of a row whose layout gives no text: left-aligned, 6 pixels in [the remake's own].
    /// </summary>
    internal static Label Fallback(Control row)
    {
        var label = UiBuilder.Text(row, new UiText("", null, null, "left", Vector2.Zero, Vector2.Zero, false), centred: true);
        label.HorizontalAlignment = HorizontalAlignment.Left;
        label.Position = new Vector2(6, label.Position.Y);
        return label;
    }

    void CloseDropdown()
    {
        if (dropdown is null) return;
        dropdown.QueueFree();
        dropdown = null;
    }

    public override void _ExitTree() => CloseDropdown();
}

/// <summary>
/// Where a combo box's drop-down stands, in the units of the layer it opens in (<see cref="UiCombo"/>):
/// <list type="number">
/// <item><description>below the box, <c>dropdownoffset</c> under its top, when its rows end on the screen;</description></item>
/// <item><description>else lifted so that its last row ends on the screen's bottom (<c>DropDownMenu::LayoutItems</c> S 004b29c0:
/// when the box's top plus <c>dropdownoffset</c> plus the rows' heights pass 1.0 of the screen, each row's y gains
/// <c>1.0 − listEnd − boxTop</c>);</description></item>
/// <item><description>a list taller than the screen [the remake's own: the original lifts it too, and its first rows leave the
/// screen's top, out of reach] shows as many rows as the screen holds, ending on its bottom, with the layouts' vertical scroll
/// bar (<see cref="UiCombo.ScrollTemplate"/>) and the wheel stepping it a row at a time; it opens with the chosen entry among
/// them.</description></item>
/// </list>
/// </summary>
public static class DropDownRules
{
    /// <summary>
    /// The list's top and how many of its rows show (<paramref name="count"/> when it needs no scroll bar).
    /// </summary>
    public readonly record struct Placement(float Top, int Visible);

    /// <summary>
    /// The place of a list of <paramref name="count"/> rows of <paramref name="rowHeight"/> that would start at
    /// <paramref name="below"/> (the box's top plus <c>dropdownoffset</c>), on a screen from <paramref name="screenTop"/> to
    /// <paramref name="screenBottom"/>.
    /// </summary>
    public static Placement Place(float below, float rowHeight, int count, float screenTop, float screenBottom)
    {
        float height = count * rowHeight;
        if (below + height <= screenBottom) return new Placement(below, count);
        if (screenBottom - height >= screenTop) return new Placement(screenBottom - height, count);
        int visible = Math.Clamp((int)((screenBottom - screenTop) / rowHeight), 1, count);
        return new Placement(screenBottom - visible * rowHeight, visible);
    }

    /// <summary>
    /// The scroll bar's steps (<see cref="SliderExState.SetCount"/>): one per first row the list can show; 0 (none) when every
    /// row shows.
    /// </summary>
    public static int Steps(int count, int visible) => count > visible ? count - visible + 1 : 0;

    /// <summary>
    /// The first row shown when the list opens: the chosen entry, as high in the list as its end allows (row 0 with none).
    /// </summary>
    public static int FirstShown(int selected, int count, int visible) => Math.Clamp(selected, 0, Math.Max(0, count - visible));

    /// <summary>
    /// The row under the <paramref name="shown"/>th row slot of a list scrolled to <paramref name="first"/>.
    /// </summary>
    public static int EntryAt(int first, int shown) => first + shown;

    /// <summary>
    /// The wheel's step: down shows later rows (<c>ListBox2::OnMouseWheel</c> S 004b80e0's direction).
    /// </summary>
    public static int WheelStep(bool down) => down ? 1 : -1;

    /// <summary>
    /// The room the scroll bar's arrows take above and below its track: how far the member <c>Decrease</c> reaches above the
    /// bar's top and <c>Increase</c> below its bottom (in <c>sliderV</c> 27 and 28 pixels).
    /// </summary>
    public static (float Above, float Below) ArrowRoom(UiElement bar, Vector2 screen)
    {
        var size = bar.Rect(Vector2.Zero, screen).Size;
        var decrease = bar.Child("Decrease");
        var increase = bar.Child("Increase");
        float above = decrease.Exists ? MathF.Max(0f, -decrease.Rect(size, screen).Position.Y) : 0f;
        float below = increase.Exists ? MathF.Max(0f, increase.Rect(size, screen).End.Y - size.Y) : 0f;
        return (above, below);
    }
}

/// <summary>
/// A list box of a layout (<c>nUi::ListBox2</c>, <c>listbox2</c>; ingame-ui.md §3.1.9), as <c>ListBox2::LoadFromXml</c> S 004b8c00
/// reads it: its shape, the member <c>container</c> (the rows' parent: only its x counts, its height becomes the rows' summed
/// height), the row template <c>item</c>, the member <c>slider</c> (<see cref="UiSliderEx"/>; the list's index slider exists
/// without it too) and <c>itemSpacing</c>.
/// <list type="bullet">
/// <item>Rows (<c>LayoutItems</c> S 004b8880, after every add) stand one under the other by their own heights, each at its own
/// x; the slider's count follows (<see cref="ListBox2Rules.Count"/>). Nothing is laid out for an empty list.</item>
/// <item>Every frame (<c>ListBox2::Update</c> S 004b8590) the container moves to <see cref="ListBox2Rules.ScrollY"/> and each row
/// is shown or hidden by <see cref="ListBox2Rules.Shown"/>.</item>
/// <item>The list cuts its rows to its own rectangle only with <c>clipping="true"</c> (<c>Object::ApplyClipRect</c> S 004a58a0);
/// the container's size cuts nothing.</item>
/// <item>The wheel over the list or one of its rows steps the slider (<c>ListBox2::OnMouseWheel</c> S 004b80e0,
/// <c>Button::OnMouseWheel</c> S 004aed50).</item>
/// </list>
/// A click selects a row (its marked picture), a double click activates it.
/// </summary>
public sealed partial class UiList : Control, IUiWidget
{
    readonly List<Control> items = new();
    readonly List<UiButton> rows = new();
    UiBuilder? ui;
    UiElement? element;
    Control? container;
    float itemSpacing;
    int selected = -1;

    public IReadOnlyList<UiButton> Rows => rows;

    /// <summary>
    /// The list's rows in order (text rows and rows added by <see cref="AddItem"/>).
    /// </summary>
    public IReadOnlyList<Control> Items => items;

    /// <summary>
    /// The list's index slider (<c>ListBox2 +0x930</c>).
    /// </summary>
    public SliderExState Scroll { get; private set; } = new();

    /// <summary>
    /// The member <c>slider</c>, when the layout has one.
    /// </summary>
    public UiSliderEx? Slider { get; private set; }

    /// <summary>
    /// The owner runs <see cref="Step"/> itself (in the original's order of its own update); else the list does every frame.
    /// </summary>
    public bool StepsByOwner { get; set; }

    /// <summary>
    /// The selected row, −1 none.
    /// </summary>
    public int Selected => selected;

    /// <summary>
    /// A row was selected: its index.
    /// </summary>
    public event Action<int>? RowSelected;

    /// <summary>
    /// A row was activated (double click): its index.
    /// </summary>
    public event Action<int>? RowActivated;

    public void Setup(UiBuilder builder, UiElement e)
    {
        ui = builder;
        element = e;
        MouseFilter = MouseFilterEnum.Pass;
        ClipContents = e.Bool("clipping", false);
        builder.Shape(this, e.Child("shape"), e);
        var c = e.Child("container");
        var cr = c.Exists ? c.Rect(Size, builder.Screen) : new Rect2(Vector2.Zero, Size);
        container = new Control { Name = "container", Position = cr.Position, Size = new Vector2(cr.Size.X, 0), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(container);
        // GetAttrFloat (atof) S 006e7bd0
        itemSpacing = e.Attr("itemSpacing") is { } sp ? (float)CrtNumbers.Atof(sp) : 0f;
        if (e.Child("slider") is { Exists: true } s && builder.Build(s, this, Size, "sliderex") is UiSliderEx slider)
        {
            Slider = slider;
            Scroll = slider.State;
        }
    }

    /// <summary>
    /// Removes every row (<c>ClearItems</c> S 004b84d0: the slider is left as it is).
    /// </summary>
    public void Clear()
    {
        foreach (var r in items) r.QueueFree();
        items.Clear();
        rows.Clear();
        selected = -1;
    }

    /// <summary>
    /// Adds a row of the list's template showing <paramref name="text"/> in <paramref name="colour"/>
    /// (<c>AddTextItem</c> S 004b90a0). A text wider than the row runs out of it, as in the original; <paramref name="fitted"/> ends it
    /// with <c>...</c> instead (<see cref="UiCombo.FitText"/>; the remake's own).
    /// </summary>
    public UiButton Add(string text, Color colour, bool fitted = false)
    {
        if (ui is null || element is null || container is null) throw new InvalidOperationException("the list is not set up");
        int index = rows.Count;
        var row = (UiButton)ui.Build(element.Child("item"), container, Size, "button");
        row.Name = $"row{index}";
        // the row's background under its pictures, so the hover and marked pictures show over it
        if (row.Icon is not null) row.Icon.ShowBehindParent = true;
        var label = row.Label ?? UiCombo.Fallback(row);
        label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        label.Text = text;
        label.SelfModulate = colour;
        if (fitted)
            label.Ready += () =>
            {
                int size = label.GetThemeFontSize("font_size");
                label.Text = UiCombo.FitText(text, (int)(row.Size.X - 2 * label.Position.X), t => label.GetThemeFont("font").GetStringSize(t, HorizontalAlignment.Left, -1, size).X) ?? text;
            };
        row.Pressed += () => Select(index);
        row.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true }) RowActivated?.Invoke(index);
        };
        rows.Add(row);
        Append(row);
        return row;
    }

    /// <summary>
    /// Adds a row made by the owner (<c>AddItem</c> S 004b9070: parented to the container, laid out).
    /// </summary>
    public void AddItem(Control row)
    {
        if (container is null) throw new InvalidOperationException("the list is not set up");
        if (row.GetParent() is { } p) p.RemoveChild(row);
        container.AddChild(row);
        Append(row);
    }

    void Append(Control row)
    {
        items.Add(row);
        // Button::OnMouseWheel S 004aed50: the wheel over a row scrolls its list
        row.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } w)
            {
                Scroll.StepValue(w.ButtonIndex == MouseButton.WheelDown ? 1 : -1, notify: true);
                row.AcceptEvent();
            }
        };
        Layout();
    }

    /// <summary>
    /// <c>LayoutItems</c> S 004b8880.
    /// </summary>
    public void Layout()
    {
        if (items.Count == 0 || container is null) return;
        float total = 0f;
        foreach (var r in items)
        {
            r.Position = new Vector2(r.Position.X, total);
            total += r.Size.Y;
        }
        container.Size = new Vector2(container.Size.X, total);
        Scroll.SetCount(ListBox2Rules.Count(total, Size.Y, items[0].Size.Y));
    }

    /// <summary>
    /// <c>ListBox2::Update</c> S 004b8590: the container scrolled by the slider, the rows outside the list hidden.
    /// </summary>
    public void Step()
    {
        if (container is null) return;
        if (items.Count > 0)
            container.Position = new Vector2(container.Position.X,
                ListBox2Rules.ScrollY(Scroll.Value, Scroll.Count, itemSpacing, items[0].Size.Y, ui?.Screen.Y ?? 768f));
        foreach (var r in items) r.Visible = ListBox2Rules.Shown(container.Position.Y + r.Position.Y, r.Size.Y, Size.Y);
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (!StepsByOwner) Step();
    }

    public override void _GuiInput(InputEvent ev)
    {
        // ListBox2::OnMouseWheel S 004b80e0
        if (ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } w)
        {
            Scroll.StepValue(w.ButtonIndex == MouseButton.WheelDown ? 1 : -1, notify: true);
            AcceptEvent();
        }
    }

    /// <summary>
    /// Selects a row: its marked picture, the others' normal one.
    /// </summary>
    public void Select(int index)
    {
        if (index < 0 || index >= rows.Count) return;
        selected = index;
        for (int i = 0; i < rows.Count; i++) rows[i].Marked = i == index;
        RowSelected?.Invoke(index);
    }
}
