using System.Xml.Linq;
using Godot;
using Sadk.Engine;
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
    /// The text block's place and size on the frame for a text of <paramref name="text"/> pixels (S 004c5e30): the text's size
    /// plus one pixel, centred on the frame (<see cref="SizeFor"/>) and moved by <see cref="TextOffset"/>, on whole pixels.
    /// </summary>
    public Rect2 TextRect(Vector2 text)
    {
        var block = text + Vector2.One;
        return new Rect2(((SizeFor(text) - block) / 2 + TextOffset).Floor(), block);
    }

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
/// where it stands, the layout and pictures every default popup is built with, and the open registry of the rich popups
/// (<c>TooltipCache</c>).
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
    /// The kind of the default popup (<c>nUi::TipListenerDefault</c>, template <c>tipDefault</c>).
    /// </summary>
    public const string DefaultKind = UiTipLayout.Template;

    /// <summary>
    /// The default popup's layout and the builder that draws its frame: set by the first <see cref="UiBuilder"/> made with a
    /// <c>templates.xml</c> that has <c>tipDefault</c> (the original's popup is one object for the whole game, created from the
    /// template once, <c>TipListenerDefault::CreateInstance</c> S 004c6490). Null before: tips then show their text alone.
    /// </summary>
    public static (UiBuilder Builder, UiTipLayout Layout)? Default { get; set; }

    /// <summary>
    /// The easing of the fades, <c>((6a − 15)a + 10)a³</c> (<c>nUi::AnimationAlphaFade::Update</c> S 004d2220, 004d223e-004d2277,
    /// constants 6.0 @007e2ab0, 15.0 @007e2aa8, 10.0 @007e2508), applied to the interpolated alpha
    /// <c>from + (to − from) · t</c>, not to the progress t; the two agree only for full fades between 0 and 1.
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

    /// <summary>
    /// A widget's tip alignment (<see cref="AlignMeta"/>; top right without one).
    /// </summary>
    public static UiTipAlign AlignOf(Control owner) =>
        owner.HasMeta(AlignMeta) ? (UiTipAlign)owner.GetMeta(AlignMeta).AsInt32() : UiTipAlign.TopRight;

    // the rich popups by kind (TooltipCache_GetOrCreate S 0062bfd0 over Tooltip::CreateByKind S 0062bc70), and each widget's
    // provider and data (nUi::Tip +0x50 and +0x40)
    static readonly Sadk.Engine.Mods.NamedRegistry<Func<Control, object?, Control?>> providers = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, ProviderUse> uses = new();

    sealed class ProviderUse(string kind, object? data)
    {
        public readonly string Kind = kind;
        public readonly object? Data = data;
    }

    /// <summary>
    /// Registers (or replaces) the popup maker of a rich tip kind: given the widget and its data, the filled popup, or null when
    /// there is nothing to show (the original's <c>ShowFor</c> returning 0, e.g. the soldier tip of a settler that is gone).
    /// The base game registers the original's kinds by their template names (<c>tipBuilding</c>, <c>tipSacrifice</c>,
    /// <c>tipGood</c>, <c>tipSoldier</c>, <c>tipInfoboxBuilding</c>; <c>Tooltip::Open</c> S 006464c0); a mod adds its own kinds
    /// or replaces these and hands the registration to its context (<c>ctx.Own</c>). Disposing the result takes the maker
    /// away: the one it replaced is back, and a kind without any shows its widgets' text in the default popup.
    /// </summary>
    [ModApi]
    public static IDisposable RegisterProvider(string kind, Func<Control, object?, Control?> make) => providers.Register(kind, make);

    /// <summary>
    /// Whether a rich tip kind is registered.
    /// </summary>
    public static bool HasProvider(string kind) => providers.Contains(kind);

    /// <summary>
    /// Gives a widget a rich tip (<c>Tip::SetProvider</c> S 004b5960 with the shared popup of the kind, and the data at
    /// <c>Tip +0x40</c>). A shown tip of the widget closes when the kind changes (<see cref="UiTipHost"/>); new data alone
    /// changes nothing shown.
    /// </summary>
    public static void SetProvider(Control owner, string kind, object? data)
    {
        bool changed = !uses.TryGetValue(owner, out var old) || old.Kind != kind;
        uses.AddOrUpdate(owner, new ProviderUse(kind, data));
        if (changed) UiTipHost.ProviderChanged(owner);
    }

    /// <summary>
    /// Takes the rich tip from a widget (the default provider again, <c>Tip::SetProvider</c>): it shows its text in the default
    /// popup; a shown rich tip closes.
    /// </summary>
    public static void ClearProvider(Control owner)
    {
        if (uses.Remove(owner)) UiTipHost.ProviderChanged(owner);
    }

    /// <summary>
    /// The rich tip kind and data a widget has, or null.
    /// </summary>
    public static (string Kind, object? Data)? ProviderOf(Control owner) => uses.TryGetValue(owner, out var u) ? (u.Kind, u.Data) : null;

    /// <summary>
    /// The popup of a widget's rich tip; null when it has none, its kind is not registered or the provider shows nothing.
    /// </summary>
    public static Control? MakeRich(Control owner) =>
        uses.TryGetValue(owner, out var u) && providers.TryGet(u.Kind, out var make) ? make(owner, u.Data) : null;

    /// <summary>
    /// Makes a popup of a kind directly (the world tooltip's soldier tip); null as <see cref="MakeRich"/>.
    /// </summary>
    public static Control? Make(string kind, Control owner, object? data) => providers.TryGet(kind, out var make) ? make(owner, data) : null;

    // the fade of each popup (nUi::Object +0x134 ownedAnimations: one alpha fade at a time)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Tween> fades = new();

    /// <summary>
    /// <c>nUi::Object::ClearAnimations</c> S 004a23a0: the running fade stops where it is.
    /// </summary>
    public static void ClearAnimations(Control c)
    {
        if (fades.TryGetValue(c, out var t))
        {
            if (t.IsValid()) t.Kill();
            fades.Remove(c);
        }
    }

    /// <summary>
    /// <c>nUi_FadeInObject</c> S 004c3d50: shows the control and fades it to opaque over <paramref name="seconds"/> (the callers'
    /// duration; <see cref="FadeSeconds"/> by default), from its current alpha when a fade still runs, else from 0;
    /// <paramref name="eased"/> is the smootherstep.
    /// </summary>
    public static void FadeIn(Control c, bool eased = true, float seconds = FadeSeconds)
    {
        bool running = fades.TryGetValue(c, out var t) && t.IsValid() && t.IsRunning();
        float from = running ? c.Modulate.A : 0f;
        ClearAnimations(c);
        c.Visible = true;
        Fade(c, from, 1f, eased, hideAtEnd: false, seconds: seconds);
    }

    /// <summary>
    /// <c>nUi_FadeOutObject</c> S 004c3c30: fades a shown control from its alpha (1, or where a running fade stands) to 0 over
    /// <paramref name="seconds"/> (<see cref="FadeSeconds"/> by default), then hides it and calls <paramref name="done"/>; nothing
    /// when it is hidden.
    /// </summary>
    public static void FadeOut(Control c, bool eased = true, Action? done = null, float seconds = FadeSeconds)
    {
        if (!c.Visible) return;
        bool running = fades.TryGetValue(c, out var t) && t.IsValid() && t.IsRunning();
        float from = running ? c.Modulate.A : 1f;
        ClearAnimations(c);
        Fade(c, from, 0f, eased, hideAtEnd: true, done, seconds);
    }

    /// <summary>
    /// The alpha of a fade at progress <paramref name="t"/> (<c>nUi::AnimationAlphaFade::Update</c> S 004d2220): the lerp, stored
    /// as a float, then <see cref="Smootherstep"/> of it when <paramref name="eased"/> (easing <c>+0x30</c> == 1).
    /// </summary>
    public static float FadeAlpha(float from, float to, float t, bool eased)
    {
        float alpha = (float)(((double)to - from) * t + from);
        return eased ? Smootherstep(alpha) : alpha;
    }

    static void Fade(Control c, float from, float to, bool eased, bool hideAtEnd, Action? done = null, float seconds = FadeSeconds)
    {
        c.Modulate = new Color(c.Modulate, from);
        if (!c.IsInsideTree())
        {
            c.Modulate = new Color(c.Modulate, to);
            if (hideAtEnd) c.Visible = false;
            done?.Invoke();
            return;
        }
        var t = c.CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        fades.AddOrUpdate(c, t);
        t.TweenMethod(Callable.From<float>(a => c.Modulate = new Color(c.Modulate, FadeAlpha(from, to, a, eased))), 0f, 1f, seconds);
        t.TweenCallback(Callable.From(() =>
        {
            if (hideAtEnd) c.Visible = false;
            done?.Invoke();
        }));
    }
}

