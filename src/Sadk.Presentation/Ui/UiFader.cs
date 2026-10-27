using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The opacity fade of a widget (<c>nUi::AnimationAlphaFade</c>, the one alpha animation a <c>nUi::Object</c> owns at a time,
/// <c>+0x134</c>): every panel and popup opens and closes with it. A fade runs on a Godot <see cref="Tween"/> over the
/// widget's <c>modulate:a</c> in the interface's time, the wall clock's whatever the game speed and also while the game is
/// paused (<c>AlphaFade::Update</c> S 004d2220 advances by the frame's seconds); linear, or with the original's easing
/// (<see cref="Smootherstep"/>). Fading in shows the widget, fading out hides it at the end. One fader per widget
/// (<see cref="Of"/>): a new fade stops the running one where it stands (<c>nUi::Object::ClearAnimations</c> S 004a23a0).
/// </summary>
public sealed class UiFader
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CanvasItem, UiFader> faders = new();

    readonly CanvasItem target;
    Tween? tween;

    UiFader(CanvasItem target) => this.target = target;

    /// <summary>
    /// The fader of <paramref name="target"/>, made on first use.
    /// </summary>
    public static UiFader Of(CanvasItem target) => faders.GetValue(target, t => new UiFader(t));

    /// <summary>
    /// A fade runs (the widget's owned-animation count, <c>nUi::Object +0x13c</c>, is not 0).
    /// </summary>
    public bool Fading => tween is { } t && t.IsValid() && t.IsRunning();

    /// <summary>
    /// A fade out runs: the widget is still shown but on its way out.
    /// </summary>
    public bool Closing { get; private set; }

    /// <summary>
    /// The widget is shown and not fading out.
    /// </summary>
    public bool IsOpen => target.Visible && !Closing;

    /// <summary>
    /// The widget's opacity (<c>modulate:a</c>).
    /// </summary>
    public float Alpha
    {
        get => target.Modulate.A;
        set => target.Modulate = new Color(target.Modulate, value);
    }

    /// <summary>
    /// Shows the widget and fades it to opaque over <paramref name="seconds"/> (0 or less: at once), from
    /// <paramref name="from"/>, or when that is null from the opacity it has (0 when it is hidden); the running fade stops.
    /// </summary>
    public void In(float seconds, float? from = null, bool eased = false)
    {
        float start = from ?? (target.Visible ? Alpha : 0f);
        Stop();
        target.Visible = true;
        Run(start, 1f, seconds, eased, hideAtEnd: false, null);
    }

    /// <summary>
    /// Fades a shown widget to transparent over <paramref name="seconds"/> (0 or less: at once), from <paramref name="from"/>
    /// or the opacity it has, then hides it and calls <paramref name="done"/>; nothing when it is hidden. The running fade
    /// stops.
    /// </summary>
    public void Out(float seconds, Action? done = null, float? from = null, bool eased = false)
    {
        if (!target.Visible) return;
        float start = from ?? Alpha;
        Stop();
        Closing = true;
        Run(start, 0f, seconds, eased, hideAtEnd: true, done);
    }

    /// <summary>
    /// <c>nUi::Object::ClearAnimations</c> S 004a23a0: the running fade stops where it stands (no end is applied).
    /// </summary>
    public void Stop()
    {
        if (tween is { } t && t.IsValid()) t.Kill();
        tween = null;
        Closing = false;
    }

    /// <summary>
    /// Shows or hides the widget at once at full opacity, the running fade stopped.
    /// </summary>
    public void Snap(bool shown)
    {
        Stop();
        Alpha = 1f;
        target.Visible = shown;
    }

    /// <summary>
    /// The easing of the fades, <c>((6a − 15)a + 10)a³</c> (<c>nUi::AnimationAlphaFade::Update</c> S 004d2220, 004d223e-004d2277,
    /// constants 6.0 @007e2ab0, 15.0 @007e2aa8, 10.0 @007e2508), applied to the interpolated alpha
    /// <c>from + (to − from) · t</c>, not to the progress t; the two agree only for full fades between 0 and 1.
    /// </summary>
    public static float Smootherstep(float a) => ((a * 6f - 15f) * a + 10f) * a * a * a;

    /// <summary>
    /// The alpha of a fade at progress <paramref name="t"/> (<c>nUi::AnimationAlphaFade::Update</c> S 004d2220): the lerp, stored
    /// as a float, then <see cref="Smootherstep"/> of it when <paramref name="eased"/> (easing <c>+0x30</c> == 1).
    /// </summary>
    public static float FadeAlpha(float from, float to, float t, bool eased)
    {
        float alpha = (float)(((double)to - from) * t + from);
        return eased ? Smootherstep(alpha) : alpha;
    }

    void Run(float from, float to, float seconds, bool eased, bool hideAtEnd, Action? done)
    {
        Alpha = from;
        if (seconds <= 0f || !target.IsInsideTree())
        {
            Alpha = to;
            End(hideAtEnd, done);
            return;
        }
        var t = tween = target.CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        t.TweenMethod(Callable.From<float>(p => Alpha = FadeAlpha(from, to, p, eased)), 0f, 1f, seconds);
        t.TweenCallback(Callable.From(() =>
        {
            if (tween == t) tween = null;
            End(hideAtEnd, done);
        }));
    }

    void End(bool hideAtEnd, Action? done)
    {
        if (hideAtEnd)
        {
            target.Visible = false;
            Closing = false;
        }
        done?.Invoke();
    }
}
