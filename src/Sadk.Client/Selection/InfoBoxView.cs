using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The info box of the selection (<c>nMenu::InfoBox</c> and its kinds, ingame-ui.md §3.6): the shared frame at the bottom
/// centre with the box's own size, its headline, the close button (resets the selection, hotkey Esc) and the help button,
/// then the kind's content (<see cref="InfoBoxContent"/>): the flag, construction, production, mine, store and default boxes
/// built from their elements' members (<see cref="Members"/>); the street and create-flag boxes are the frame only. It fades in over the frame's
/// <c>fadeInTime</c> and fades out over <c>fadeOutTime</c> (<see cref="Hide"/>); the original's move-in, move-out and zoom are not
/// reproduced. The create-building box is the build menu's
/// (<see cref="BuildMenuView"/>).
/// </summary>
public sealed partial class InfoBoxView : Control
{
    readonly SelectionLayout layout = null!;
    readonly BuildingIcons icons = null!;
    readonly GoodIcons goods = null!;
    readonly Func<string, Texture2D?> texture = null!;
    readonly float fadeIn;
    readonly UiBuilder? ui;
    Control? body;
    Label? headlineLabel;
    bool builtNoEntry;
    string shown = "";

    public InfoBoxView() { }

    /// <param name="layout">the boxes as the layout gives them</param>
    /// <param name="icons">the building icons</param>
    /// <param name="goods">the good icons</param>
    /// <param name="texture">loads a texture by its logical path</param>
    /// <param name="fadeIn">the frame's <c>fadeInTime</c></param>
    /// <param name="ui">builds the boxes' members from their elements (with <c>templates.xml</c>); null shows only the frame and
    /// the box's frame</param>
    public InfoBoxView(SelectionLayout layout, BuildingIcons icons, GoodIcons goods, Func<string, Texture2D?> texture, float fadeIn, UiBuilder? ui = null)
    {
        this.ui = ui;
        this.layout = layout;
        this.icons = icons;
        this.goods = goods;
        this.texture = texture;
        this.fadeIn = fadeIn;
        Name = "InfoBox";
        Visible = false;
        ui?.Kinds.TryAdd(UiSacrificeButton.Kind, () => new UiSacrificeButton());
        MouseFilter = MouseFilterEnum.Stop;
    }

    /// <summary>
    /// The selection whose box this is: the boxes' own controls send their commands through it (the store's and the barracks'
    /// good buttons, the sacrifice buttons).
    /// </summary>
    public MenuSelection? Selection { get; set; }

    /// <summary>
    /// The close button or Esc (<c>closeButton</c>, hotkey 27).
    /// </summary>
    public event Action? CloseRequested;

    /// <summary>
    /// The box element shown, empty when hidden.
    /// </summary>
    public string Shown => Visible ? shown : "";

    /// <summary>
    /// The headline shown (a text key).
    /// </summary>
    public string Headline { get; private set; } = "";

    /// <summary>
    /// Shows the box for this content, or hides it when the kind has no box (null layout).
    /// </summary>
    public void Show(InfoBoxLayout? box, InfoBoxContent content)
    {
        if (box is null)
        {
            Hide();
            return;
        }
        // SetSelectionKind S 00616f40: another kind's box hides the active one (its animation, InfoBox::Hide S 00631bc0) and opens
        if (Visible && shown != box.Element) Hide();
        bool fresh = !Visible || builtNoEntry != content.NoEntry;
        if (fresh) Build(box, content);
        Refresh(content);
        if (!fresh) return;
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        tween.TweenProperty(this, "modulate:a", 1f, Math.Max(fadeIn, 0.001f));
    }

    /// <summary>
    /// The frame's <c>fadeOutTime</c> (<c>InfoBox +0x4d4</c>, 0.2 s by the constructor S 00631820).
    /// </summary>
    public float FadeOutTime { get; set; }

    /// <summary>
    /// The frame's <c>moveOutTime</c> (<c>InfoBox +0x4dc</c>, 0.3 s by the constructor S 00631820): how long the hidden box lasts
    /// (its mover ends it).
    /// </summary>
    public float MoveOutTime { get; set; }

    /// <summary>
    /// The box going out, while it fades (null when none).
    /// </summary>
    public Control? Closing { get; private set; }