/// <summary>
/// A widget whose tip the remake's tip host shows (<see cref="UiTipHost"/>, the original's <c>nUi::Tip</c> of every widget):
/// its text (<see cref="Control.TooltipText"/>, a text key) or its rich tip (<see cref="UiTips.SetProvider"/>). Such a widget
/// keeps Godot's own tooltip off (its <c>_GetTooltip</c> gives nothing).
/// </summary>
public interface IUiTipOwner
{
    /// <summary>
    /// The popup for the tip (the provider's <c>vtbl[0]</c>): the rich tip when the widget has one, else its text in the default
    /// popup; null when there is nothing to show.
    /// </summary>
    Control? MakeTip();
}

/// <summary>
/// A popup that a tip shows, named by its kind: the original keeps one popup object per kind (the default popup,
/// <c>TipListenerDefault::CreateInstance</c> S 004c6490, and one per rich kind, <c>TooltipCache_GetOrCreate</c> S 0062bfd0), so a
/// popup of a kind that opens ends the one of the same kind still fading out.
/// </summary>
public interface IUiTipPopup
{
    /// <summary>
    /// The popup's kind (its template's name).
    /// </summary>
    string Kind { get; }
}

/// <summary>
/// One widget tip's state machine ([known] <c>Tip::Update</c> S 004b5a70: 0.07f strict, the eased 0.2 s fade, placed while the
/// state is not 0, a button or a move off the owner closes; <c>Tip::SetProvider</c> S 004b5960, <c>UiHoverTooltip_Cancel</c>
/// S 004b5a20, <c>UiTip_PlacePopupAtCursor</c> S 004b54b0; ingame-ui.md §3.2.2): the hover time grows
/// with the frame time while the owner is hovered and the cursor still, and falls to 0 otherwise; above
/// <see cref="UiTips.HoverSeconds"/>, while it is not shown and no mouse button is held, the popup is made and opens; while shown it
/// follows the cursor; any mouse button held closes it, and so does the cursor moving while the owner is not hovered. A
/// mouse button released over the still owner opens it again (the hover time stays). <see cref="Cancel"/> is
/// <c>UiHoverTooltip_Cancel</c> S 004b5a20. A tip without text and data does nothing; <c>&lt;tip hidden="true"&gt;</c> (state 3) is
/// a widget without a tip (<see cref="UiElement.Tip"/>).
/// </summary>
public sealed class UiTipState
{
    /// <summary>
    /// The hover time (<c>Tip +0x30</c>).
    /// </summary>
    public float HoverTime { get; private set; }

