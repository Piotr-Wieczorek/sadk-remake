using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The info box of the selection (<c>nMenu::InfoBox</c> and its kinds, ingame-ui.md §3.6): the shared frame at the bottom
/// centre with the box's own size, its headline, the close button (resets the selection, hotkey Esc) and the help button,
/// then the kind's content (<see cref="InfoBoxContent"/>): the flag's goods with the <c>!GOODS</c> caption; the construction,
/// production, mine, store and default boxes built from their elements' members (<see cref="Members"/>); the street and
/// create-flag boxes are the frame only. It fades in over the frame's
/// <c>fadeInTime</c>; the original's move-in and zoom are not reproduced. The create-building box is the build menu's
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
    HFlowContainer? goodsList;
    bool builtNoEntry;
    string shown = "";
    string goodsKey = "";

    public InfoBoxView() { }

    /// <param name="layout">the boxes as the layout gives them</param>
    /// <param name="icons">the building icons</param>
    /// <param name="goods">the good icons</param>
    /// <param name="texture">loads a texture by its logical path</param>
    /// <param name="fadeIn">the frame's <c>fadeInTime</c></param>
    /// <param name="ui">builds the boxes' members from their elements (with <c>templates.xml</c>); null shows only the frame and
    /// the flag's goods</param>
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
        bool fresh = !Visible || shown != box.Element || builtNoEntry != content.NoEntry;
        if (fresh) Build(box, content);
        Refresh(content);
        if (!fresh) return;
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        tween.TweenProperty(this, "modulate:a", 1f, Math.Max(fadeIn, 0.001f));
    }

    /// <summary>
    /// Hides the box (z-order back, the original's fade-out is left out).
    /// </summary>
    public new void Hide()
    {
        Visible = false;
        shown = "";
    }

    void Build(InfoBoxLayout box, InfoBoxContent content)
    {
        body?.QueueFree();
        goodsList = null;
        goodsKey = "";
        ClearMembers();
        shown = box.Element;
        builtNoEntry = content.NoEntry;
        // the production box without its input column is narrower (S 00635312: width − contWorker.x + contEntry.x)
        var size = content.NoEntry && ui is not null && box.Own is { } narrowed ? new Vector2(NoEntryWidth(ui.Templates.Element(narrowed), box.Size.X), box.Size.Y) : box.Size;
        CustomMinimumSize = size;
        Size = size;
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        OffsetLeft = -size.X / 2 + box.Offset.X;
        OffsetRight = size.X / 2 + box.Offset.X;
        OffsetTop = -size.Y + box.Offset.Y;
        OffsetBottom = box.Offset.Y;
        body = new Control { MouseFilter = MouseFilterEnum.Ignore };
        body.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(body);
        if (Picture(box.Frame) is { } frame)
        {
            var nine = new NinePatchRect
            {
                Texture = frame, PatchMarginLeft = box.Frame!.Border, PatchMarginRight = box.Frame.Border, PatchMarginTop = box.Frame.Border,
                PatchMarginBottom = box.Frame.Border, MouseFilter = MouseFilterEnum.Stop,
            };
            nine.SetAnchorsPreset(LayoutPreset.FullRect);
            body.AddChild(nine);
        }
        var headline = UiFonts.Style(new Label { MouseFilter = MouseFilterEnum.Ignore, Uppercase = box.HeadlineUpper }, box.HeadlineFont);
        headline.SelfModulate = box.HeadlineColour;
        headline.Text = content.Headline;
        Headline = content.Headline;
        headlineLabel = headline;
        // the original centres a text vertically on its position (ui-toolkit.md §9)
        headline.Position = box.HeadlinePos;
        headline.Resized += () => headline.Position = new Vector2(box.HeadlinePos.X, box.HeadlinePos.Y - headline.Size.Y / 2);
        body.AddChild(headline);
        body.AddChild(Corner(box, box.Close, () => CloseRequested?.Invoke()));
        var help = Corner(box, box.Help, null);
        help.TooltipText = content.Help ?? "";
        body.AddChild(help);

        switch (content.Kind)
        {
            case SelectionKind.Flag:
            {
                // contGoods with the caption !GOODS above it, the goods in rows of six
                var pos = box.Pos("contGoods") ?? new Vector2(15, 65);
                var area = box.ChildSize("contGoods") ?? new Vector2(box.Size.X - 30, 100);
                body.AddChild(Caption(box.Text("textGoods") ?? "", pos + new Vector2(0, -10)));
                goodsList = new HFlowContainer { Position = pos + new Vector2(24, 5), Size = area - new Vector2(24, 5), MouseFilter = MouseFilterEnum.Ignore };
                body.AddChild(goodsList);
                break;
            }
            default:
                if (ui is not null && Members(content.Kind) is { } table && box.Own is { } own)
                    BuildMembers(ui.Templates.Element(own), table, content, size);
                break;
        }
    }

    void Refresh(InfoBoxContent content)
    {
        RefreshMembers(content);
        if (goodsList is null) return;
        var key = string.Join(",", content.Goods.Select(g => $"{g.Good.Key}:{g.Count}"));
        if (key == goodsKey) return;
        goodsKey = key;
        foreach (var c in goodsList.GetChildren()) c.QueueFree();
        foreach (var (good, count) in content.Goods)
        {
            var item = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(46, 46) };
            string name = (good.Definition as Sadk.Engine.Content.GoodDef)?.Name ?? good.Key ?? "?";
            if (Picture(goods.Of(name)) is { } icon)
                item.AddChild(new TextureRect
                {
                    Texture = icon, CustomMinimumSize = new Vector2(40, 40), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TooltipText = name,
                });
            else item.AddChild(new Label { Text = name });
            item.AddChild(new Label { Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), HorizontalAlignment = HorizontalAlignment.Center });
            goodsList.AddChild(item);
        }
    }

    static Label Caption(string key, Vector2 pos)
    {
        var l = UiFonts.Style(new Label { Text = key, MouseFilter = MouseFilterEnum.Ignore }, GaramondRole.Subline);
        l.Position = pos;
        return l;
    }

    TextureButton Corner(InfoBoxLayout box, (UiPicture? Normal, UiPicture? Hover, Vector2 Size, Vector2 Offset) corner, Action? pressed)
    {
        var b = new TextureButton
        {
            IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = FocusModeEnum.None,
            TextureNormal = Picture(corner.Normal), TextureHover = Picture(corner.Hover), Size = corner.Size,
            Position = new Vector2(Size.X - corner.Size.X + corner.Offset.X, corner.Offset.Y),
        };
        if (pressed is not null) b.Pressed += pressed;
        return b;
    }

    public override void _GuiInput(InputEvent e)
    {
        // a right click on a box resets the selection [inferred from the action panel's rule, S 005f06f0]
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
        CloseRequested?.Invoke();
    }

    AtlasTexture? Picture(UiPicture? p) =>
        p is not null && texture(p.Texture) is { } atlas ? new AtlasTexture { Atlas = atlas, Region = p.Region, FilterClip = true } : null;
}

/// <summary>
/// The goods icons of <c>iconconfig.xml &lt;Goods&gt;</c> (<c>nMenu::IconConfig</c>): a child per good, named after the good's
/// name, with <c>texture</c>, <c>pos</c> and <c>size</c>. Looked up by the good's name with its spaces made <c>_</c>, ignoring
/// case [inferred: whether the original's <c>XmlDoc::FindChild</c> ignores case was not read].
/// </summary>
public sealed class GoodIcons
{
    readonly Dictionary<string, UiPicture> icons = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, UiPicture> sacrifices = new(StringComparer.OrdinalIgnoreCase);
    System.Xml.Linq.XElement? root;

    public int Count => icons.Count;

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
