using Godot;
using Core.Game.Rendering.BuildMode;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The info box of the selection (<c>nMenu::InfoBox</c> and its kinds, ingame-ui.md §3.6): the shared frame at the bottom
/// centre with the box's own size, its headline, the close button (resets the selection, hotkey Esc) and the help button,
/// then the kind's content (<see cref="InfoBoxContent"/>): the flag's goods with the <c>!GOODS</c> caption, the construction's
/// building icon, progress bar and <c>N%</c>; the street and create-flag boxes are the frame only. It fades in over the frame's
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
    Control? body;
    Label? percent;
    TextureProgressBar? bar;
    HFlowContainer? goodsList;
    string shown = "";
    string goodsKey = "";

    public InfoBoxView() { }

    public InfoBoxView(SelectionLayout layout, BuildingIcons icons, GoodIcons goods, Func<string, Texture2D?> texture, float fadeIn)
    {
        this.layout = layout;
        this.icons = icons;
        this.goods = goods;
        this.texture = texture;
        this.fadeIn = fadeIn;
        Name = "InfoBox";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
    }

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
        bool fresh = !Visible || shown != box.Element;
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
        percent = null;
        bar = null;
        goodsList = null;
        goodsKey = "";
        shown = box.Element;
        CustomMinimumSize = box.Size;
        Size = box.Size;
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        OffsetLeft = -box.Size.X / 2 + box.Offset.X;
        OffsetRight = box.Size.X / 2 + box.Offset.X;
        OffsetTop = -box.Size.Y + box.Offset.Y;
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
                var size = box.ChildSize("contGoods") ?? new Vector2(box.Size.X - 30, 100);
                body.AddChild(Caption(box.Text("textGoods") ?? "", pos + new Vector2(0, -10)));
                goodsList = new HFlowContainer { Position = pos + new Vector2(24, 5), Size = size - new Vector2(24, 5), MouseFilter = MouseFilterEnum.Ignore };
                body.AddChild(goodsList);
                break;
            }
            case SelectionKind.Construction:
            {
                // picBuilding (56 × 56, left), the progress bar and N% (right), the hammers icon
                if (content.Building is { } def && Picture(icons.Of(def)) is { } icon)
                    body.AddChild(new TextureRect
                    {
                        Texture = icon, Position = new Vector2(30, box.Size.Y / 2 - 28 + 12), Size = new Vector2(56, 56),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
                        MouseFilter = MouseFilterEnum.Ignore,
                    });
                var barPicture = box.Shape("progress", "bar");
                bar = new TextureProgressBar
                {
                    TextureProgress = Picture(barPicture), MinValue = 0, MaxValue = 1, Step = 0.001, MouseFilter = MouseFilterEnum.Ignore,
                    NinePatchStretch = true, Size = barPicture?.Region.Size ?? new Vector2(121, 8),
                    Position = new Vector2(box.Size.X - 93 - (barPicture?.Region.Size.X ?? 121), 12 + 10),
                };
                body.AddChild(bar);
                percent = Caption("", new Vector2(box.Size.X - 89 - 40, 28));
                body.AddChild(percent);
                if (box.Text("textMaterial") is { } material) body.AddChild(Caption(material, (box.Pos("contMaterial") ?? new Vector2(195, 65)) + new Vector2(0, -10)));
                if (box.Text("textWorkers") is { } workers) body.AddChild(Caption(workers, (box.Pos("contWorkers") ?? new Vector2(125, 65)) + new Vector2(0, -10)));
                break;
            }
        }
    }

    void Refresh(InfoBoxContent content)
    {
        if (bar is not null && content.Progress is { } p)
        {
            bar.Value = p;
            if (percent is not null) percent.Text = InfoBoxContent.Percent(p);
        }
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
            Position = new Vector2(box.Size.X - corner.Size.X + corner.Offset.X, corner.Offset.Y),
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
/// name, with <c>texture</c>, <c>pos</c> and <c>size</c>. Looked up by the good's name, ignoring case [inferred: the original's
/// lookup was not read].
/// </summary>
public sealed class GoodIcons
{
    readonly Dictionary<string, UiPicture> icons = new(StringComparer.OrdinalIgnoreCase);

    public int Count => icons.Count;

    public static GoodIcons Read(System.Xml.Linq.XDocument? doc)
    {
        var g = new GoodIcons();
        foreach (var e in doc?.Root?.Element("Goods")?.Elements() ?? Enumerable.Empty<System.Xml.Linq.XElement>())
        {
            var texture = (string?)e.Attribute("texture");
            var pos = BuildMenuLayout.Pair(e, "pos");
            var size = BuildMenuLayout.Pair(e, "size");
            if (texture is null || pos is null || size is null) continue;
            g.icons.TryAdd(e.Name.LocalName, new UiPicture($"game/gfx/{texture}.dds", new Rect2(pos.Value, size.Value)));
        }
        return g;
    }

    public UiPicture? Of(string goodName) => icons.GetValueOrDefault(goodName);
}