    /// <summary>
    /// The popup is shown (state 1).
    /// </summary>
    public bool Shown { get; private set; }

    /// <summary>
    /// One frame of <c>Tip::Update</c>: <paramref name="active"/> is a tip with text or data, <paramref name="moved"/> the cursor's
    /// move this frame (<c>Cursor::GetMoveDelta</c>), <paramref name="buttonDown"/> any of the three mouse buttons held
    /// (<c>Ui_IsAnyMouseButtonDown</c> S 004b5450). <paramref name="open"/> makes, places and fades in the popup (false: the
    /// provider gave none); <paramref name="place"/> puts it at the cursor; <paramref name="close"/> fades it out.
    /// </summary>
    public void Update(bool active, bool hovered, bool moved, bool buttonDown, float dt, Func<bool> open, Action place, Action close)
    {
        if (!active) return;
        HoverTime = !hovered || moved ? 0f : HoverTime + dt;
        if (HoverTime > UiTips.HoverSeconds && !Shown && !buttonDown && open()) Shown = true;
        if (Shown) place();
        if (Shown && buttonDown)
        {
            close();
            Shown = false;
        }
        if (Shown && moved && !hovered)
        {
            close();
            Shown = false;
        }
    }

    /// <summary>
    /// The popup closed without the hover time (<c>Tip::SetProvider</c> S 004b5960 with another provider).
    /// </summary>
    public void Release(Action close)
    {
        if (!Shown) return;
        close();
        Shown = false;
    }

