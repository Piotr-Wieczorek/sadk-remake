using Godot;
using Core.Game.Rendering.Panels;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// One fight's overlay (<c>nMenu::OverlayFight</c>, template <c>overlayFight</c> of <c>templates.xml</c>; ingame-ui.md §3.8.6):
/// the bar <c>labelBG</c> (template <c>ov_bar</c>) with the crossed swords <c>swords</c> (<c>ov_swords</c>) at its right end,
/// the target building's name <c>label</c> on it and the clock <c>clocksymbol</c> (template <c>clock</c>,
/// <see cref="UiClockSymbol"/>) above its right part. Every member carries a <c>controltype</c>, so the template makes them
/// (<c>OverlayFight::InitAndAttachToParent</c> S 0063e3b0); <c>LoadFromXml</c> S 0063e450 then binds <c>clockSymbol</c>,
/// <c>swords</c> and <c>label</c> by name, without regard to case and at any depth (<c>Object::FindObjectByName</c> S 004a7530;
/// <c>label</c> only when it is a label). The template gives the overlay itself no size, so its top left corner is the point
/// it is placed at: the size stays the 0 × 0 the <c>nUi::Deployment</c> constructor S 004bc030 starts with [known: it sets
/// width and height to 0.0 with zero positions and offset and no alignment or dock].
/// <para>
/// <c>UpdateDisplay</c> S 0063e190 fills it: the label the target's localised name while the target reference is valid (else
/// it keeps its text), the swords shown, the clock with <see cref="InfoMapRules.FightClock"/> or hidden.
/// </para>
/// </summary>
public sealed partial class FightOverlayView : Control
{
    Label? label;
    Control? swords;
    UiClockSymbol? clock;

    public FightOverlayView() { }

    /// <param name="ui">builds the members; it knows the kind <c>clocksymbol</c> (<see cref="UiClockSymbol"/>)</param>
    /// <param name="e">the template <c>overlayFight</c></param>
    public FightOverlayView(UiBuilder ui, UiElement e)
    {
        Name = "OverlayFight";
        MouseFilter = MouseFilterEnum.Ignore;
        Size = e.Rect(Vector2.Zero, ui.Screen).Size;
        foreach (var child in e.Created()) ui.Build(child, this, Size);
        // bound only when it is a label (kind 9); the remake reads the kind from the template's own member of that name
        label = e.Child("label").ControlType == "label" ? (Find(this, "label") as UiNode)?.Label : null;
        swords = Find(this, "swords");
        clock = Find(this, "clockSymbol") as UiClockSymbol;
    }

    /// <summary>
    /// The label's text now.
    /// </summary>
    public string LabelText => label?.Text ?? "";

    /// <summary>
    /// The clock, when the template has one.
    /// </summary>
    public UiClockSymbol? Clock => clock;

    /// <summary>
    /// <c>UpdateDisplay</c> S 0063e190: <paramref name="target"/> the target's name (a text key; null keeps the label),
    /// <paramref name="clockSeconds"/> the clock's number (null hides it).
    /// </summary>
    public void Apply(string? target, int? clockSeconds)
    {
        // called in every frame the overlay shows: what is already shown is not set again (the clock's number is a new text)
        if (applied && target == shownTarget && clockSeconds == shownClock) return;
        applied = true;
        shownTarget = target;
        shownClock = clockSeconds;
        if (label is not null && target is not null) label.Text = target;
        if (swords is not null) swords.Visible = true;
        if (clock is null) return;
        clock.Visible = clockSeconds is not null;
        if (clockSeconds is { } n) clock.SetNumber(n);
    }

    bool applied;
    string? shownTarget;
    int? shownClock;

    // FindObjectByName S 004a7530: the object itself or a descendant whose name matches, ignoring case
    static Control? Find(Control root, string name)
    {
        foreach (var child in root.GetChildren())
        {
            if (child is not Control c) continue;
            if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) return c;
            if (Find(c, name) is { } deeper) return deeper;
        }
        return null;
    }
}
