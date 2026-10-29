using Godot;
using Core.Game.Rendering.BuildMode;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The action panel's rules without its view (ingame-ui.md §3.7): which of its pictures it shows for the buttons in use, and
/// where the "smart cursor" puts the mouse when it opens.
/// <para>
/// The panel's picture (<c>actionbuttonpanel &lt;shape mapping="0 496 96 131" texture="ui_ingame3"&gt;</c>) is one of four
/// strips of <c>ui_ingame3</c> side by side, with four, three, two and one button circles.
/// <c>ActionButtonPanel::LayoutVisibleButtons</c> S 005f0df0 (run by the panel's <c>Update</c> S 005f0ff0) counts the visible
/// buttons (<c>SetAction</c> S 00623600 hides a button whose action is 0) and sets the picture's mapping x through the jump
/// table S 005f0ef0: one button 0x120, two 0xc0, three 0x60, four 0; no button hides the panel (vtable +0x28) and sets 0.
/// <c>SetSelectionKind</c> S 00616f40 fills the buttons from button 1 on without gaps, so the circles drawn are those of
/// <c>btAction1..n</c>.
/// </para>
/// <para>
/// Smart cursor (<c>UserProfile +0x31</c>, the options' <c>cSmartCursor</c>, default on, S 00579c00): when
/// <c>SetSelectionKind</c> opens the panel it passes the active info box's <c>focusedActionButton</c> (the layout attribute,
/// −1 from the common frame <c>&lt;infoboxes&gt;</c>, −1 with no box) to <c>ActionButtonPanel::PositionAtCursor</c>
/// S 005f0880, which, after centring the panel on the cursor and clamping it to the screen, warps the cursor onto the centre
/// of that button when the index is below 4 and the option is on (<c>nUi::Cursor::WarpToWidgetCenter</c> S 004927b0). The
/// shipped layout names a button for four boxes: the flag (1, "build street"), the street (1, "create flag"), the build menu
/// (0, "create flag") and the create-flag box (0). The original warps whether or not the button is enabled or shown.
/// </para>
/// </summary>
public static class ActionPanelRules
{
    /// <summary>
    /// The mapping x of the panel's picture for a number of visible buttons (S 005f0ef0): 0x120, 0xc0, 0x60, 0 for one to
    /// four, 0 otherwise.
    /// </summary>
    public static float PictureX(int visible) => visible switch
    {
        1 => 0x120,
        2 => 0xc0,
        3 => 0x60,
        _ => 0,
    };

    /// <summary>
    /// The buttons shown for the actions on the buttons (an action of 0 hides its button).
    /// </summary>
    public static int Visible(IReadOnlyList<string?> actions) => actions.Count(a => a is not null);

    /// <summary>
    /// The panel's picture for the visible buttons: the layout's picture with its mapping x moved to the strip of that many
    /// circles.
    /// </summary>
    public static UiPicture? Picture(UiPicture? layout, int visible) =>
        layout is null ? null : layout with { Region = new Rect2(PictureX(visible), layout.Region.Position.Y, layout.Region.Size) };

    /// <summary>
    /// The button the cursor goes to when the panel opens for a selection kind: the <c>focusedActionButton</c> of the kind's
    /// info box (<c>SetSelectionKind</c> S 00616f40), −1 for a kind without a box.
    /// </summary>
    public static int FocusButton(SelectionLayout layout, string? kind) => layout.Box(InfoBoxes.ElementOf(kind))?.FocusedActionButton ?? -1;

    /// <summary>
    /// Where the smart cursor puts the mouse, relative to the panel's top left (<c>PositionAtCursor</c> S 005f0880: the centre
    /// of button <paramref name="focus"/>, its deployment's position plus half its size); null when the option is off or the
    /// index names no button (−1, or past the buttons placed). The original warps for an index below its four; the remake's
    /// buttons past them (<see cref="Geometry"/>) are warped to as well.
    /// </summary>
    public static Vector2? WarpTarget(ActionPanelLayout layout, int focus, bool smartCursor) =>
        WarpTarget(Geometry(layout, layout.ButtonPos.Length), layout.ButtonSize, focus, smartCursor);

    /// <summary>
    /// <see cref="WarpTarget(ActionPanelLayout, int, bool)"/> on the panel's places for the buttons shown.
    /// </summary>
    public static Vector2? WarpTarget(ActionPanelGeometry geometry, Vector2 buttonSize, int focus, bool smartCursor) =>
        smartCursor && focus >= 0 && focus < geometry.ButtonPos.Length ? geometry.ButtonPos[focus] + buttonSize / 2 : null;