    /// <summary>
    /// <c>Tip::HidePopup</c> S 004b5910 (the owner left the tree): only a shown popup (state 1) is released and hidden at once
    /// (its fade-out started and cut by the immediate hide, vtbl+0x28 at 004b595b); the hover time stays.
    /// </summary>
    public void Detach(Action hideNow)
    {
        if (!Shown) return;
        hideNow();
        Shown = false;
    }

    /// <summary>
    /// <c>UiHoverTooltip_Cancel</c> S 004b5a20 (the widgets' mouse-leave): the hover time 0, a shown popup closed.
    /// </summary>
    public void Cancel(Action close)
    {
        HoverTime = 0f;
        if (!Shown) return;
        close();
        Shown = false;
    }
}

/// <summary>
/// The widgets' tips (<c>nUi::Tip</c>, ingame-ui.md §3.2.2) in place of Godot's tooltips: each frame the hovered widget (the
/// topmost one under the cursor that can receive the focus, <c>Object::UpdateMouseOver</c> S 004a1b00), when it has a tip
/// (<see cref="IUiTipOwner"/>), runs <see cref="UiTipState"/>; the popup stands in the corner of the cursor its
/// <c>&lt;tip align&gt;</c> names and fades in and out over 0.2 s with the easing. The cursor leaving the widget or the widget
/// getting another provider closes the shown popup with its fade (<c>UiHoverTooltip_Cancel</c> S 004b5a20, <c>Tip::SetProvider</c>
/// S 004b5960); the widget leaving the tree hides it at once (<c>Tip::HidePopup</c> S 004b5910). One popup of a kind at a time
/// (<see cref="IUiTipPopup"/>). One host per window, made by the first <see cref="UiBuilder"/> (<see cref="Ensure"/>).
/// </summary>
public sealed partial class UiTipHost : CanvasLayer
{
    /// <summary>
    /// The host's name under the root window.
    /// </summary>
    public const string NodeName = "UiTipHost";

    static UiTipHost? current;
    static bool pending;
    readonly Control root = new() { Name = "Tips", MouseFilter = Control.MouseFilterEnum.Ignore };
    readonly Dictionary<string, Control> live = new(StringComparer.Ordinal);
    readonly UiTipState state = new();
    Control? owner, popup;
    UiTipAlign align;
    Vector2 lastMouse = new(float.NaN, float.NaN);

    public UiTipHost()
    {
        Name = NodeName;
        Layer = 120;
        ProcessMode = ProcessModeEnum.Always;
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
    }

    /// <summary>
    /// The widget whose tip is followed (the one under the cursor), null when none.
    /// </summary>
    public Control? TipOwner => owner;

    /// <summary>
    /// The popup shown, null when none.
    /// </summary>
    public Control? Popup => state.Shown ? popup : null;

    /// <summary>
    /// The host of the running game, null before it is in the tree.
    /// </summary>
    public static UiTipHost? Current => current is not null && IsInstanceValid(current) ? current : null;

