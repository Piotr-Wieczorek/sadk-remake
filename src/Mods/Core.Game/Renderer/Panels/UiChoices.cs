using Godot;
using Core.Game.Rendering.BuildMode;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// A widget a screen builds itself through <see cref="UiBuilder.Kinds"/>: set up from its element once it stands in its parent.
/// </summary>
public interface IUiWidget
{
    void Setup(UiBuilder ui, UiElement e);
}

/// <summary>
/// A combo box of a layout (<c>ComboBoxNew</c>, template <c>comboboxSettings</c>; ingame-ui.md §3.1.9): its box (the shape,
/// a nine-slice), the chosen entry's text on it (the header button's caption, fitted with <c>...</c>), the member <c>button</c> (the arrow) and a drop-down of the member <c>item</c>,
/// one per entry, <c>dropdownoffset</c> below the box's top. The entries are the layout's <c>string0..</c> (<c>size</c> of them,
/// text keys) and those code adds; <c>selection</c> is chosen first. The drop-down goes into <see cref="PopupLayer"/> (the
/// screen's last child, so it draws over the rows below and takes the clicks first) and closes on a choice or a click
/// elsewhere. The original's keyboard handling of the list is left out.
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
        // width less the button's and less the caption's x in the button [inferred: Text +0x26c read as that x]
        var font = button.Attr("font") ?? e.Child("item").Child("text").Attr("font");
        text = new Label
        {
            Name = "Choice", MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        UiFonts.StyleLayout(text, font);
        AddChild(text);
        var br = button.Rect(Size, builder.Screen);
        var caption = button.Text();
        // the header button's caption (its style: the button's type, 12 when it gives none, Button::LoadFromXml S 004b01a1)
        // at the button's place in the box
        int style = button.Int("type", 12);
        var offset = caption?.Offset ?? Vector2.Zero;
        UiBuilder.Anchor(text, screen => TextPlacement.Point(br.Position, Vector2.Zero, screen) + TextPlacement.CaptionPoint(br.Size, style, offset, screen),
            caption?.Align ?? "left");
        fitWidth = (int)Size.X - (int)br.Size.X - (int)(br.Size.X / 2);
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
    public void Clear()
    {
        entries.Clear();
        Selected = -1;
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
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
        {
            // the header is the combo box's button: its click sounds uiClick0 (Button::OnClicked S 004b12d0)
            Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
            Toggle();
            AcceptEvent();
        }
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
        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;
            var row = (UiButton)ui.Build(template, catcher, Size, "button");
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
/// A list box of a layout (<c>listbox2</c>; ingame-ui.md §3.1.9): one row per entry built from the member <c>item</c> (its
/// pictures, its <c>&lt;background&gt;</c> and a left-aligned text in the entry's colour), stacked with <c>itemSpacing</c>, in a
/// clipped area that scrolls. A click selects a row (its marked picture), a double click activates it. The area is the
/// list's width less the slider's and its full height [inferred: the member <c>container</c> (241 × 200 in the map
/// chooser) is narrower than the list; the remake takes its width]; the scroll bar is Godot's in place of the member
/// <c>slider</c> (template <c>sliderV</c>).
/// </summary>
public sealed partial class UiList : Control, IUiWidget
{
    readonly List<UiButton> rows = new();
    UiBuilder? ui;
    UiElement? element;
    VBoxContainer? box;
    int selected = -1;

    public IReadOnlyList<UiButton> Rows => rows;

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
        ClipContents = true;
        builder.Shape(this, e.Child("shape"), e);
        var container = e.Child("container");
        float width = container.Exists ? container.Rect(Size, builder.Screen).Size.X : Size.X;
        var scroll = new ScrollContainer
        {
            Name = "Scroll", Position = Vector2.Zero, Size = new Vector2(Math.Max(width, 1) + 14, Size.Y),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        AddChild(scroll);
        box = new VBoxContainer { Name = "Rows", CustomMinimumSize = new Vector2(width, 0) };
        box.AddThemeConstantOverride("separation", e.Int("itemSpacing", 0));
        scroll.AddChild(box);
    }

    /// <summary>
    /// Removes every row.
    /// </summary>
    public void Clear()
    {
        foreach (var r in rows) r.QueueFree();
        rows.Clear();
        selected = -1;
    }

    /// <summary>
    /// Adds a row showing <paramref name="text"/> in <paramref name="colour"/>.
    /// </summary>
    public UiButton Add(string text, Color colour)
    {
        if (ui is null || element is null || box is null) throw new InvalidOperationException("the list is not set up");
        int index = rows.Count;
        var row = (UiButton)ui.Build(element.Child("item"), box, Size, "button");
        row.Name = $"row{index}";
        row.Visible = true;
        row.CustomMinimumSize = row.Size;
        // the row's background under its pictures, so the hover and marked pictures show over it
        if (row.Icon is not null) row.Icon.ShowBehindParent = true;
        var label = row.Label ?? UiCombo.Fallback(row);
        label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        label.Text = text;
        label.SelfModulate = colour;
        row.Pressed += () => Select(index);
        row.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true }) RowActivated?.Invoke(index);
        };
        rows.Add(row);
        return row;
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
