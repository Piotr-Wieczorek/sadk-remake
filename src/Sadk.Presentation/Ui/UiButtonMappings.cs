namespace Sadk.Presentation.Ui;

/// <summary>
/// The mappings a layout button shows per state, on its shape's texture (ingame-ui.md §3.2.1, ui-toolkit.md §3.4).
/// <para>
/// Style 12 (<c>type="12"</c> or none; every button of the shipped layouts): <c>Button::LoadFromXml</c> S 004afed0 copies the
/// button's own <c>mapping</c> into its four state rectangles, which <c>Button::ctor</c> S 004b0e90 leaves at zero without it,
/// then reads <c>mapping_cursorover</c>, <c>mapping_cursoroverandpressed</c> and <c>mapping_marked</c> over them, and ends with
/// <c>UpdateMapping</c> S 004af080, which puts the state's rectangle on the shape: <c>mapping_marked</c> while marked, else
/// <c>mapping_cursoroverandpressed</c> while the left button is down on it, else <c>mapping_cursorover</c> while hovered, else
/// <c>mapping</c>. So the shape's own <c>&lt;shape mapping&gt;</c> (read before by <c>ShapedObject::LoadFromXml</c> S 004b5230)
/// is never shown, and a state without a rectangle draws the zero one (<see cref="Zero"/>): the quest log's rows
/// (<c>questitemtemplate</c>) and the sacrifice target entries show nothing until hovered or marked. The original reads no
/// <c>mapping_pressed</c> (the string is not in the executable), although several layouts carry one.
/// </para>
/// <para>
/// The numbered styles 0 to 11: [TODO] S 004af080 the fixed <c>uiElements0</c> rectangles per style and focus state (only buttons
/// that code creates use them, <c>Button::Create</c> S 004b0280; no shipped layout button has one); the remake shows the
/// layout's <c>mapping</c>, else the shape's, hovered <c>mapping_cursorover</c>, pressed <c>mapping_cursoroverandpressed</c>,
/// marked <c>mapping_marked</c>.
/// </para>
/// </summary>
/// <param name="Normal">idle</param>
/// <param name="Hover">the cursor over it</param>
/// <param name="Pressed">the left button down on it</param>
/// <param name="Marked">marked (a ticked check button, the chosen row), null for the idle picture</param>
/// <param name="MarkedOverAll">the marked picture shows hovered and pressed too (style 12's order: marked first)</param>
public readonly record struct UiButtonMappings(string? Normal, string? Hover, string? Pressed, string? Marked, bool MarkedOverAll)
{
    /// <summary>
    /// The zero rectangle a state without its own mapping draws: <c>Shape::DrawQuad</c> S 004a88a0 divides the mapping by the
    /// texture's size, so all four corners take the texture coordinates (0, 0) and the quad is the texture's corner texel
    /// stretched (transparent in <c>ui_menus</c> and <c>ui_ingame5</c>, the shipped cases).
    /// </summary>
    public const string Zero = "0 0 1 1";

    /// <summary>
    /// The default style (<c>Button::LoadFromXml</c> S 004afed0 sets 12 before it reads <c>type</c>).
    /// </summary>
    public const int DefaultStyle = 12;

    /// <summary>
    /// The mappings of the button <paramref name="e"/> (its templates applied).
    /// </summary>
    public static UiButtonMappings Of(UiElement e)
    {
        string? own = e.Attr("mapping");
        if (e.Int("type", DefaultStyle) == DefaultStyle)
        {
            string idle = own ?? Zero;
            return new(idle, e.Attr("mapping_cursorover") ?? idle, e.Attr("mapping_cursoroverandpressed") ?? idle,
                e.Attr("mapping_marked") ?? idle, true);
        }
        string? normal = own ?? e.Child("shape").Attr("mapping");
        string? hover = e.Attr("mapping_cursorover") ?? normal;
        return new(normal, hover, e.Attr("mapping_cursoroverandpressed") ?? hover, e.Attr("mapping_marked"), false);
    }
}