    /// <summary>
    /// The margin the generated half circle keeps around its buttons [the remake's own], the layout's own left margin
    /// (<c>btAction1</c> at x 4) by default.
    /// </summary>
    public const float GeneratedMargin = 4;

    /// <summary>
    /// The panel's size and the places of its buttons for <paramref name="buttons"/> buttons shown.
    /// <list type="bullet">
    /// <item><description>Up to the layout's buttons (the shipped four): the layout's places of <c>btAction1..n</c>, its size and
    /// its picture's strip (<see cref="Picture"/>), as the original (<c>LayoutVisibleButtons</c> S 005f0df0, jump table
    /// S 005f0ef0).</description></item>
    /// <item><description>More [the remake's own; the original has four buttons]: the layout's half circle grows
    /// (<see cref="Arc"/>): the buttons evenly over the layout's span, the radius the layout's or larger, so that neighbours stand
    /// the layout's smallest distance apart: <c>R = max(R0, chord / (2 sin(span / (2 (n − 1)))))</c>. Button 1 takes the place
    /// nearest the middle of the span, on the side of the layout's <c>btAction1</c>, the next ones alternate outwards, as the
    /// original's four stand (1 and 2 by the middle, 3 at the top, 4 at the bottom). The panel's point under the cursor keeps the
    /// layout's offset from the circle's centre. Without an arc in the layout (fewer than three buttons) the places stay the
    /// layout's and the buttons past them are not shown.</description></item>
    /// </list>
    /// </summary>
    public static ActionPanelGeometry Geometry(ActionPanelLayout layout, int buttons)
    {
        var arc = Arc(layout);
        if (buttons <= layout.ButtonPos.Length || arc is not { } a)
            return new ActionPanelGeometry(layout.Size, layout.ButtonPos, layout.Size / 2, false, arc);
        var (places, radius) = ArcPlaces(a, buttons);
        var half = layout.ButtonSize / 2;
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var c in places)
        {
            min = new Vector2(Math.Min(min.X, c.X - half.X), Math.Min(min.Y, c.Y - half.Y));
            max = new Vector2(Math.Max(max.X, c.X + half.X), Math.Max(max.Y, c.Y + half.Y));
        }
        // the circle's centre in the panel: the buttons' box with the margin all around
        var centre = new Vector2(GeneratedMargin, GeneratedMargin) - min;
        var pos = places.Select(p => centre + p - half).ToArray();
        var size = max - min + 2 * new Vector2(GeneratedMargin, GeneratedMargin);
        var anchor = centre + (layout.Size / 2 - a.Centre);
        return new ActionPanelGeometry(size, pos, anchor, true, a with { Centre = centre, Radius = radius });
    }

    /// <summary>
    /// The arc rule of <see cref="Geometry"/>: the centres of <paramref name="buttons"/> buttons relative to the arc's centre, by
    /// button (0 the first), and the radius. On the shipped arc four buttons give the layout's own four places.
    /// </summary>
    public static (Vector2[] Places, float Radius) ArcPlaces(ActionPanelArc arc, int buttons)
    {
        if (buttons < 1) return (Array.Empty<Vector2>(), arc.Radius);
        float step = buttons > 1 ? arc.Span / (buttons - 1) : 0;
        float radius = buttons > 1 ? Math.Max(arc.Radius, arc.Chord / (2 * MathF.Sin(step / 2))) : arc.Radius;
        // the places in angular order, then button by button from the middle outwards, ties on btAction1's side first
        float middle = (buttons - 1) / 2f;
        var order = Enumerable.Range(0, buttons).OrderBy(k => Math.Abs(k - middle)).ThenBy(k => arc.FirstPastMiddle ? -k : k);
        var places = order.Select(k =>
        {
            float angle = arc.Start + (buttons > 1 ? k * step : arc.Span / 2);
            return new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        }).ToArray();
        return (places, radius);
    }

    /// <summary>
    /// The half circle of the layout's buttons: the circle through the centres of the first three, the span from the first to
    /// the last of all of them in angular order (the largest gap between two neighbours is the open side), the smallest
    /// distance of two neighbours; null with fewer than three buttons or three on a line. The shipped layout gives the centre
    /// (64, 67), radius 44.7 and a span of 190.3° open to the right, its four 63.4° (47 px) apart.
    /// </summary>
    public static ActionPanelArc? Arc(ActionPanelLayout layout)
    {
        var p = layout.ButtonPos;
        if (p.Length < 3) return null;
        var half = layout.ButtonSize / 2;
        var c = p.Select(x => x + half).ToArray();
        // the circumcentre of the first three centres
        var (a, b, d) = (c[0], c[1], c[2]);
        float det = 2 * (a.X * (b.Y - d.Y) + b.X * (d.Y - a.Y) + d.X * (a.Y - b.Y));
        if (Math.Abs(det) < 1e-3f) return null;
        float a2 = a.LengthSquared(), b2 = b.LengthSquared(), d2 = d.LengthSquared();
        var centre = new Vector2((a2 * (b.Y - d.Y) + b2 * (d.Y - a.Y) + d2 * (a.Y - b.Y)) / det,
            (a2 * (d.X - b.X) + b2 * (a.X - d.X) + d2 * (b.X - a.X)) / det);
        float radius = (a - centre).Length();
        var angles = c.Select((x, i) => (Angle: MathF.Atan2(x.Y - centre.Y, x.X - centre.X), Index: i)).OrderBy(x => x.Angle).ToArray();
        // the largest gap (cyclic) is the open side; the arc starts after it
        int start = 0;
        float gap = -1;
        for (int i = 0; i < angles.Length; i++)
        {
            float next = i + 1 < angles.Length ? angles[i + 1].Angle : angles[0].Angle + MathF.Tau;
            if (next - angles[i].Angle > gap)
            {
                gap = next - angles[i].Angle;
                start = (i + 1) % angles.Length;
            }
        }
        float from = angles[start].Angle;
        float span = MathF.Tau - gap;
        float chord = float.MaxValue;
        for (int i = 0; i + 1 < angles.Length; i++)
            chord = Math.Min(chord, (c[angles[(start + i) % angles.Length].Index] - c[angles[(start + i + 1) % angles.Length].Index]).Length());
        // btAction1 past the span's middle (in the arc's direction) puts button 1 on that side
        float first = angles.First(x => x.Index == 0).Angle;
        float along = first - from;
        if (along < 0) along += MathF.Tau;
        return new ActionPanelArc(centre, radius, from, span, chord, along > span / 2);
    }

    /// <summary>
    /// The state picture an action button's own shape (+0x198) draws over its icon (<c>Button::UpdateMapping</c> S 004af080,
    /// style 0xc): <c>mapping_marked</c> when marked (an unavailable action, <c>SetAvailability</c> S 00623470), else
    /// <c>mapping_cursoroverandpressed</c> while the left button is down on it, else <c>mapping_cursorover</c> while hovered,
    /// else <c>mapping</c>; null where that mapping is empty (the shipped normal and cursor-over mappings are 0 × 0).
    /// </summary>
    public static UiPicture? StatePicture(ActionPanelLayout layout, bool marked, bool pressed, bool hovered) =>
        State(marked, pressed, hovered, layout.Marked, layout.CursorOverAndPressed, layout.CursorOver, layout.Normal);

    /// <summary>
    /// The order of <see cref="StatePicture"/> over any picture type: marked, then pressed, then hovered, then normal.
    /// </summary>
    public static T? State<T>(bool marked, bool pressed, bool hovered, T? markedPicture, T? pressedPicture, T? hoveredPicture, T? normalPicture)
        where T : class =>
        marked ? markedPicture : pressed ? pressedPicture : hovered ? hoveredPicture : normalPicture;
}

/// <summary>
/// The half circle of the action panel's buttons (<see cref="ActionPanelRules.Arc"/>): its centre in the panel, its radius, the
/// angle of its first place (radians, y down) and its span from there, the smallest distance of two neighbouring buttons, and
/// whether <c>btAction1</c> lies past the span's middle.
/// </summary>
public sealed record ActionPanelArc(Vector2 Centre, float Radius, float Start, float Span, float Chord, bool FirstPastMiddle);

/// <summary>
/// The action panel's size and its buttons' places for a number of buttons shown (<see cref="ActionPanelRules.Geometry"/>):
/// the places by button (0 the first), the panel's point centred on the cursor (<c>PositionAtCursor</c> S 005f0880 centres the
/// layout's panel), whether the places are the remake's grown half circle (then the panel draws its own background), and the
/// arc (null when the layout has none).
/// </summary>
public sealed record ActionPanelGeometry(Vector2 Size, Vector2[] ButtonPos, Vector2 Anchor, bool Generated, ActionPanelArc? Arc);
