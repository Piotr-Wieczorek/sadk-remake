using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Ui;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build menu, the original's <c>infoboxCreateBuilding</c> info box (ingame-ui.md §3.8.10), built from
/// <see cref="BuildMenuLayout"/>: the shared info box frame at the bottom centre with its headline, close and help buttons,
/// the five tabs (small, medium, large, mine, harbour) and on each tab the building buttons of the player's tribe in the
/// original's grid (<see cref="BuildMenuModel.ButtonPosition"/>), each the building's icon from <c>iconconfig.xml</c> with its
/// name as the tooltip. Disabled buttons are drawn in the shape's disabled colour and take no click; a tab without an enabled
/// button is hidden and the shown tabs are packed from the first tab's place (S 00634db0, S 004ba3f0).
/// <para>
/// A click on an enabled button raises <see cref="Chosen"/>; the close button, Esc (the close button's hotkey 27) and a
/// right click on the box raise <see cref="CloseRequested"/> [known]: <c>InfoBoxCreateBuilding::OnMouseButton1Down</c>
/// S 00634040 sets the menu selection's mode to 1 (<c>MenuSelection::SetMode</c> S 00615650), then
/// <c>InfoBox::OnMouseButton1Down</c> S 00631450 resets it (<c>ResetSelection</c> S 00615d10) and consumes the click (returns 1).
/// The box takes the clicks on it, so they never reach the world. It fades in over the frame's
/// <c>fadeInTime</c>; the original's move-in and zoom (<c>moveInTime</c>, <c>zoomTime</c>, <c>zoomInAngle</c>) are not
/// reproduced.
/// </para>
/// </summary>
public sealed partial class BuildMenuView : Control
{
    readonly BuildMenuLayout layout = null!;
    readonly BuildingIcons icons = null!;
    readonly Func<string, Texture2D?> texture = null!;
    readonly Label headline = new() { MouseFilter = MouseFilterEnum.Ignore };
    readonly UiTipButton help = new() { IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = FocusModeEnum.None };
    readonly List<(TextureButton Button, Label Caption)> tabs = new();
    readonly List<Control> pages = new();
    readonly List<(BuildMenuEntry Entry, BaseButton Button, TextureRect Marked)> buttons = new();
    float fadeIn = 0.2f;
    int tab = -1;

    public BuildMenuView() { }

    /// <param name="layout">the layout read from the original's files</param>
    /// <param name="icons">the building icons</param>
    /// <param name="texture">loads a texture by its logical path; null when it is missing</param>
    /// <param name="fadeIn">the frame's <c>fadeInTime</c></param>
    /// <param name="ui">the builder whose default tip popup the buttons' tips show in; null: their text alone</param>
    public BuildMenuView(BuildMenuLayout layout, BuildingIcons icons, Func<string, Texture2D?> texture, float fadeIn, UiBuilder? ui = null)
    {
        ui?.Adopt(this);
        this.layout = layout;
        this.icons = icons;
        this.texture = texture;
        this.fadeIn = fadeIn;
        Name = "BuildMenu";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
    }

    /// <summary>
    /// An enabled building button was clicked.
    /// </summary>
    public event Action<BuildMenuEntry>? Chosen;

    /// <summary>
    /// The close button, Esc or a right click on the box.
    /// </summary>
    public event Action? CloseRequested;

    /// <summary>
    /// The tab shown, −1 for none.
    /// </summary>
    public int Tab => tab;

    /// <summary>
    /// The buttons shown, in the order they were given.
    /// </summary>
    public IEnumerable<BuildMenuEntry> Entries => buttons.Select(b => b.Entry);

