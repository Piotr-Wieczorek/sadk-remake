using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Presentation.Ui;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The info box of the selection (<c>nMenu::InfoBox</c> and its kinds, ingame-ui.md §3.6): the shared frame at the bottom
/// centre with the box's own size, its headline, the close button (resets the selection, hotkey Esc) and the help button,
/// then the box's own part (<see cref="IInfoBox"/>, <see cref="InfoBoxPart"/>): its members built from its element, its content
/// read and written every frame; the street and create-flag boxes are the frame only. It fades in over the frame's
/// <c>fadeInTime</c> and fades out over <c>fadeOutTime</c> (<see cref="Hide"/>); the original's move-in, move-out and zoom are not
/// reproduced. The create-building box is the build menu's
/// (<see cref="BuildMenuView"/>). The view keeps the boxes it built, one per box type, and shows a kept box again for the next
/// object of its type (docs/remake/mod-api.md M12 "Kept info boxes").
/// </summary>
public sealed partial class InfoBoxView : Control
{
    readonly SelectionLayout layout = null!;
    readonly BuildingIcons icons = null!;
    readonly GoodIcons goods = null!;
    readonly Func<string, Texture2D?> texture = null!;
    readonly float fadeIn;
    readonly UiBuilder? ui;
    InfoBoxPart? part;
    // the variant of the box shown last (a hidden box keeps it: the next box fades in anyway)
    int builtVariant;
    SelectionTarget shownTarget;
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
        ui?.Adopt(this);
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
    public string Headline => Current.Headline;

    /// <summary>
    /// The shown box's part, null when hidden.
    /// </summary>
    public InfoBoxPart? Part => Visible ? part : null;

    readonly WatchedAnswer<BoxContentQuery, BoxContent> content = new();

    /// <summary>
    /// Shows the box <paramref name="info"/> with its layout for the selected object; hides it when there is no box, no layout
    /// of it or no shown instance (<see cref="IInfoBox.Open"/>). Its content is a standing question
    /// (<see cref="BoxContentQuery"/>, docs/remake/sim-boundary.md §4.4) that the thread holding the world answers with every
    /// frame: a box opens, and follows another selected object, with the frame after the selection; without a simulation
    /// thread (<paramref name="host"/> null or not threaded) it is read at once.
    /// </summary>
    public void Show(IInfoBox? info, InfoBoxLayout? box, IMatchHost? host, IWorldView world, SelectionTarget target, int local)
    {
        if (info is null || box is null)
        {
            Hide();
            return;
        }
        // SetSelectionKind S 00616f40: another kind's box hides the active one (its animation, InfoBox::Hide S 00631bc0) and opens
        if (Visible && shown != box.Element) Hide();
        if (part is null || part.Box != info)
        {
            // the box kept for the type shows again with its own instance (docs/remake/mod-api.md M12 "Kept info boxes"), else a
            // new instance opens
            reopening = Reusable(info, box, world);
            if (reopening is { Part: { } again }) part = again;
            else
            {
                part = info.Open();
                if (part is null)
                {
                    Hide();
                    return;
                }
                part.Init(info, box.Headline, this);
            }
        }
        shownWorld = world;
        // the content of the frame shown now; none yet for a new question: the box stays as it is until the next frame
        if (!content.TryAnswer(host, world, new BoxContentQuery(info.Name, target, local, box.Headline, part.NewContent), out var read)) return;
        part.Show(read);
        bool moved = shownTarget != target;
        shownTarget = target;
        // a new box or another shape of its members builds it again, or shows its kept box again; it fades in unless it showed
        // already with that shape (another box of the same element keeps its place, as the original's one box object of the element
        // does); another shape of the components' sections builds it again without a fade
        bool fade = !Visible || builtVariant != part.Variant;
        int shape = ComponentSectionsView.Shape(part.Sections);
        if (fade || Current.Box != info || Current.SectionsShape != shape)
        {
            shownAgain = reopening is { } k && k.Part == part && k.Variant == part.Variant && k.SectionsShape == shape && part.ShowsAgain
                && keptBoxes.Holds(info, k);
            if (shownAgain) Reopen(reopening!);
            else Build(box, part);
        }
        // the shown box follows another object of its type: its headline and help tip are that object's
        else if (moved) WriteHolder(Current, part);
        reopening = null;
        part.RefreshWithExtensions();
        Current.Sections?.Refresh(part.Sections);
        if (check is not null) StepCheck(read);
        if (!fade) return;
        UiFader.Of(this).In(fadeIn, from: 0f);
    }