    /// <summary>
    /// Puts a host under the root window when there is none (deferred: it may be called while the tree is busy).
    /// </summary>
    public static void Ensure()
    {
        if (Current is not null || pending || Engine.GetMainLoop() is not SceneTree tree) return;
        pending = true;
        var host = new UiTipHost();
        tree.Root.CallDeferred(Node.MethodName.AddChild, host);
    }

    public override void _EnterTree()
    {
        current = this;
        pending = false;
    }

    public override void _ExitTree()
    {
        if (current == this) current = null;
    }

    // Tip::SetProvider S 004b5960: a shown popup closes (the hover time stays, so a still cursor opens the new one at once)
    internal static void ProviderChanged(Control owner)
    {
        if (Current is { } h && h.owner == owner) h.state.Release(h.Close);
    }

    public override void _Process(double delta)
    {
        var viewport = GetViewport();
        var mouse = viewport.GetMousePosition();
        bool moved = mouse != lastMouse;
        lastMouse = mouse;
        bool down = Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right)
            || Input.IsMouseButtonPressed(MouseButton.Middle);
        var hovered = OwnerAt(viewport.GuiGetHoveredControl());
        if (owner is not null && (!IsInstanceValid(owner) || !owner.IsVisibleInTree()))
        {
            // Tip::HidePopup S 004b5910: the owner detached; the popup hidden at once, the hover time kept
            state.Detach(HideNow);
            owner = null;
        }
        if (hovered != owner)
        {
            if (owner is not null) state.Cancel(Close);
            owner = hovered;
        }
        if (owner is null) return;
        state.Update(Active(owner), true, moved, down, (float)delta, Open, () => Place(mouse), Close);
    }

    // the hovered widget (Object::UpdateMouseOver S 004a1b00): exactly one, the topmost hit widget that can receive the focus
    // (Focus +0x18 canReceiveFocus, default true, Focus::ctor S 004c1c30); its tip shows if it has one (Tip::Update S 004b5a70),
    // and no ancestor's. From Godot's hovered control up: controls that are no widget (a label, a shape) and widgets whose
    // layout turns the focus off are passed over; the first focusable widget decides
    // [inferred: Godot's hit test skips widgets the builder lets the mouse pass (MouseFilter Ignore), which the original hits]
    static Control? OwnerAt(Control? c)
    {
        while (c is not null)
        {
            bool widget = c is IUiTipOwner || c.HasMeta(UiBuilder.LayoutMeta);
            if (widget && UiBuilder.CanReceiveFocus(c)) return c is IUiTipOwner && Active(c) ? c : null;
            if (!widget && c.MouseFilter == Control.MouseFilterEnum.Stop || c.TopLevel) return null;
            c = c.GetParentControl();
        }
        return null;
    }

    static bool Active(Control c) => c.TooltipText.Length > 0 || UiTips.ProviderOf(c) is not null;

    bool Open()
    {
        if (owner is not IUiTipOwner o || o.MakeTip() is not { } made) return false;
        string kind = made is IUiTipPopup p ? p.Kind : UiTips.DefaultKind;
        // the shared popup of the kind is reused: one still fading out ends now
        if (live.TryGetValue(kind, out var old) && IsInstanceValid(old) && old != made) old.QueueFree();
        live[kind] = made;
        popup = made;
        align = UiTips.AlignOf(owner);
        Ignore(made);
        root.AddChild(made);
        Place(lastMouse);
        UiTips.ClearAnimations(made);
        UiTips.FadeIn(made);
        GD.Print($"core.game.tip: {kind} of {owner.Name} \"{owner.TooltipText}\" at {made.Position}, {made.Size}");
        return true;
    }

    void Place(Vector2 mouse)
    {
        if (popup is null || !IsInstanceValid(popup)) return;
        popup.Position = UiTips.Place(mouse, popup.Size, GetViewport().GetVisibleRect().Size, align).Floor();
    }

    // HidePopup's end: the provider's release, the animations cleared, the popup hidden at once
    void HideNow()
    {
        if (popup is not { } p || !IsInstanceValid(p)) return;
        popup = null;
        UiTips.ClearAnimations(p);
        p.Visible = false;
        foreach (var (k, v) in live)
            if (v == p)
            {
                live.Remove(k);
                break;
            }
        p.QueueFree();
    }

    void Close()
    {
        if (popup is not { } p || !IsInstanceValid(p)) return;
        popup = null;
        UiTips.ClearAnimations(p);
        UiTips.FadeOut(p, eased: true, done: () =>
        {
            if (!IsInstanceValid(p)) return;
            foreach (var (k, v) in live)
                if (v == p)
                {
                    live.Remove(k);
                    break;
                }
            p.QueueFree();
        });
    }

    // a popup never takes the mouse (its focus off, canReceiveFocus = false in Tip::Update)
    static void Ignore(Control c)
    {
        c.MouseFilter = Control.MouseFilterEnum.Ignore;
        c.FocusMode = Control.FocusModeEnum.None;
        foreach (var child in c.GetChildren())
            if (child is Control cc) Ignore(cc);
    }
}

