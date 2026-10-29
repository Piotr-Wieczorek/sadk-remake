using Godot;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The action panel's background for more buttons than the layout's picture has circles for (<see cref="ActionPanelRules.Geometry"/>)
/// [the remake's own look, [inferred] after the original's strips of <c>ui_ingame3 0 496 96 131</c>: no data has a picture for
/// more than four buttons]: an orange glow inside the half circle, the dark rim and the gold line of the arc through the buttons'
/// centres, and a dark disc under each button. Drawn with <see cref="CanvasItem"/>'s primitives once per change, under the
/// attack slider and the buttons.
/// </summary>
public sealed partial class ActionPanelArcBackground : Control
{
    /// <summary>
    /// The colours of the glow's middle, the arc's rim and line and the discs [the remake's own, picked from the look of the
    /// original's strips].
    /// </summary>
    public static readonly Color Glow = new(0.95f, 0.72f, 0.38f, 0.55f), Rim = new(0.12f, 0.07f, 0.02f, 0.85f),
        Line = new(0.93f, 0.82f, 0.52f, 1f), Disc = new(0f, 0f, 0f, 0.42f);

    /// <summary>
    /// The width of the arc's rim and of its gold line, in pixels.
    /// </summary>
    public const float RimWidth = 5f, LineWidth = 1.5f;

    ActionPanelGeometry? geometry;
    int buttons;
    GradientTexture2D? glow;

    /// <summary>
    /// The size of a button (its disc's diameter).
    /// </summary>
    public Vector2 ButtonSize { get; set; }

    public ActionPanelArcBackground() => MouseFilter = MouseFilterEnum.Ignore;

    /// <summary>
    /// Draws the background for <paramref name="count"/> buttons on <paramref name="g"/>'s places (nothing without its arc).
    /// </summary>
    public void Show(ActionPanelGeometry g, int count)
    {
        geometry = g;
        buttons = count;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (geometry is not { Generated: true, Arc: { } arc } g) return;
        // the glow: inside the arc, moved from the centre towards the open side
        glow ??= new GradientTexture2D
        {
            Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
            Gradient = new Gradient { Colors = new[] { Glow, new Color(Glow, 0f) }, Offsets = new[] { 0f, 1f } },
        };
        float middle = arc.Start + arc.Span / 2;
        var outward = new Vector2(MathF.Cos(middle), MathF.Sin(middle));
        var glowCentre = arc.Centre + outward * arc.Radius * 0.35f;
        float glowRadius = arc.Radius * 0.85f;
        DrawTextureRect(glow, new Rect2(glowCentre - new Vector2(glowRadius, glowRadius), new Vector2(glowRadius, glowRadius) * 2), false);
        int points = Math.Max(16, (int)(arc.Span * arc.Radius / 4));
        DrawArc(arc.Centre, arc.Radius, arc.Start, arc.Start + arc.Span, points, Rim, RimWidth, true);
        DrawArc(arc.Centre, arc.Radius - 1, arc.Start, arc.Start + arc.Span, points, Line, LineWidth, true);
        float disc = Math.Min(ButtonSize.X, ButtonSize.Y) / 2 - 1;
        for (int i = 0; i < buttons && i < g.ButtonPos.Length; i++) DrawCircle(g.ButtonPos[i] + ButtonSize / 2, disc, Disc, true, -1, true);
    }
}