    /// <summary>
    /// <c>InfoBox::Hide</c> S 00631bc0: the running animations dropped, the box sent behind its siblings (sort key −1, the old one
    /// kept for the next show), faded out over <c>fadeOutTime</c> and ended (<c>vtbl+0x28</c>, hidden) when its mover stops after
    /// <c>moveOutTime</c>. The remake moves the shown contents into a closing copy that fades and is freed, so the box can show
    /// the next kind's contents at once, as the original's separate box objects do.
    /// <para>[TODO] S 00631bc0: the mover towards the deployment's first position (easing 1) and the zoom-out over
    /// <c>zoomTime</c> (<c>nUi_AttachScaleOutAnimation</c>) are not built, as the show's move-in and zoom are not.</para>
    /// </summary>
    public new void Hide()
    {
        if (Visible && body is not null && GetParent() is { } parent && Math.Max(FadeOutTime, MoveOutTime) > 0f)
        {
            Closing?.QueueFree();
            var ghost = new Control
            {
                Name = "InfoBoxClosing", MouseFilter = MouseFilterEnum.Ignore, Modulate = Modulate,
                AnchorLeft = AnchorLeft, AnchorRight = AnchorRight, AnchorTop = AnchorTop, AnchorBottom = AnchorBottom,
                OffsetLeft = OffsetLeft, OffsetRight = OffsetRight, OffsetTop = OffsetTop, OffsetBottom = OffsetBottom,
            };
            parent.AddChild(ghost);
            // sort key −1: behind the box that opens next [known]: InfoBox::Hide S 00631bc0 saves the sort key (+0x178) and sets
            // −1 (Object::SetSortKey S 004a0ad0), whose SortChildren S 004a0550 qsorts the parent's children ascending by it
            // (comparator S 0049fe40); Object::RenderRecursive S 004a1370 draws the children first to last, so a lower key draws
            // first, behind
            parent.MoveChild(ghost, GetIndex());
            body.Reparent(ghost, false);
            IgnoreMouse(body);
            Closing = ghost;
            var tween = ghost.CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
            tween.TweenProperty(ghost, "modulate:a", 0f, Math.Max(FadeOutTime, 0.001f));
            if (MoveOutTime > FadeOutTime) tween.TweenInterval(MoveOutTime - FadeOutTime);
            tween.TweenCallback(Callable.From(() =>
            {
                if (Closing == ghost) Closing = null;
                ghost.QueueFree();
            }));
            body = null;
            headlineLabel = null;
            ClearMembers();
        }
        Visible = false;
        shown = "";
    }

