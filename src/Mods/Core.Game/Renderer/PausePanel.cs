using System.Globalization;
using System.Xml.Linq;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;
using Core.Game.Rendering.Panels;

namespace Core.Game.Rendering;

/// <summary>
/// <c>core.game.pausepanel</c>: the original's pause panel (the <c>pause</c> element of <c>menuingame.xml</c>, game screen
/// +0xae10; ingame-ui.md §3.4), over the game screen while the game is paused. The pause emits it; it fades in over
/// 1.0 s, and fades out over 1.0 s and closes when the pause ends (<c>nMenu::Game::SetPaused</c> S 005ea9b0). It takes no
/// input, so the interface below stays usable.
/// </summary>
[Overlay("core.game.pausepanel")]
public sealed class PausePanelOverlay : Overlay
{
    /// <summary>
    /// The layout the panel is read from.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuingame.xml";

    readonly CurrentMatch match;
    readonly ModContext ctx;
    PausePanelView? view;

    public PausePanelOverlay(CurrentMatch match, ModContext ctx)
    {
        this.match = match;
        this.ctx = ctx;
    }

    public override object? Open(Intent intent)
    {
        var layout = ctx.Documents?.Get(LayoutFile) is { } doc ? PausePanelLayout.Read(doc) : null;
        if (layout is null) GD.PrintErr($"core.game.pausepanel: {LayoutFile} has no <pause> panel; it is drawn without its pictures");
        view = new PausePanelView(layout ?? PausePanelLayout.Empty, Texture);
        match.PauseChanged += OnPauseChanged;
        // a pause that ended before the panel opened still shows it once, fading out (the original fades out from 1)
        if (match.Paused) view.FadeIn();
        else view.FadeOut(Close);
        return view;
    }

    public override void Reopen(Intent intent)
    {
        if (match.Paused) view?.FadeIn();
    }

    void OnPauseChanged(bool paused)
    {
        if (!paused) view?.FadeOut(Close);
    }

    public override void Closed()
    {
        match.PauseChanged -= OnPauseChanged;
        view = null;
    }

    Texture2D? Texture(string path)
    {
        try { return ctx.Assets?.Load<Texture2D>(path, AssetKinds.Texture); }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"core.game.pausepanel: {e.Message}");
            return null;
        }
    }
}