    /// <summary>
    /// <see cref="Show(IInfoBox?, InfoBoxLayout?, IMatchHost?, IWorldView, SelectionTarget, int)"/> without a simulation thread:
    /// the content is read from <paramref name="world"/> at once (the tests, a still world).
    /// </summary>
    public void Show(IInfoBox? info, InfoBoxLayout? box, IWorldView world, SelectionTarget target, int local) =>
        Show(info, box, null, world, target, local);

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
    /// <c>moveOutTime</c>. The remake moves the shown contents into a closing copy that fades, so the box can show the next kind's
    /// contents at once, as the original's separate box objects do; a kept box's contents come back to the view when the copy
    /// ends (docs/remake/mod-api.md M12 "Kept info boxes"), any other's are freed with it.
    /// <para>[TODO] S 00631bc0: the mover towards the deployment's first position (easing 1) and the zoom-out over
    /// <c>zoomTime</c> (<c>nUi_AttachScaleOutAnimation</c>) are not built, as the show's move-in and zoom are not.</para>
    /// </summary>
    public new void Hide()
    {
        EndCheck();
        var b = built;
        if (Visible && b?.Body is { } body && GetParent() is { } parent && Math.Max(FadeOutTime, MoveOutTime) > 0f)
        {
            EndClosing();
            // the copy takes no mouse (its own filters stay as they are, so a kept box shows again with them)
            var ghost = new Control
            {
                Name = "InfoBoxClosing", MouseFilter = MouseFilterEnum.Ignore, MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled,
                Modulate = Modulate, AnchorLeft = AnchorLeft, AnchorRight = AnchorRight, AnchorTop = AnchorTop, AnchorBottom = AnchorBottom,
                OffsetLeft = OffsetLeft, OffsetRight = OffsetRight, OffsetTop = OffsetTop, OffsetBottom = OffsetBottom,
            };
            parent.AddChild(ghost);
            // sort key −1: behind the box that opens next [known]: InfoBox::Hide S 00631bc0 saves the sort key (+0x178) and sets
            // −1 (Object::SetSortKey S 004a0ad0), whose SortChildren S 004a0550 qsorts the parent's children ascending by it
            // (comparator S 0049fe40); Object::RenderRecursive S 004a1370 draws the children first to last, so a lower key draws
            // first, behind
            parent.MoveChild(ghost, GetIndex());
            body.Reparent(ghost, false);
            b.Closing = true;
            Closing = ghost;
            closingBox = b;
            // faded out, then ended when the mover stops (the longer of the two times)
            // the closing copy may be gone when its fade or timer ends: the next Hide ends it, as the match's end frees it
            void End()
            {
                if (Closing == ghost) EndClosing();
            }
            UiFader.Of(ghost).Out(FadeOutTime, done: () =>
            {
                if (!IsInstanceValid(ghost) || !ghost.IsInsideTree()) End();
                else if (MoveOutTime > FadeOutTime) ghost.GetTree().CreateTimer(MoveOutTime - FadeOutTime, true, false, true).Timeout += End;
                else End();
            });
        }
        else if (b is not null) Leave(b);
        Use(null);
        Visible = false;
        shown = "";
        part = null;
        reopening = null;
        content.Dispose();
    }