    static void IgnoreMouse(Control c)
    {
        c.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var child in c.GetChildren())
            if (child is Control cc) IgnoreMouse(cc);
    }

    void Build(InfoBoxLayout box, InfoBoxContent content)
    {
        body?.QueueFree();
        ClearMembers();
        shown = box.Element;
        builtNoEntry = content.NoEntry;
        // the production box without its input column is narrower (S 00635312: width − contWorker.x + contEntry.x)
        var size = content.NoEntry && ui is not null && box.Own is { } narrowed ? new Vector2(NoEntryWidth(ui.Templates.Element(narrowed), box.Size.X), box.Size.Y) : box.Size;
        layoutSize = size;
        shownBox = box;
        corners.Clear();
        Place(size);
        body = new Control { MouseFilter = MouseFilterEnum.Ignore };
        body.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(body);
        if (Picture(box.Frame) is { } frame)
        {
            // on the original's whole-pixel rectangle (UiSprite_RenderToOwnerRect S 004aa310), so a box between two pixels sits as there
            var nine = new SnappedNinePatch
            {
                Texture = frame, PatchMarginLeft = box.Frame!.Border, PatchMarginRight = box.Frame.Border, PatchMarginTop = box.Frame.Border,
                PatchMarginBottom = box.Frame.Border, MouseFilter = MouseFilterEnum.Stop,
            };
            nine.SetAnchorsPreset(LayoutPreset.FullRect);
            body.AddChild(nine);
        }
        var headline = new Label { MouseFilter = MouseFilterEnum.Ignore, Uppercase = box.HeadlineUpper };
        if (box.HeadlineFontName is { } font) UiFonts.StyleLayout(headline, font);
        else UiFonts.Style(headline, box.HeadlineFont);
        headline.SelfModulate = box.HeadlineColour;
        headline.Text = content.Headline;
        Headline = content.Headline;
        headlineLabel = headline;
        body.AddChild(headline);
        // the headline's text at its pos and offset in the box, centred vertically on it (Text::Draw S 004b43c0)
        UiBuilder.Anchor(headline, box.HeadlinePos, box.HeadlineOffset, box.HeadlineAlign);
        var close = Corner(box, box.Close, () => CloseRequested?.Invoke());
        corners.Add((close, box.Close.Size, box.Close.Offset));
        body.AddChild(closeButton = close);
        var help = Corner(box, box.Help, null);
        corners.Add((help, box.Help.Size, box.Help.Offset));
        help.Name = "helpButton";
        help.TooltipText = content.Help ?? "";
        // [known] InfoBox::UpdateHelpText S 006316e0 (the boxes of a selected building): the info-box building tip (TooltipCache kind 4,
        // set on the help button by InfoBox::LoadFromXml S 00631310) with the building's type as data and its name as description
        if (content.Building is { } helpBuilding)
        {
            UiTips.SetProvider(help, RichTipKinds.InfoboxBuilding, helpBuilding);
            help.TooltipText = helpBuilding.Name;
        }
        body.AddChild(help);

        if (ui is not null && Members(content.Kind) is { } table && box.Own is { } own)
            BuildMembers(ui.Templates.Element(own), table, content, size);
        else if (ui is not null && content.Kind == SelectionKind.Fight && box.Own is { } fight)
            BuildFight(ui.Templates.Element(fight), size);
    }

    // the box's per-frame update: the headline follows the selected object (InfoBox::SetHeadlineFromBuilding S 006312f0 in the
    // building boxes' updates, InfoBoxContent.HeadlineFromBuilding), then the members; the running sacrifice box writes its own
    // headline (InfoBoxSacrificeRunning::Update S 00636d80, RefreshSacrifice) and keeps it otherwise
    void Refresh(InfoBoxContent content)
    {
        if (headlineLabel is not null && content.Headline != Headline && content.Kind != SelectionKind.SacrificeRunning)
        {
            headlineLabel.Text = content.Headline;
            Headline = content.Headline;
        }
        RefreshMembers(content);
    }

    Vector2 layoutSize;
    InfoBoxLayout? shownBox;
    readonly List<(Control Button, Vector2 Size, Vector2 Offset)> corners = new();

    // the frame at the bottom centre with its size (the deployment aligned centre and bottom, offset by the layout's offset)
    void Place(Vector2 size)
    {
        var offset = shownBox?.Offset ?? Vector2.Zero;
        CustomMinimumSize = size;
        Size = size;
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        OffsetLeft = -size.X / 2 + offset.X;
        OffsetRight = size.X / 2 + offset.X;
        OffsetTop = -size.Y + offset.Y;
        OffsetBottom = offset.Y;
    }

    /// <summary>
    /// The box's width now (<c>nUi::Deployment::SetWidth</c> on the box's deployment, which the ship-route box changes with its
    /// part): the frame stays centred at the bottom, the close and help buttons keep their place at its right edge.
    /// </summary>
    public float Width => Size.X;

    /// <summary>
    /// <c>Deployment::SetWidth</c> on the box (<c>InfoBoxShipRoute::Update</c> S 0063cb70): the frame takes the width, centred as
    /// its deployment aligns it, and the corner buttons move with its right edge.
    /// </summary>
    void SetBoxWidth(float width)
    {
        if (Size.X == width) return;
        Place(new Vector2(width, Size.Y));
        foreach (var (button, size, offset) in corners) button.Position = new Vector2(width - size.X + offset.X, offset.Y);
    }

    TextureButton Corner(InfoBoxLayout box, (UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) corner, Action? pressed)
    {
        var b = new UiTipButton
        {
            IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = FocusModeEnum.None,
            TextureNormal = Picture(corner.Normal), TextureHover = Picture(corner.Hover), Size = corner.Size,
            Position = new Vector2(Size.X - corner.Size.X + corner.Offset.X, corner.Offset.Y),
        };
        // a button's click (Button::OnClicked S 004b12d0): uiClick0 first
        Sadk.Presentation.Audio.UiSounds.Clicks(b);
        if (pressed is not null) b.Pressed += pressed;
        return b;
    }

    public override void _GuiInput(InputEvent e)
    {
        // a right click on a box resets the selection and is consumed [known] (nMenu::InfoBox::OnMouseButton1Down S 00631450:
        // buttonPressed[1] = 1, MenuSelection::ResetSelection S 00615d10, return 1; no message-box fade, unlike the action panel
        // S 005f06f0; the build-menu box S 00634040 first sets MenuSelection mode 1)
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
        {
            AcceptEvent();
            CloseRequested?.Invoke();
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        // closeButton's hotkey 27 clicks it (HandleHotkey S 0049ffc0): uiClick0 first
        Sadk.Presentation.Audio.UiSounds.HotkeyClick(closeButton);
        CloseRequested?.Invoke();
    }

    // the box's close button (closeButton), null before the box is built
    TextureButton? closeButton;

    AtlasTexture? Picture(UiPicture? p) =>
        p is not null && texture(p.Texture) is { } atlas ? new AtlasTexture { Atlas = atlas, Region = p.Region, FilterClip = true } : null;
}

