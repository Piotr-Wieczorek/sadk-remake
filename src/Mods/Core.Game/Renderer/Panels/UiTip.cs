using System.Xml.Linq;
using Godot;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The corner of the cursor a tip stands in (<c>&lt;tip align&gt;</c>: <c>topleft</c>, <c>topright</c>, <c>bottomright</c>,
/// <c>bottomleft</c>; <c>nUi::Tip +0x54</c>, read by <c>Tip::LoadFromXml</c> S 004b5d80). <c>Tip::ctor</c> S 004b6180 sets
/// <see cref="TopRight"/>, which a tip without the attribute keeps.
/// </summary>
public enum UiTipAlign
{
    TopLeft = 0,
    TopRight = 1,
    BottomRight = 2,
    BottomLeft = 3,
}

/// <summary>
/// The default tip popup as <c>templates.xml &lt;tipDefault&gt;</c> gives it (<c>nUi::TipListenerDefault</c>, ingame-ui.md
/// §3.2.2): the frame (<c>picture</c>'s nine-slice shape of <c>ui_ingame5</c>), the text block's font and offset, and the
/// <c>border</c> and <c>minsize</c> its size is made from (<c>TipListenerDefault::LoadFromXml</c> S 004c6320).
/// </summary>
public sealed record UiTipLayout(UiElement Picture, UiElement TextBlock, Vector2 Border, Vector2 MinSize)
{
    /// <summary>
    /// The template's name (<c>TipListenerDefault::ctor</c> S 004c61c0).
    /// </summary>
    public const string Template = "tipDefault";

    /// <summary>
    /// The width the text wraps at (<c>TipListenerDefault::CreatePopup</c> S 004c5e30 sizes the text block 200 × 10000 px
    /// before it sets the text).
    /// </summary>
    public const float WrapWidth = 200;

    /// <summary>
    /// The text block's font (<c>Subline_Garamond</c> in the shipped file).
    /// </summary>
    public string? Font => TextBlock.Attr("font");

    /// <summary>
    /// The text block's offset from the frame's centre (its deployment centres it on both axes).
    /// </summary>
    public Vector2 TextOffset => TextBlock.DeploymentPair("offset") ?? Vector2.Zero;

    /// <summary>
    /// The popup's size for a text of <paramref name="text"/> pixels: the larger of <see cref="MinSize"/> and the text plus
    /// twice <see cref="Border"/> per axis (S 004c5e30).
    /// </summary>
    public Vector2 SizeFor(Vector2 text) => new(MathF.Max(MinSize.X, text.X + 2 * Border.X), MathF.Max(MinSize.Y, text.Y + 2 * Border.Y));

    /// <summary>
    /// Reads the template from <c>templates.xml</c>; null when the file has none.
    /// </summary>
    public static UiTipLayout? Read(XDocument? templates, UiTemplates resolver)
    {
        if (templates?.Root?.Element(Template) is not { } e) return null;
        var tip = resolver.Element(e);
        var picture = tip.Child("picture");
        return new UiTipLayout(picture, picture.Child("textblock"), tip.Pair("border") ?? Vector2.Zero, tip.Pair("minsize") ?? Vector2.Zero);
    }
}

/// <summary>
/// The rules of a tip (<c>nUi::Tip</c>, ingame-ui.md §3.2.2; read in the binary): the hover time before it opens, its fades,
/// where it stands, and the layout and pictures every popup is built with.
/// </summary>
public static class UiTips
{
    /// <summary>
    /// How long the owner must be hovered with a still cursor before the tip opens (<c>Tip::Update</c> S 004b5a70: 0.07).
    /// </summary>
    public const float HoverSeconds = 0.07f;

    /// <summary>
    /// The popup's fade in and out (<c>Tip::Update</c>, <c>SetDescriptionAndShowNow</c> S 004b6030, <c>UiHoverTooltip_Cancel</c>
    /// S 004b5a20: 0.2 s, with the easing on).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    /// <summary>
    /// The default popup's layout and the builder that draws its frame: set by the first <see cref="UiBuilder"/> made with a
    /// <c>templates.xml</c> that has <c>tipDefault</c> (the original's popup is one object for the whole game, created from the
    /// template once, <c>TipListenerDefault::CreateInstance</c> S 004c6490). Null before: tips then show their text alone.
    /// </summary>
    public static (UiBuilder Builder, UiTipLayout Layout)? Default { get; set; }

    /// <summary>
    /// The easing of the fades: smootherstep of the linear progress, <c>((6a − 15)a + 10)a³</c>
    /// (<c>nUi::AnimationAlphaFade::Update</c> S 004d2220).
    /// </summary>
    public static float Smootherstep(float a) => ((a * 6f - 15f) * a + 10f) * a * a * a;

    /// <summary>
    /// Where a popup of <paramref name="size"/> stands for the cursor at <paramref name="cursor"/> on a screen of
    /// <paramref name="screen"/> (<c>UiTip_PlacePopupAtCursor</c> S 004b54b0): its corner at the cursor by
    /// <paramref name="align"/> (top left: it lies left of and above the cursor; top right: right and above; bottom right:
    /// right and below; bottom left: left and below), then pushed back onto the screen: by the part left of or above it, less
    /// the part right of or below it, per axis.
    /// </summary>
    public static Vector2 Place(Vector2 cursor, Vector2 size, Vector2 screen, UiTipAlign align)
    {
        var p = cursor;
        if (align is UiTipAlign.TopLeft or UiTipAlign.TopRight) p.Y -= size.Y;
        if (align is UiTipAlign.TopLeft or UiTipAlign.BottomLeft) p.X -= size.X;
        var d = new Vector2(p.X < 0 ? -p.X : 0, p.Y < 0 ? -p.Y : 0);
        if (p.X > screen.X - size.X) d.X -= p.X - (screen.X - size.X);
        if (p.Y > screen.Y - size.Y) d.Y -= p.Y - (screen.Y - size.Y);
        return p + d;
    }

    /// <summary>
    /// A <c>&lt;tip align&gt;</c> value, case ignored (<c>__stricmp</c>); anything else leaves <see cref="UiTipAlign.TopRight"/>.
    /// </summary>
    public static UiTipAlign Align(string? value) => value?.ToLowerInvariant() switch
    {
        "topleft" => UiTipAlign.TopLeft,
        "bottomleft" => UiTipAlign.BottomLeft,
        "bottomright" => UiTipAlign.BottomRight,
        _ => UiTipAlign.TopRight,
    };

    /// <summary>
    /// The meta key under which a built widget keeps its tip's alignment (<see cref="UiTipAlign"/> as an int).
    /// </summary>
    public const string AlignMeta = "ui_tip_align";
}

/// <summary>
/// The default tip popup (<c>nUi::TipListenerDefault</c>; <c>CreatePopup</c> S 004c5e30): the template's frame sized to the
/// text, the text centred on it. The text wraps at 200 px; the frame is the larger of <c>minsize</c> and the text plus twice
/// <c>border</c>; the text block stands centred on the frame, moved by its offset (−3, −3). Without a template it is the text
/// alone in the tip font (<c>Subline_Garamond</c>).
/// </summary>
public partial class UiTipPopup : Control
{
    Control? frame;
    Label label = null!;
    Tween? fade;

    public UiTipPopup()
    {
        Name = "Tip";
        MouseFilter = MouseFilterEnum.Ignore;
        label = new Label { Name = "Text", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
        var layout = UiTips.Default;
        UiFonts.StyleLayout(label, layout?.Layout.Font ?? UiElement.LabelFont);
        if (layout is { } d)
        {
            frame = new Control { Name = "Frame", MouseFilter = MouseFilterEnum.Ignore };
            frame.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(frame);
            d.Builder.Shape(frame, d.Layout.Picture.Child("shape"), d.Layout.Picture);
        }
        AddChild(label);
    }

    /// <summary>
    /// The text shown.
    /// </summary>
    public string Text => label.Text;

    /// <summary>
    /// Sets the text (already localised) and sizes the popup to it.
    /// </summary>
    public void SetText(string text)
    {
        label.Text = text;
        if (IsInsideTree()) Layout();
    }

    public override void _EnterTree() => Layout();

    // CreatePopup S 004c5e30: the text measured in a block 200 px wide, the frame from it, the text centred with its offset
    void Layout()
    {
        var font = label.GetThemeFont("font");
        int size = label.GetThemeFontSize("font_size");
        Vector2 text = font is null ? label.GetMinimumSize()
            : font.GetMultilineStringSize(label.Text, HorizontalAlignment.Left, UiTipLayout.WrapWidth, size);
        text = new Vector2(MathF.Ceiling(text.X), MathF.Ceiling(text.Y));
        // the label wraps at the measured width, which holds every line of the 200 px block
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var layout = UiTips.Default?.Layout;
        var box = layout?.SizeFor(text) ?? text;
        CustomMinimumSize = box;
        Size = box;
        // the text block: the text's size plus one pixel, centred on the frame and moved by its offset (S 004c5e30)
        var block = text + Vector2.One;
        label.Size = block;
        label.CustomMinimumSize = new Vector2(block.X, 0);
        label.Position = ((box - block) / 2 + (layout?.TextOffset ?? Vector2.Zero)).Floor();
    }

    /// <summary>
    /// Fades the popup in over <see cref="UiTips.FadeSeconds"/> from its current alpha when a fade was running, else from 0
    /// (<c>nUi_FadeInObject</c> S 004c3d50), and shows it.
    /// </summary>
    public void FadeIn()
    {
        bool running = fade is { } f && f.IsValid() && f.IsRunning();
        float from = running ? Modulate.A : 0f;
        fade?.Kill();
        Visible = true;
        Fade(from, 1f, hideAtEnd: false);
    }

    /// <summary>
    /// Fades the popup out over <see cref="UiTips.FadeSeconds"/> from its current alpha, then hides it
    /// (<c>nUi_FadeOutObject</c> S 004c3c30); nothing when it is hidden.
    /// </summary>
    public void FadeOut()
    {
        if (!Visible) return;
        fade?.Kill();
        Fade(Modulate.A, 0f, hideAtEnd: true);
    }

    void Fade(float from, float to, bool hideAtEnd)
    {
        Modulate = new Color(1, 1, 1, from);
        if (!IsInsideTree())
        {
            Modulate = new Color(1, 1, 1, to);
            if (hideAtEnd) Visible = false;
            return;
        }
        var t = fade = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        t.TweenMethod(Callable.From<float>(a => Modulate = new Color(1, 1, 1, from + (to - from) * UiTips.Smootherstep(a))), 0f, 1f, UiTips.FadeSeconds);
        if (hideAtEnd) t.TweenCallback(Callable.From(() => Visible = false));
    }
}

/// <summary>
/// A widget's tip as Godot shows it (<see cref="Control._MakeCustomTooltip"/>), drawn as the original's default popup
/// (<see cref="UiTipWindow"/>).
/// </summary>
public sealed partial class UiWidgetTip : UiTipPopup
{
    readonly UiTipAlign align;

    public UiWidgetTip() { }

    /// <param name="text">the tip's text (localised by Godot's translation when it is a key)</param>
    /// <param name="align">the corner of the cursor it stands in</param>
    public UiWidgetTip(string text, UiTipAlign align)
    {
        this.align = align;
        SetText(TranslationServer.Translate(text));
    }

    public override void _Ready()
    {
        UiTipWindow.Attach(this);
        GD.Print($"core.game.tip: widget tip \"{Text}\" ({Size})");
        FadeIn();
        UiTipWindow.Follow(this, align);
    }

    // [TODO] S 004b5a20 / S 004b5a70: the tip's fade-out (0.2 s) on leaving the widget or a mouse button is not drawn: Godot frees
    // its tooltip window at once
    public override void _Process(double delta) => UiTipWindow.Follow(this, align);
}

/// <summary>
/// The window Godot shows a widget's custom tooltip in, made the original's popup (<c>nUi::Tip</c>, ingame-ui.md §3.2.2): the
/// tooltip panel draws nothing (its <c>panel</c> style is emptied: the content draws the template's own frame), and the window
/// follows the cursor in the tip's corner (<see cref="UiTipAlign"/>), as <c>Tip::Update</c> S 004b5a70 places the popup every
/// frame (<c>UiTip_PlacePopupAtCursor</c> S 004b54b0). The hover time is Godot's <c>gui/timers/tooltip_delay_sec</c>; the
/// fade-out is not drawn (Godot frees the panel at once).
/// </summary>
public static class UiTipWindow
{
    /// <summary>
    /// Empties the style of the tooltip panel that holds <paramref name="content"/> (call it when the content is ready).
    /// </summary>
    public static void Attach(Control content)
    {
        if (content.GetParent() is PopupPanel panel) panel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
    }

    /// <summary>
    /// Puts the tooltip window that holds <paramref name="content"/> at the cursor of its widget's viewport (the panel is a
    /// child of the widget).
    /// </summary>
    public static void Follow(Control content, UiTipAlign align)
    {
        if (content.GetParent() is not Window window || window.GetParent() is not Control owner || !owner.IsInsideTree()) return;
        var viewport = owner.GetViewport();
        var at = UiTips.Place(viewport.GetMousePosition(), content.Size, viewport.GetVisibleRect().Size, align);
        window.Position = new Vector2I((int)at.X, (int)at.Y);
    }
}

/// <summary>
/// A picture button of the remake's own panels whose tip is the original's default popup (<see cref="UiBuilder.TipFor"/>), as
/// every widget of the layouts has it.
/// </summary>
public partial class UiTipButton : TextureButton
{
    public override GodotObject _MakeCustomTooltip(string forText) => UiBuilder.TipFor(this, forText);
}