    void Build(InfoBoxLayout box, InfoBoxPart content)
    {
        // the box shown so far: kept and idle when it is another type's kept box, else freed (this type's is replaced)
        if (built is { } before)
        {
            Use(null);
            if (before.Box == content.Box) keptBoxes.Forget(before.Box, before);
            Leave(before);
        }
        // a new build of an instance built before (another shape of its members): what it remembers of the old ones goes
        if (content.BuiltOnce) content.Reopened();
        Note(Make(box, content));
    }

    // the box built for the instance and shown (not yet kept)
    Built Make(InfoBoxLayout box, InfoBoxPart content)
    {
        var b = new Built { Box = content.Box, Part = content, Layout = box, Variant = content.Variant, SectionsShape = ComponentSectionsView.Shape(content.Sections) };
        Use(b);
        shown = box.Element;
        builtVariant = content.Variant;
        // the box's own size (the production box without its input column is narrower), taller by the components' sections
        // when its element has their slot (a remake addition, mods.md §14.2)
        b.Own = ui is not null && box.Own is { } ownXml ? ui.Templates.Element(ownXml) : null;
        var size = b.Own is { } own ? content.SizeOf(own, box.Size) : box.Size;
        var slot = ui is not null && box.Own is { } withSlot && content.Sections.Count > 0 ? ComponentSectionsView.SlotOf(ui, withSlot) : null;
        float ownHeight = size.Y;
        if (slot is not null) size.Y += ComponentSectionsView.Height(slot, content.Sections);
        b.LayoutSize = size;
        Place(size);
        var body = b.Body = new Control { MouseFilter = MouseFilterEnum.Ignore };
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
        b.Headline = content.Headline;
        b.HeadlineLabel = headline;
        body.AddChild(headline);
        // the headline's text at its pos and offset in the box, centred vertically on it (Text::Draw S 004b43c0)
        UiBuilder.Anchor(headline, box.HeadlinePos, box.HeadlineOffset, box.HeadlineAlign);
        var close = Corner(box, box.Close, () => CloseRequested?.Invoke());
        b.Corners.Add((close, box.Close.Size, box.Close.Offset));
        body.AddChild(b.Close = close);
        var help = b.Help = Corner(box, box.Help, null);
        b.Corners.Add((help, box.Help.Size, box.Help.Offset));
        help.Name = "helpButton";
        WriteHolder(b, content);
        body.AddChild(help);

        // the box's own members in its own size: the sections only add to the frame below them
        if (b.Own is { } members) content.BuildWithExtensions(members, new Vector2(size.X, ownHeight));
        if (slot is not null)
            b.Sections = ComponentSectionsView.Build(ui!, slot, body, content.Sections, ownHeight, size, () => part?.Holder ?? content.Holder,
                good => good.Definition is Sadk.Engine.Content.GoodDef g ? Picture(Goods.Of(g.Name)) : null, c => Selection?.Send(c));
        content.AfterBuild();
        content.BuiltOnce = true;
        return b;
    }

    // what the frame shows of the selected object (the box's build, and a kept box shown again): the headline, and the help
    // button's text and tip
    void WriteHolder(Built b, InfoBoxPart content)
    {
        if (b.Headline != content.Headline && b.HeadlineLabel is { } label)
        {
            label.Text = content.Headline;
            b.Headline = content.Headline;
        }
        if (b.Help is not { } help) return;
        help.TooltipText = content.Help ?? "";
        // [known] InfoBox::UpdateHelpText S 006316e0 (the boxes of a selected building): the info-box building tip (TooltipCache kind 4,
        // set on the help button by InfoBox::LoadFromXml S 00631310) with the building's type as data and its name as description
        if (content.Building is { } helpBuilding)
        {
            UiTips.SetProvider(help, RichTipKinds.InfoboxBuilding, helpBuilding);
            help.TooltipText = helpBuilding.Name;
        }
        else UiTips.ClearProvider(help);
    }