/// <summary>
/// The default tip popup (<c>nUi::TipListenerDefault</c>; [known] <c>CreatePopup</c> S 004c5e30: null for an empty description;
/// the text block 200 × 10000 px for the measuring, the frame max(minsize, text + 2 · border) per axis, the block text + 1 px):
/// the template's frame sized to the text, the text centred on it. The text wraps at 200 px; the frame is the larger of <c>minsize</c> and the text plus twice
/// <c>border</c>; the text block stands centred on the frame, moved by its offset (−3, −3). Without a template it is the text
/// alone in the tip font (<c>Subline_Garamond</c>).
/// </summary>
public partial class UiTipPopup : Control, IUiTipPopup
{
    Control? frame;
    Label label = null!;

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
    /// A popup with a text (already localised).
    /// </summary>
    public UiTipPopup(string text) : this() => SetText(text);

    public string Kind => UiTips.DefaultKind;

    /// <summary>
    /// The text shown.
    /// </summary>
    public string Text => label.Text;

    /// <summary>
    /// The text block (its place and size, for the tests and unattended runs).
    /// </summary>
    public Control TextBlock => label;

    /// <summary>
    /// Sets the text (already localised) and sizes the popup to it.
    /// </summary>
    public void SetText(string text)
    {
        label.Text = text;
        if (IsInsideTree()) Layout();
    }

    // laid out once its label is in the tree too (the label's wrapped height follows its width only then)
    public override void _Ready() => Layout();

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
        // the text block: the text's size plus one pixel, centred on the frame and moved by its offset (S 004c5e30). The label
        // is one node for every text the popup shows: its minimum width goes first (a Control never shrinks below it, so a
        // shorter text would keep the longer one's width and stand off centre), then its width alone (the wrapped label's
        // minimum height follows its width), then its height.
        var rect = layout?.TextRect(text) ?? new Rect2(Vector2.Zero, text + Vector2.One);
        label.CustomMinimumSize = new Vector2(rect.Size.X, 0);
        label.Size = new Vector2(rect.Size.X, 0);
        label.Size = rect.Size;
        label.Position = rect.Position;
    }

    /// <summary>
    /// Fades the popup in (<see cref="UiTips.FadeIn"/>, eased).
    /// </summary>
    public void FadeIn() => UiTips.FadeIn(this);

    /// <summary>
    /// Fades the popup out and hides it (<see cref="UiTips.FadeOut"/>, eased); nothing when it is hidden.
    /// </summary>
    public void FadeOut() => UiTips.FadeOut(this);
}

/// <summary>
/// A picture button of the remake's own panels whose tip is the original's (<see cref="UiBuilder.TipFor"/>), as every widget
/// of the layouts has it.
/// </summary>
public partial class UiTipButton : TextureButton, IUiTipOwner
{
    public UiTipButton() => UiTipHost.Ensure();

    public virtual Control? MakeTip() => UiBuilder.TipFor(this, TooltipText);

    public override string _GetTooltip(Vector2 atPosition) => "";
}