    public override void _Ready()
    {
        // the box: its size, centred at the bottom, lifted by its offset
        CustomMinimumSize = layout.Size;
        Size = layout.Size;
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        OffsetLeft = -layout.Size.X / 2 + layout.Offset.X;
        OffsetRight = layout.Size.X / 2 + layout.Offset.X;
        OffsetTop = -layout.Size.Y + layout.Offset.Y;
        OffsetBottom = layout.Offset.Y;
        if (Picture(layout.Frame) is { } frame)
        {
            var nine = NinePatch(frame, layout.Frame!.Border);
            nine.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(nine);
        }
        UiFonts.Style(headline, layout.HeadlineFont);
        headline.Text = layout.Headline;
        headline.Uppercase = layout.HeadlineUpper;
        headline.SelfModulate = layout.HeadlineColour;
        AddChild(headline);
        // the headline's text at its pos and offset in the box, centred vertically on it (Text::Draw S 004b43c0)
        UiBuilder.Anchor(headline, layout.HeadlinePos, layout.HeadlineOffset, layout.HeadlineAlign);
        AddChild(Corner(layout.Close, () => CloseRequested?.Invoke()));
        var (helpNormal, helpHover, helpSize, helpOffset) = layout.Help;
        help.TextureNormal = Picture(helpNormal);
        help.TextureHover = Picture(helpHover);
        Place(help, helpSize, helpOffset);
        AddChild(help);

        var tabRoot = new Control { Position = layout.TabsPos, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(tabRoot);
        for (int i = 0; i < layout.TabButtons.Count; i++)
        {
            var (caption, pos) = layout.TabButtons[i];
            var page = new Control { Position = layout.PagePos, Size = layout.PageSize, Visible = false, MouseFilter = MouseFilterEnum.Ignore };
            if (Picture(layout.PageFrame) is { } pf)
            {
                var nine = NinePatch(pf, layout.PageFrame!.Border);
                nine.MouseFilter = MouseFilterEnum.Ignore;
                nine.Size = layout.PageSize;
                page.AddChild(nine);
            }
            tabRoot.AddChild(page);
            pages.Add(page);
            var button = new TextureButton
            {
                Position = pos, Size = layout.TabButtonSize, IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale,
                TextureNormal = Picture(layout.TabInactive), TextureDisabled = Picture(layout.TabInactive), FocusMode = FocusModeEnum.None,
            };
            var label = UiFonts.Style(new Label { Text = caption, MouseFilter = MouseFilterEnum.Ignore }, layout.TabFont);
            button.AddChild(label);
            // the caption centred on the button's caption point (Button::LayoutCaption S 004afa10: the centre, 0.001 of the
            // screen height higher, the style's shift and the text's offset)
            var (tabSize, tabStyle, tabOffset) = (layout.TabButtonSize, UiButtonStyles.Of(layout.TabStyle), layout.TabCaptionOffset);
            UiBuilder.Anchor(label, screen => TextPlacement.CaptionPoint(tabSize, tabStyle, tabOffset, screen),
                layout.TabCaptionAlign);
            int index = i;
            // Button::OnClicked S 004b12d0: uiClick0 first
            Sadk.Presentation.Audio.UiSounds.Clicks(button);
            button.Pressed += () => SelectTab(index);
            tabRoot.AddChild(button);
            tabs.Add((button, label));
        }
    }

    /// <summary>
    /// Shows the menu with these buttons and tab; <paramref name="helpKey"/> is the help button's tooltip.
    /// </summary>
    public void Open(IReadOnlyList<BuildMenuEntry> entries, int firstTab, string helpKey)
    {
        // the pages are made when the box enters the tree
        if (!IsNodeReady())
        {
            Ready += () => Open(entries, firstTab, helpKey);
            return;
        }
        foreach (var (_, b, _) in buttons) b.GetParent()?.QueueFree();
        buttons.Clear();
        help.TooltipText = helpKey;
        var perTab = new int[pages.Count];
        foreach (var e in entries)
        {
            if (e.Tab < 0 || e.Tab >= pages.Count) continue;
            var pos = BuildMenuModel.ButtonPosition(perTab[e.Tab]++, layout.ItemsOffset, layout.ItemsSpread, layout.ItemsPerLine);
            pages[e.Tab].AddChild(Item(e, pos));
        }
        // RebuildBuildingButtons S 00634db0: a tab without an enabled button is hidden; LayoutTabButtonsHorizontally S 004ba3f0
        // packs the shown ones from the first tab's x
        var visible = BuildMenuModel.VisibleTabs(entries);
        var x = BuildMenuModel.TabX(layout.TabButtons.Count > 0 ? layout.TabButtons[0].Pos.X : 0,
                                    tabs.Select(_ => layout.TabButtonSize.X).ToArray(), visible);
        for (int t = 0; t < tabs.Count; t++)
        {
            tabs[t].Button.Visible = t < visible.Length && visible[t];
            tabs[t].Button.Position = new Vector2(x[t], layout.TabButtons[t].Pos.Y);
        }
        SelectTab(firstTab);
        UiFader.Of(this).In(fadeIn, from: 0f);
    }

    /// <summary>
    /// Hides the menu.
    /// </summary>
    public void Close() => UiFader.Of(this).Snap(shown: false);

    /// <summary>
    /// Marks a button (the type-first placement's chosen type, <c>Button::SetMarked</c>) and clears the others.
    /// </summary>
    public void Mark(BuildMenuEntry? entry)
    {
        foreach (var (e, _, marked) in buttons) marked.Visible = ReferenceEquals(e, entry);
    }

    /// <summary>
    /// Shows a tab's page.
    /// </summary>
    public void SelectTab(int index)
    {
        tab = index;
        for (int t = 0; t < pages.Count; t++)
        {
            pages[t].Visible = t == index;
            tabs[t].Button.TextureNormal = Picture(t == index ? layout.TabActive : layout.TabInactive);
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
        {
            AcceptEvent();
            CloseRequested?.Invoke();
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed(InputActions.Name("ui_cancel"))) return;
        GetViewport().SetInputAsHandled();
        // closeButton's hotkey 27 clicks it (HandleHotkey S 0049ffc0): uiClick0 first
        Sadk.Presentation.Audio.UiSounds.HotkeyClick(FindChild("closeButton", true, false) as BaseButton);
        CloseRequested?.Invoke();
    }

    Control Item(BuildMenuEntry e, Vector2 pos)
    {
        var holder = new Control { Position = pos, Size = layout.ItemsSize, MouseFilter = MouseFilterEnum.Ignore };
        var marked = new TextureRect
        {
            Texture = Picture(layout.ButtonMarked), Size = layout.ItemsSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale, Visible = false, MouseFilter = MouseFilterEnum.Ignore,
        };
        holder.AddChild(marked);
        var button = new UiTipButton
        {
            Name = e.Entry.Key,
            Size = layout.ItemsSize, IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Picture(icons.Of(e.Building)), Disabled = !e.Enabled, FocusMode = FocusModeEnum.None,
            // the building's name, a key of the original's text tables (the tooltip of kind 0, S 0064b610)
            TooltipText = e.Building.Name,
        };
        // BuildingButton::CreateForBuilding S 0064b610: the building tip (TooltipCache kind 0) with the type as data
        UiTips.SetProvider(button, RichTipKinds.Building, e.Building);
        // a disabled widget draws with its shape's disabledColor, by default 0.4667 grey, alpha 1 (nUi::Shape, ingame-ui.md
        // §2.4, S 004aa700); the buildingButton element sets none
        if (!e.Enabled) button.SelfModulate = DisabledColour;
        var hover = new TextureRect
        {
            Texture = Picture(layout.ButtonHover), Size = layout.ItemsSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale, Visible = false, MouseFilter = MouseFilterEnum.Ignore,
        };
        button.MouseEntered += () => hover.Visible = !button.Disabled;
        button.MouseExited += () => hover.Visible = false;
        Sadk.Presentation.Audio.UiSounds.Clicks(button);
        button.Pressed += () => Chosen?.Invoke(e);
        holder.AddChild(button);
        holder.AddChild(hover);
        buttons.Add((e, button, marked));
        return holder;
    }

    TextureButton Corner((UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) corner, Action pressed)
    {
        var b = new TextureButton
        {
            IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Picture(corner.Normal), TextureHover = Picture(corner.Hover), FocusMode = FocusModeEnum.None,
        };
        Place(b, corner.Size, corner.Offset);
        Sadk.Presentation.Audio.UiSounds.Clicks(b);
        b.Pressed += pressed;
        return b;
    }

    // a corner widget: aligned right and top, moved by its offset (ingame-ui.md §3.1.5)
    void Place(Control c, Vector2 size, Vector2 offset)
    {
        c.Size = size;
        c.Position = new Vector2(layout.Size.X - size.X + offset.X, offset.Y);
    }

    /// <summary>
    /// <c>nUi::Shape</c>'s default <c>disabledColor</c> (ingame-ui.md §2.4, the shape constructor S 004aa700).
    /// </summary>
    public static Color DisabledColour => new(0.4667f, 0.4667f, 0.4667f, 1f);

    AtlasTexture? Picture(UiPicture? p) =>
        p is not null && texture(p.Texture) is { } atlas ? new AtlasTexture { Atlas = atlas, Region = p.Region, FilterClip = true } : null;

    static NinePatchRect NinePatch(Texture2D t, int border) => new()
    {
        Texture = t, PatchMarginLeft = border, PatchMarginRight = border, PatchMarginTop = border, PatchMarginBottom = border,
        MouseFilter = MouseFilterEnum.Stop,
    };
}
