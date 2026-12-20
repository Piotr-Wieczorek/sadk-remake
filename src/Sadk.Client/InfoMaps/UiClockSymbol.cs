using Godot;
using Core.Game.Rendering.Panels;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// A clock symbol of a layout (<c>controltype="clocksymbol"</c>, <c>nMenu::ClockSymbol</c>; template <c>clock</c> of
/// <c>templates.xml</c>), as <c>ClockSymbol::Create</c> S 0062f010, <c>LoadFromXml</c> S 0062f070 and <c>Update</c> S 0062ecd0
/// make and run it: eight pictures <c>pic0..7</c>, then the label <c>number</c> over them. The constructor's values
/// (S 0062ee50) stand where the layout gives none: <c>aniSpeed</c> 1, <c>numberStart</c> and <c>numberEnd</c> 0,
/// <c>numberDuration</c> 100, <c>blendPics</c> off. Loading restarts its clock.
/// <para>
/// Each frame, with <c>t</c> the seconds since it was loaded and <c>f = aniSpeed × t</c>: without <c>blendPics</c> only picture
/// <c>int(f) &amp; 7</c> shows (<see cref="InfoMapRules.ClockFrame"/>); with it every picture stays shown, that one at opacity
/// <c>1 − frac(f)</c>, the next at <c>frac(f)</c>, the others at 0. When <c>numberStart</c> and <c>numberEnd</c> differ the
/// label counts from one to the other over <c>numberDuration</c> seconds (<see cref="InfoMapRules.ClockNumber"/>); otherwise
/// its owner writes it (<see cref="SetNumber"/>).
/// </para>
/// </summary>
public sealed partial class UiClockSymbol : Control, IUiWidget
{
    /// <summary>
    /// The widget kind (<c>controltype="clocksymbol"</c>).
    /// </summary>
    public const string Kind = "clocksymbol";

    /// <summary>
    /// The pictures a clock has (S 0062ee50: eight).
    /// </summary>
    public const int Pictures = 8;

    readonly List<Control> pics = new();
    float aniSpeed = 1f, numberDuration = 100f;
    int numberStart, numberEnd;
    bool blendPics;
    double elapsed;

    /// <summary>
    /// The label <c>number</c>, or null when the layout has no text for it.
    /// </summary>
    public Label? Number { get; private set; }

    /// <summary>
    /// The picture shown now (0..7; with <c>blendPics</c> the one fading out).
    /// </summary>
    public int Frame { get; private set; } = -1;

    public void Setup(UiBuilder ui, UiElement e)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        for (int i = 0; i < Pictures; i++)
            pics.Add(ui.Build(e.Child($"pic{i}"), this, Size, "picture"));
        Number = ui.Build(e.Child("number"), this, Size, "label").GetNodeOrNull<Label>("Text");
        aniSpeed = e.Float("aniSpeed", 1f);
        numberStart = e.Int("numberStart", 0);
        numberEnd = e.Int("numberEnd", 0);
        numberDuration = e.Float("numberDuration", 100f);
        blendPics = e.Bool("blendPics", false);
        Step(0);
    }

    /// <summary>
    /// The number shown (<c>Text::SetTextInt</c> on the label, as <c>OverlayFight::UpdateDisplay</c> S 0063e190 writes it).
    /// </summary>
    public void SetNumber(int value)
    {
        if (Number is not null) Number.Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // the original reads its timer's total seconds (S 0057b8a0) against the time it was loaded
        elapsed += delta;
        Step(elapsed);
    }

    void Step(double seconds)
    {
        float t = (float)seconds, f = aniSpeed * t;
        int whole = (int)f;
        Frame = whole & 7;
        if (blendPics)
        {
            float frac = f - whole;
            int next = (whole + 1) & 7;
            for (int i = 0; i < pics.Count; i++)
                pics[i].Modulate = new Color(1, 1, 1, i == Frame ? 1 - frac : i == next ? frac : 0);
        }
        else
            for (int i = 0; i < pics.Count; i++) pics[i].Visible = i == Frame;
        if (numberStart != numberEnd) SetNumber(InfoMapRules.ClockNumber(numberStart, numberEnd, numberDuration, t));
    }
}