/// <summary>
/// The goods icons of <c>iconconfig.xml &lt;Goods&gt;</c> (<c>nMenu::IconConfig</c>): a child per good, named after the good's
/// name, with <c>texture</c>, <c>pos</c> and <c>size</c>. Looked up by the good's name with its spaces made <c>_</c>,
/// case-sensitive and exact [known] (<c>XmlDoc::FindChild</c> S 006e7980: the first child whose name has the same length and
/// the same bytes, <c>Mem_Compare3Way</c> S 00408080, no case folding; the <c>&lt;Sacrifices&gt;</c> group the same).
/// </summary>
public sealed class GoodIcons
{
    readonly Dictionary<string, UiPicture> icons = new(StringComparer.Ordinal);
    readonly Dictionary<string, UiPicture> sacrifices = new(StringComparer.Ordinal);
    System.Xml.Linq.XElement? root;

    public int Count => icons.Count;

    /// <summary>
    /// The empty good button's picture (<c>&lt;Goods&gt;&lt;EmptyGood&gt;</c>, read by <c>IconConfig::LoadFromXml</c>, string
    /// S 007f13bc; applied by <c>GoodButton::Clear</c> S 006309b0).
    /// </summary>
    public const string EmptyGood = "EmptyGood";

    public static GoodIcons Read(System.Xml.Linq.XDocument? doc)
    {
        var g = new GoodIcons { root = doc?.Root };
        foreach (var e in doc?.Root?.Element("Goods")?.Elements() ?? Enumerable.Empty<System.Xml.Linq.XElement>())
        {
            var texture = (string?)e.Attribute("texture");
            var pos = BuildMenuLayout.Pair(e, "pos");
            var size = BuildMenuLayout.Pair(e, "size");
            if (texture is null || pos is null || size is null) continue;
            g.icons.TryAdd(e.Name.LocalName, new UiPicture($"game/gfx/{texture}.dds", new Rect2(pos.Value, size.Value)));
        }
        // the sacrifices' icons (S 00611320: the group <Sacrifices>, a child per sacrifice named like its name)
        foreach (var e in doc?.Root?.Element("Sacrifices")?.Elements() ?? Enumerable.Empty<System.Xml.Linq.XElement>())
        {
            var texture = (string?)e.Attribute("texture");
            var pos = BuildMenuLayout.Pair(e, "pos");
            var size = BuildMenuLayout.Pair(e, "size");
            if (texture is null || pos is null || size is null) continue;
            g.sacrifices.TryAdd(e.Name.LocalName, new UiPicture($"game/gfx/{texture}.dds", new Rect2(pos.Value, size.Value)));
        }
        return g;
    }

    /// <summary>
    /// A good's icon by its name: the element is the name with every space made <c>_</c> (<c>IconConfig::LoadFromXml</c>
    /// S 0061236d: <c>"Food Salt Scots"</c> is <c>&lt;Food_Salt_Scots&gt;</c>); null when the file has none.
    /// </summary>
    public UiPicture? Of(string goodName) => icons.GetValueOrDefault(goodName.Replace(' ', '_'));

    /// <summary>
    /// A sacrifice's icon by its name (<c>sf_setName</c>, every space made <c>_</c>; <c>IconConfig::LoadFromXml</c> S 00611320 reads
    /// the group <c>&lt;Sacrifices&gt;</c> into the map of the large good icons, keyed by the sacrifice's id); null when the file
    /// has none.
    /// </summary>
    public UiPicture? OfSacrifice(string name) => sacrifices.GetValueOrDefault(name.Replace(' ', '_'));

    /// <summary>
    /// Another icon of the file: the child <paramref name="name"/> of the section <paramref name="section"/> (e.g.
    /// <c>&lt;BorderDist&gt;&lt;dist0&gt;</c>, <c>IconConfig::borderDistIcon0</c>), with its <c>texture</c>, <c>pos</c> and
    /// <c>size</c>; null when the file has none.
    /// </summary>
    public UiPicture? Icon(string section, string name)
    {
        if (root?.Element(section)?.Element(name) is not { } e || (string?)e.Attribute("texture") is not { } texture) return null;
        return BuildMenuLayout.Pair(e, "pos") is { } pos && BuildMenuLayout.Pair(e, "size") is { } size
            ? new UiPicture($"game/gfx/{texture}.dds", new Rect2(pos, size)) : null;
    }
}
