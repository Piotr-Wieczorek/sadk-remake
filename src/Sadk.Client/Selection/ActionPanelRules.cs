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
    /// The buttons shown for the actions on buttons 1..4 (an action of 0 hides its button).
    /// </summary>
    public static int Visible(IReadOnlyList<int> actions) => actions.Count(a => a != GameActions.None);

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
    public static int FocusButton(SelectionLayout layout, int kind) => layout.Box(SelectionKind.BoxElement(kind))?.FocusedActionButton ?? -1;

    /// <summary>
    /// Where the smart cursor puts the mouse, relative to the panel's top left (<c>PositionAtCursor</c> S 005f0880: the centre
    /// of button <paramref name="focus"/>, its deployment's position plus half its size); null when the option is off or the
    /// index names no button (−1, or 4 and above).
    /// </summary>
    public static Vector2? WarpTarget(ActionPanelLayout layout, int focus, bool smartCursor) =>
        smartCursor && focus >= 0 && focus < 4 && focus < layout.ButtonPos.Length ? layout.ButtonPos[focus] + layout.ButtonSize / 2 : null;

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
