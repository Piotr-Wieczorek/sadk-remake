using Godot;
using Sadk.Engine;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Cinematics;

/// <summary>
/// One of the cinematic panel's two speaker slots (<c>CinematicSpeakerSlot</c>, <c>avatar0</c> / <c>avatar1</c> of
/// <c>menucinematic.xml</c>, panel <c>+0x194c</c> / <c>+0x1950</c>) without Godot: which speaker it shows, how far it has slid in,
/// and where its avatar stands.
/// <list type="bullet">
/// <item><description><c>LoadFromXml</c> S 0062d210: <c>start</c> and <c>end</c> (pixel pairs), <c>dist</c>, <c>heading</c>,
/// <c>elevation</c>, <c>alignRight</c>.</description></item>
/// <item><description><c>SetSpeaker</c> S 0062d7b0: the name and flag wait as the pending speaker; the same name as the shown
/// one only takes the new flag at once.</description></item>
/// <item><description><c>UpdateFade</c> S 0062d810, every frame: while the pending speaker differs from the shown one, the shown
/// one slides out at 2 per second and is cleared at 0; an empty slot then takes the pending speaker with its flag; a shown
/// speaker slides in at 2 per second up to 1.</description></item>
/// <item><description><c>CinematicSpeakerSlot_Render</c> S 0062d3c0: the slide eased by <c>t³(6t² − 15t + 10)</c>, the point
/// <c>start + (end − start) · eased</c>; <c>alignRight</c> adds the screen's width to x, a negative y gets the screen's height
/// added; nothing is drawn for an empty name or <c>none</c>.</description></item>
/// </list>
/// </summary>
[ModApi]
public sealed class CinematicSpeakerSlot
{
    /// <summary>
    /// The slide's speed per second.
    /// </summary>
    public const float FadeSpeed = 2f;

    /// <summary>
    /// <c>start</c>: where the avatar stands slid out.
    /// </summary>
    public Vector2I Start { get; init; }

    /// <summary>
    /// <c>end</c>: where it stands slid in.
    /// </summary>
    public Vector2I End { get; init; }

    /// <summary>
    /// <c>dist</c>: the camera's distance (not scaled by the screen).
    /// </summary>
    public float Dist { get; init; } = 5.5f;

    /// <summary>
    /// <c>heading</c> in degrees.
    /// </summary>
    public int Heading { get; init; }

    /// <summary>
    /// <c>elevation</c> in degrees.
    /// </summary>
    public int Elevation { get; init; }

    /// <summary>
    /// <c>alignRight</c>: x is counted from the screen's right edge.
    /// </summary>
    public bool AlignRight { get; init; }

    /// <summary>
    /// The shown speaker's name.
    /// </summary>
    public string Current { get; private set; } = "";

    /// <summary>
    /// The shown speaker's flag (<c>N == 1</c>: speaking, drawn without the black fog).
    /// </summary>
    public bool CurrentFlag { get; private set; }

    /// <summary>
    /// The speaker the slot changes to.
    /// </summary>
    public string Pending { get; private set; } = "";

    bool pendingFlag;

    /// <summary>
    /// How far the shown speaker has slid in, 0..1.
    /// </summary>
    public float Fade { get; private set; }

    /// <summary>
    /// The slot from its layout element.
    /// </summary>
    public static CinematicSpeakerSlot FromLayout(UiElement e)
    {
        static Vector2I P(Vector2? v) => v is { } p ? new Vector2I((int)p.X, (int)p.Y) : Vector2I.Zero;
        return new CinematicSpeakerSlot
        {
            Start = P(e.Pair("start")), End = P(e.Pair("end")), Dist = e.Float("dist", 5.5f), Heading = e.Int("heading", 0),
            Elevation = e.Int("elevation", 0), AlignRight = e.Bool("alignRight", false),
        };
    }

    /// <summary>
    /// <c>SetSpeaker</c> S 0062d7b0.
    /// </summary>
    public void SetSpeaker(string name, bool flag)
    {
        Pending = name;
        pendingFlag = flag;
        if (name == Current) CurrentFlag = flag;
    }

    /// <summary>
    /// The slot emptied at once (the panel built anew, the screen closed).
    /// </summary>
    public void Clear()
    {
        Current = Pending = "";
        CurrentFlag = pendingFlag = false;
        Fade = 0f;
    }

    /// <summary>
    /// <c>UpdateFade</c> S 0062d810 for a frame of <paramref name="dt"/> seconds.
    /// </summary>
    public void Update(float dt)
    {
        if (Pending != Current)
        {
            if (Current.Length == 0)
            {
                Current = Pending;
                CurrentFlag = pendingFlag;
            }
            else
            {
                Fade = Math.Max(0f, Fade - FadeSpeed * dt);
                if (Fade <= 0f) Current = "";
                return;
            }
        }
        if (Current.Length > 0) Fade = Math.Min(1f, Fade + FadeSpeed * dt);
    }

    /// <summary>
    /// The slot draws an avatar.
    /// </summary>
    public bool Shows => Current.Length > 0 && Current != "none";

    /// <summary>
    /// <c>t³(6t² − 15t + 10)</c>.
    /// </summary>
    public static float Ease(float t) => t * t * t * (t * (6f * t - 15f) + 10f);

    /// <summary>
    /// The screen point of the avatar's centre on a screen of <paramref name="screen"/> pixels.
    /// </summary>
    public Vector2 Point(Vector2I screen)
    {
        float k = Ease(Fade);
        float x = Start.X + (End.X - Start.X) * k, y = Start.Y + (End.Y - Start.Y) * k;
        if (AlignRight) x += screen.X;
        if (y < 0) y += screen.Y;
        return new Vector2(x, y);
    }
}
