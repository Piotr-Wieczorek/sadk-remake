using Godot;
using Core.Game.Rendering.Panels;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// One soldier's overlay (<c>nMenu::OverlaySoldier</c>, template <c>overlaySoldier</c> of <c>templates.xml</c>; ingame-ui.md
/// §3.8.6): the three health bars <c>progressRed</c>, <c>progressYellow</c>, <c>progressGreen</c> (templates
/// <c>progressbarSmallest*</c>) on one place, of which one shows, and the owner's colour dot <c>colorIcon</c> right of them.
/// The members are made in the constructor's order (<c>OverlaySoldier::InitAndAttachToParent</c> S 0063e030: the bars red,
/// yellow, green, then the dot; loaded by name in <c>LoadFromXml</c> S 0063dcb0) and filled as
/// <c>UpdateHealthAndColor</c> S 0063dd30 fills them: every bar gets the health ratio, the one for the ratio shows
/// (<see cref="InfoMapRules.HealthBar"/>), and the dot's shape takes the owner's player colour.
/// </summary>
public sealed partial class SoldierOverlayView : Control
{
    readonly UiProgress?[] bars = new UiProgress?[3];
    Control? dot;
    // the dot's shape, found once; the last ratio and colour shown (an Apply with the same changes nothing)
    Control? shape;
    bool shapeFound;
    float? shownRatio;
    Color? shownColour;

    public SoldierOverlayView() { }

    /// <param name="ui">builds the members</param>
    /// <param name="e">the template <c>overlaySoldier</c></param>
    public SoldierOverlayView(UiBuilder ui, UiElement e)
    {
        Name = "OverlaySoldier";
        MouseFilter = MouseFilterEnum.Ignore;
        Size = e.Rect(Vector2.Zero, ui.Screen).Size;
        bars[(int)SoldierBar.Red] = ui.Build(e.Child("progressRed"), this, Size, "progressbar") as UiProgress;
        bars[(int)SoldierBar.Yellow] = ui.Build(e.Child("progressYellow"), this, Size, "progressbar") as UiProgress;
        bars[(int)SoldierBar.Green] = ui.Build(e.Child("progressGreen"), this, Size, "progressbar") as UiProgress;
        dot = ui.Build(e.Child("colorIcon"), this, Size, "picture");
    }

    /// <summary>
    /// The bar shown, or null before the first ratio.
    /// </summary>
    public SoldierBar? Shown { get; private set; }

    /// <summary>
    /// The colour dot's tint now.
    /// </summary>
    public Color DotColour => dot?.GetNodeOrNull<Control>("Shape")?.SelfModulate ?? Colors.White;

    /// <summary>
    /// <c>UpdateHealthAndColor</c> S 0063dd30: the bars from <paramref name="ratio"/> (null: left as they are, the soldier's good
    /// has no health), the dot from <paramref name="colour"/> (null: left as it is).
    /// </summary>
    public void Apply(float? ratio, Color? colour)
    {
        if (ratio is { } r && r != shownRatio)
        {
            var shown = InfoMapRules.HealthBar(r);
            for (int i = 0; i < bars.Length; i++)
            {
                if (bars[i] is not { } bar) continue;
                bar.Value = r;
                bar.Visible = i == (int)shown;
            }
            Shown = shown;
            shownRatio = r;
        }
        if (colour is not { } c || c == shownColour) return;
        if (!shapeFound)
        {
            shape = dot?.GetNodeOrNull<Control>("Shape");
            shapeFound = dot is not null;
        }
        if (shape is null) return;
        shape.SelfModulate = c;
        shownColour = c;
    }
}