/// <summary>
/// What the pause panel takes from <c>menuingame.xml</c> (ingame-ui.md §3.1): the panel's picture (a texture region drawn
/// over the whole screen, <c>anchor="center"</c> giving the parent's size), the <c>bar</c> picture (a region stretched to
/// its <c>size</c>, centred) and its <c>text</c> label (content, font, colour, centred on the bar). The shipped file draws a
/// black region at half alpha over the screen, a 2048 × 43 band of a 6-pixel-wide strip of <c>ui_ingame3</c>, and
/// <c>!Pause</c> in <c>Head_Garamond</c>, red.
/// </summary>
public sealed record PausePanelLayout(string? DimTexture, Rect2 DimRegion, string? BarTexture, Rect2 BarRegion, string[] BarSize,
                                      string Text, GaramondRole Font, Color TextColor)
{
    public static PausePanelLayout Empty { get; } = new(null, default, null, default, new[] { "0", "0" }, "", GaramondRole.Head, Colors.White);

    /// <summary>
    /// The panel of a layout document, or null when it has no <c>pause</c> element.
    /// </summary>
    public static PausePanelLayout? Read(XDocument doc)
    {
        var pause = doc.Root?.Element("pause");
        if (pause is null) return null;
        var bar = pause.Element("bar");
        var text = bar?.Element("text")?.Element("text");
        var (dimTexture, dimRegion) = Shape(pause.Element("shape"));
        var (barTexture, barRegion) = Shape(bar?.Element("shape"));
        var size = ((string?)bar?.Element("deployment")?.Attribute("size"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var font = (string?)text?.Attribute("font") is { } f && Enum.TryParse<GaramondRole>(f.Split('_')[0], ignoreCase: true, out var role) ? role : GaramondRole.Head;
        return new PausePanelLayout(dimTexture, dimRegion, barTexture, barRegion, size is { Length: 2 } ? size : new[] { "0", "0" },
                                    (string?)text?.Attribute("content") ?? "", font, Colour((string?)text?.Attribute("color")));
    }

    static (string? Texture, Rect2 Region) Shape(XElement? shape)
    {
        if (shape is null) return (null, default);
        var m = Numbers((string?)shape.Attribute("mapping"));
        var texture = (string?)shape.Attribute("texture");
        // a layout's texture is looked up in [data]\gfx\ (ingame-ui.md §3.1.6)
        return (texture is null ? null : $"game/gfx/{texture}.dds", m.Length == 4 ? new Rect2(m[0], m[1], m[2], m[3]) : default);
    }

    static Color Colour(string? text)
    {
        var c = Numbers(text);
        return c.Length == 4 ? new Color(c[0], c[1], c[2], c[3]) : Colors.White;
    }

    static float[] Numbers(string? text) =>
        (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN)
            .Where(v => !float.IsNaN(v)).ToArray();

    /// <summary>
    /// A deployment token on a screen axis (ingame-ui.md §3.1.5): <c>N%</c> a fraction of the axis, <c>Npx</c> or a bare
    /// number pixels (the original's are real pixels: it has no virtual resolution).
    /// </summary>
    public static float Measure(string token, float axis)
    {
        if (token.EndsWith('%') && float.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p / 100f * axis;
        var t = token.EndsWith("px", StringComparison.Ordinal) ? token[..^2] : token;
        return float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
}

/// <summary>
/// The pause panel's view, after the original's animations (ingame-ui.md §3.2.3, read in the binary):
/// <list type="bullet">
/// <item><description>fade in over 1.0 s from alpha 0, fade out over 1.0 s from alpha 1, then hidden: the fade's alpha is
/// smootherstep of the linear one, <c>((6a − 15)a + 10)a³</c> (<c>nUi::AnimationAlphaFade::Update</c> S 004d2220; the pause sets
/// both with the easing on and clears the running fade first, so a fade always starts from 0 or 1, S 005ea9b0);</description></item>
/// <item><description>the text pulses: alpha = 0.7 + 0.3 × (0.5 + 0.5 sin(2π t)), one pulse a second (<c>AnimationAlphaPulse</c>,
/// min 0.7, max 1.0, rate 1.0, attached by <c>nMenu::Game::LoadFromXml</c> S 005ecaf0; update S 0076353f).</description></item>
/// </list>
/// The fade sets the opacity of the panel and all its widgets (<c>AnimationAlphaFade::Update</c> S 004d2220 →
/// <c>Object::SetOpacity</c> S 004a0630, recursive, offset +0x140). The pulse does not touch the opacity: it calls the label's
/// <c>SetAlpha</c> (vtbl +0x40, <c>Label::SetAlpha</c> S 004b1d90), which writes the alpha of the label's text colour, and
/// <c>Text::Draw</c> S 004b43c0 draws with the owner's opacity × that alpha. So the text fades in and out with the dim and the
/// band, pulsing on top: text alpha = fade × pulse. The pulse survives the pause's <c>ClearAnimations</c> (S 004a23a0 clears
/// only the panel's own animations, not its children's). The band is as wide as <see cref="InterfaceSettings.PauseBar"/>
/// says: the whole screen (default) or the layout's size. Its tweens ignore the time scale and run while the tree is paused:
/// the original's interface runs on wall time.
/// </summary>
public sealed partial class PausePanelView : Control
{
    /// <summary>
    /// The fades' length (S 005ea9b0 passes 1.0).
    /// </summary>
    public static double FadeSeconds => 1.0;

    /// <summary>
    /// The pulse: lowest and highest alpha, pulses per second (S 005ecaf0).
    /// </summary>
    public static (float Min, float Max, float Rate) Pulse => (0.7f, 1.0f, 1.0f);

    readonly PausePanelLayout layout = PausePanelLayout.Empty;
    readonly TextureRect dim = new() { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };
    readonly TextureRect bar = new() { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label text = new() { MouseFilter = MouseFilterEnum.Ignore };
    Action? placeText;
    Tween? fade, pulse;
    float fadeAlpha, pulseAlpha = 1f;

    public PausePanelView() { }

    public PausePanelView(PausePanelLayout layout, Func<string, Texture2D?> texture)
    {
        this.layout = layout;
        dim.Texture = Region(layout.DimTexture, layout.DimRegion, texture);
        bar.Texture = Region(layout.BarTexture, layout.BarRegion, texture);
        UiFonts.Style(text, layout.Font);
        text.Text = layout.Text;
        text.SelfModulate = layout.TextColor;
        Name = "PausePanel";
        MouseFilter = MouseFilterEnum.Ignore;
        PanelAlpha = 0;
    }

    static AtlasTexture? Region(string? path, Rect2 region, Func<string, Texture2D?> texture) =>
        path is not null && texture(path) is { } atlas ? new AtlasTexture { Atlas = atlas, Region = region, FilterClip = true } : null;

    /// <summary>
    /// The fade's alpha: the opacity of the dim, the band and the text.
    /// </summary>
    public float PanelAlpha
    {
        get => fadeAlpha;
        set
        {
            fadeAlpha = value;
            dim.Modulate = new Color(1, 1, 1, value);
            bar.Modulate = new Color(1, 1, 1, value);
            ApplyTextAlpha();
        }
    }

    /// <summary>
    /// The text's alpha: the fade × the pulse (<c>Text::Draw</c> S 004b43c0).
    /// </summary>
    public float TextAlpha => text.Modulate.A;

    /// <summary>
    /// The band's size on a screen of <paramref name="screen"/> pixels: the layout's (<c>pause/bar</c> deployment
    /// <c>size</c>), its width the screen's for <see cref="PauseBar.FullWidth"/>.
    /// </summary>
    public static Vector2 BarSize(string[] layoutSize, Vector2 screen, PauseBar mode) =>
        new(mode == PauseBar.FullWidth ? screen.X : PausePanelLayout.Measure(layoutSize[0], screen.X), PausePanelLayout.Measure(layoutSize[1], screen.Y));

    void ApplyTextAlpha() => text.Modulate = new Color(1, 1, 1, fadeAlpha * pulseAlpha);

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        AddChild(bar);
        AddChild(text);
        // the label pause/bar/text (centred on the band, no size) draws its text centred both ways on its place
        // (Text::Draw S 004b43c0): the band's centre
        placeText = UiBuilder.Anchor(text, screen => TextPlacement.Point(bar.Position + bar.Size * 0.5f, Vector2.Zero, screen), "center");
        Resized += Place;
        Place();
        pulse = Timed(CreateTween()).SetLoops();
        pulse.TweenMethod(Callable.From<float>(SetPulse), 0f, 1f, 1.0 / Pulse.Rate);
    }

    public override void _EnterTree() => InterfaceSettings.Current.Changed += Place;

    public override void _ExitTree() => InterfaceSettings.Current.Changed -= Place;

    void Place()
    {
        var size = BarSize(layout.BarSize, Size, InterfaceSettings.Current.PauseBar);
        bar.Size = size;
        bar.Position = (Size - size) * 0.5f;
        placeText?.Invoke();
    }

    void SetPulse(float phase)
    {
        pulseAlpha = PulseAlpha(phase);
        ApplyTextAlpha();
    }

    /// <summary>
    /// The pulse's alpha at <paramref name="phase"/> (0..1 a pulse): min + (max − min)(0.5 + 0.5 sin 2π phase).
    /// </summary>
    public static float PulseAlpha(float phase)
    {
        var (min, max, _) = Pulse;
        return min + (max - min) * (0.5f + 0.5f * MathF.Sin(2 * MathF.PI * phase));
    }

    static Tween Timed(Tween t) => t.SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);

    static float Smootherstep(float a) => ((a * 6f - 15f) * a + 10f) * a * a * a;

    /// <summary>
    /// Shows the panel and fades it in from 0.
    /// </summary>
    public void FadeIn()
    {
        fade?.Kill();
        Visible = true;
        PanelAlpha = 0;
        if (!IsInsideTree())
        {
            Ready += FadeIn;
            return;
        }
        Ready -= FadeIn;
        fade = Timed(CreateTween());
        fade.TweenMethod(Callable.From<float>(a => PanelAlpha = Smootherstep(a)), 0f, 1f, FadeSeconds);
    }

    /// <summary>
    /// Fades the panel out from 1, then hides it and calls <c>done</c>.
    /// </summary>
    public void FadeOut(Action done)
    {
        fade?.Kill();
        PanelAlpha = 1;
        if (!IsInsideTree())
        {
            Ready += () => FadeOut(done);
            return;
        }
        fade = Timed(CreateTween());
        fade.TweenMethod(Callable.From<float>(a => PanelAlpha = Smootherstep(1 - a)), 0f, 1f, FadeSeconds);
        fade.Finished += () =>
        {
            Visible = false;
            done();
        };
    }
}