    /// <summary>
    /// The headline written (a text key): the boxes' per-frame updates make it follow the selected object
    /// (<c>InfoBox::SetHeadlineFromBuilding</c> S 006312f0, <see cref="InfoBoxPart.Refresh"/>).
    /// </summary>
    [ModApi]
    public void SetHeadline(string headline)
    {
        if (Current.HeadlineLabel is not { } label || headline == Headline) return;
        label.Text = headline;
        Current.Headline = headline;
    }

    // the frame at the bottom centre with its size (the deployment aligned centre and bottom, offset by the layout's offset)
    void Place(Vector2 size)
    {
        var offset = Current.Layout?.Offset ?? Vector2.Zero;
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
    /// The box's size as its layout and its part give it when it was built.
    /// </summary>
    public Vector2 LayoutSize => Current.LayoutSize;

    /// <summary>
    /// <c>Deployment::SetWidth</c> on the box (<c>InfoBoxShipRoute::Update</c> S 0063cb70): the frame takes the width, centred as
    /// its deployment aligns it, and the corner buttons move with its right edge.
    /// </summary>
    public void SetBoxWidth(float width)
    {
        if (Size.X == width) return;
        Place(new Vector2(width, Size.Y));
        PlaceCorners(width);
    }

    // the close and help buttons at the frame's right edge
    void PlaceCorners(float width)
    {
        foreach (var (button, size, offset) in Current.Corners) button.Position = new Vector2(width - size.X + offset.X, offset.Y);
    }

    UiTipButton Corner(InfoBoxLayout box, (UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) corner, Action? pressed)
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
        if (!Visible || !e.IsActionPressed(InputActions.Name("ui_cancel"))) return;
        GetViewport().SetInputAsHandled();
        // closeButton's hotkey 27 clicks it (HandleHotkey S 0049ffc0): uiClick0 first
        Sadk.Presentation.Audio.UiSounds.HotkeyClick(Current.Close);
        CloseRequested?.Invoke();
    }

    readonly Dictionary<UiPicture, AtlasTexture> pictures = new();

    /// <summary>
    /// A picture of the layout's textures, null for none; one texture per picture for as long as the view lives, so the boxes'
    /// per-frame writes make none.
    /// </summary>
    [ModApi]
    public AtlasTexture? Picture(UiPicture? p)
    {
        if (p is null) return null;
        if (pictures.TryGetValue(p, out var made)) return made;
        if (texture(p.Texture) is not { } atlas) return null;
        made = new AtlasTexture { Atlas = atlas, Region = p.Region, FilterClip = true };
        pictures[p] = made;
        return made;
    }
}

/// <summary>
/// The goods icons of <c>iconconfig.xml &lt;Goods&gt;</c> (<see cref="Panels.IconConfig"/>, <c>nMenu::IconConfig</c>): a child per
/// good, named after the good's name. Looked up by the good's name with its spaces made <c>_</c>,
/// case-sensitive and exact [known] (<c>XmlDoc::FindChild</c> S 006e7980: the first child whose name has the same length and
/// the same bytes, <c>Mem_Compare3Way</c> S 00408080, no case folding; the <c>&lt;Sacrifices&gt;</c> group the same).
/// </summary>
public sealed class GoodIcons
{
    readonly IReadOnlyDictionary<string, UiPicture> icons, sacrifices;
    readonly System.Xml.Linq.XElement? root;

    internal GoodIcons(System.Xml.Linq.XElement? root, IReadOnlyDictionary<string, UiPicture> icons, IReadOnlyDictionary<string, UiPicture> sacrifices)
    {
        this.root = root;
        this.icons = icons;
        this.sacrifices = sacrifices;
    }

    public int Count => icons.Count;

    /// <summary>
    /// The empty good button's picture (<c>&lt;Goods&gt;&lt;EmptyGood&gt;</c>, read by <c>IconConfig::LoadFromXml</c>, string
    /// S 007f13bc; applied by <c>GoodButton::Clear</c> S 006309b0).
    /// </summary>
    public const string EmptyGood = "EmptyGood";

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
    public UiPicture? Icon(string section, string name) => Panels.IconConfig.Entry(root?.Element(section)?.Element(name));
}
