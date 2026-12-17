using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The state of an index slider (<c>nUi::SliderEx</c>, the scroll bar of a <c>listbox2</c>, of the quest log and of the edit
/// fields): an integer value in 0 .. count − 1 and a count, where a count below 1 means none (<c>0x7fffffff</c>, "unlimited":
/// a list that does not scroll). Pure logic, so it can be tested against the original's numbers.
/// </summary>
public sealed class SliderExState
{
    /// <summary>
    /// The count that means "no steps" (<c>0x7fffffff</c>; <c>SliderEx::ctor</c> S 004b9735, <c>SetCount</c> S 004b9350).
    /// </summary>
    public const int Unlimited = int.MaxValue;

    /// <summary>
    /// The value (<c>+0x258</c>).
    /// </summary>
    public int Value { get; private set; }

    /// <summary>
    /// The count (<c>+0x25c</c>).
    /// </summary>
    public int Count { get; private set; } = Unlimited;

    /// <summary>
    /// The slider and its parents take input (<c>+0xe4</c> and <c>IsFlagE4SetInHierarchy</c>).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The left button went down on the slider and is held (<c>+0xee9</c>).
    /// </summary>
    public bool Pressed { get; set; }

    /// <summary>
    /// The value changed through a notifying call (the <c>valueChanged</c> flag <c>+0xee8</c>).
    /// </summary>
    public event Action<int>? ValueChanged;

    /// <summary>
    /// The throttle is to be placed again (every <see cref="SetValue"/>, <c>UpdateThrottlePosition</c> S 004b9a40).
    /// </summary>
    public event Action? Moved;

    /// <summary>
    /// <c>SetValue</c> S 004b92f0: clamped to 0 .. count − 1; a notifying change raises <see cref="ValueChanged"/>; the throttle
    /// is placed again in any case.
    /// </summary>
    public void SetValue(int value, bool notify)
    {
        if (value < 1) value = 0;
        else if (Count <= value) value = Count - 1;
        if (value != Value)
        {
            Value = value;
            if (notify) ValueChanged?.Invoke(value);
        }
        Moved?.Invoke();
    }

    /// <summary>
    /// <c>SetCount</c> S 004b9350: below 1 is <see cref="Unlimited"/>; a change applies the value again without notifying.
    /// </summary>
    public void SetCount(int count)
    {
        if (count < 1) count = Unlimited;
        if (count == Count) return;
        Count = count;
        SetValue(Value, false);
    }

    /// <summary>
    /// <c>StepValue</c> S 004b9270: nothing while disabled or with no count, else the value moved by <paramref name="delta"/>,
    /// clamped.
    /// </summary>
    public void StepValue(int delta, bool notify)
    {
        if (!Enabled || Count == Unlimited) return;
        int v = Value + delta;
        if (v < 1) v = 0;
        else if (Count <= v) v = Count - 1;
        SetValue(v, notify);
    }

    /// <summary>
    /// The throttle's place between its ends (<c>UpdateThrottlePosition</c> S 004b9a40): the clamped value ÷ (count − 1), 0
    /// with fewer than two steps.
    /// </summary>
    public static float Ratio(int value, int count)
    {
        int v = value < 1 ? 0 : count <= value ? count - 1 : value;
        if (count < 2) return 0f;
        return (float)v / (float)(count - 1);
    }

    /// <summary>
    /// The throttle's ends along the axis (<c>UpdateThrottleRange</c> S 004b9bb0): 2 pixels in from each end of the slider.
    /// </summary>
    public static (float Min, float Max) Range(float sliderSize, float throttleSize) => (2f, sliderSize - 2f - throttleSize);

    /// <summary>
    /// The value a held press tracks (<c>SliderEx::Update</c> S 004b9890, 004b98ef-004b9984): (cursor − throttle/2 − min) ÷
    /// (max − min) — the division left out when the range is 0 — as a float, times the count, truncated
    /// (<c>__ftol2</c>; a product beyond the integer range gives <c>0x80000000</c>).
    /// </summary>
    public static int DragValue(float cursor, float throttleSize, float min, float max, int count)
    {
        float num = (float)((double)cursor - throttleSize * 0.5) - min;
        float range = max - min;
        float ratio = range == 0f ? num : num / range;
        double v = (double)count * ratio;
        if (double.IsNaN(v) || v >= 2147483648.0 || v <= -2147483649.0) return int.MinValue;
        return (int)Math.Truncate(v);
    }
}

/// <summary>
/// An index slider of a layout (<c>nUi::SliderEx</c>; templates <c>sliderV</c>, <c>ChatScrollbar</c>): its track (the
/// <c>&lt;shape&gt;</c>), the member <c>Throttle</c> (a picture: <c>SliderEx::ctor</c> S 004b9735 makes it a <c>Picture</c>, so its
/// button-style mappings are not used), the buttons <c>Decrease</c> and <c>Increase</c>, the attributes <c>Type</c> (<c>h</c>,
/// <c>horz</c>, <c>horizontal</c>: horizontal; <c>v</c>, <c>vert</c>, <c>vertical</c>: vertical; else vertical, the constructor's
/// 0), <c>Value</c> and <c>SnapCount</c> (<c>SliderEx::LoadFromXml</c> S 004b94c0; members by their exact names,
/// <c>XmlDoc::FindChild</c> S 006e7980 is case-sensitive) and the widget's <c>enabled</c>.
/// <list type="bullet">
/// <item>An arrow steps the value by ∓1 when its button goes down (and on a double click: <c>Button::OnMouseButton0Down</c>
/// S 004aeca0 / S 004b1270 → <c>OnPressed</c> S 004b1470 → the parent's slot 26, <c>SliderEx::OnStepButtonEvent</c> S 004b9640),
/// not while the slider is held.</item>
/// <item>The wheel steps it by +1 (towards the end) for a turn down, −1 for a turn up, while the cursor is over it
/// (<c>OnMouseWheel</c> S 004b93a0).</item>
/// <item>A left press on the slider holds it (<c>OnMouseButton0Down</c> S 004b9400, the input captured) until the release
/// (S 004b9460); while held, every frame sets the value from the cursor (<see cref="SliderExState.DragValue"/>, notifying).
/// [inferred: a press on the throttle picture is taken as one on the slider; whether the focusable throttle (Focus::ctor
/// S 004c1c30) takes the hover from the slider was not settled]</item>
/// <item>The throttle stands at <c>min + (max − min) × ratio</c> along the axis, its other coordinate as laid out.</item>
/// </list>
/// The original works in screen fractions; the remake in pixels of the layout (the same ratios up to float rounding).
/// </summary>
public sealed partial class UiSliderEx : Control, IUiWidget
{
    Control? throttle;
    bool horizontal;

    /// <summary>
    /// The slider's state.
    /// </summary>
    public SliderExState State { get; } = new();

    /// <summary>
    /// The arrow buttons, when the layout has them.
    /// </summary>
    public UiButton? Decrease { get; private set; }

    public UiButton? Increase { get; private set; }

    /// <summary>
    /// The throttle picture, when the layout has one.
    /// </summary>
    public Control? Throttle => throttle;

    public void Setup(UiBuilder ui, UiElement e)
    {
        MouseFilter = MouseFilterEnum.Stop;
        ui.Shape(this, e.Child("shape"), e);
        if (e.Attr("Type") is { } type)
        {
            if (Is(type, "horizontal", "h", "horz")) horizontal = true;
            else if (Is(type, "vertical", "v", "vert")) horizontal = false;
        }
        State.Enabled = e.Bool("enabled", true);
        var t = e.Child("Throttle");
        if (t.Exists)
        {
            throttle = ui.Build(t, this, Size, "picture");
            throttle.MouseFilter = MouseFilterEnum.Ignore;
        }
        Decrease = Arrow(ui, e.Child("Decrease"), -1);
        Increase = Arrow(ui, e.Child("Increase"), +1);
        if (e.Attr("Value") is { } v) State.SetValue(CrtNumbers.Atol(v), false);
        // SnapCount below 1 is unlimited (S 004b94c0)
        if (e.Attr("SnapCount") is { } c) State.SetCount(CrtNumbers.Atol(c));
        State.Moved += Place;
        Place();
    }

    static bool Is(string v, params string[] names) => names.Any(n => string.Equals(v, n, StringComparison.OrdinalIgnoreCase));

    UiButton? Arrow(UiBuilder ui, UiElement m, int step)
    {
        if (!m.Exists) return null;
        var b = (UiButton)ui.Build(m, this, Size, "button");
        b.ButtonDown += () =>
        {
            if (!State.Pressed) State.StepValue(step, notify: true);
        };
        // the arrow's click (Button::OnClicked S 004b12d0, uiClick0) comes only while the slider is enabled: a disabled parent
        // stops it (IsFlagE4SetInHierarchy in Button::OnMouseButton0Up S 004aecf0)
        b.ClickSound = false;
        b.Pressed += () =>
        {
            if (State.Enabled) Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
        };
        return b;
    }

    // UpdateThrottlePosition S 004b9a40 with UpdateThrottleRange S 004b9bb0
    void Place()
    {
        if (throttle is null) return;
        if (horizontal)
        {
            var (min, max) = SliderExState.Range(Size.X, throttle.Size.X);
            throttle.Position = new Vector2((max - min) * SliderExState.Ratio(State.Value, State.Count) + min, throttle.Position.Y);
        }
        else
        {
            var (min, max) = SliderExState.Range(Size.Y, throttle.Size.Y);
            throttle.Position = new Vector2(throttle.Position.X, (max - min) * SliderExState.Ratio(State.Value, State.Count) + min);
        }
    }

    bool Active => State.Enabled && IsVisibleInTree();

    public override void _GuiInput(InputEvent ev)
    {
        if (ev is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && mb.Pressed)
        {
            // OnMouseWheel S 004b93a0: StepValue(delta < 0 ? +1 : −1), handled
            State.StepValue(mb.ButtonIndex == MouseButton.WheelDown ? 1 : -1, notify: true);
            AcceptEvent();
            return;
        }
        if (mb.ButtonIndex != MouseButton.Left || !Active) return;
        State.Pressed = mb.Pressed;
        AcceptEvent();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // SliderEx::Update S 004b9890
        if (!Active || !State.Pressed) return;
        var at = GetLocalMousePosition();
        float size = throttle is null ? 0f : horizontal ? throttle.Size.X : throttle.Size.Y;
        var (min, max) = SliderExState.Range(horizontal ? Size.X : Size.Y, size);
        State.SetValue(SliderExState.DragValue(horizontal ? at.X : at.Y, size, min, max, State.Count), notify: true);
    }
}

/// <summary>
/// The layout rules of a list box (<c>nUi::ListBox2</c>): pure arithmetic, testable against the original's numbers.
/// </summary>
public static class ListBox2Rules
{
    /// <summary>
    /// <c>LayoutItems</c> S 004b8880 (004b8a6c-004b8b30): the slider's count for rows of a summed height
    /// <paramref name="total"/> in a list of height <paramref name="list"/>: 0 (none) when they fit, else
    /// <c>ceil((total − list) ÷ first row's height) + 1</c>.
    /// </summary>
    public static int Count(float total, float list, float firstRow)
    {
        float over = total - list;
        if (over <= 0f) return 0;
        float steps = over / firstRow;
        return (int)Math.Ceiling((double)steps) + 1;
    }

    /// <summary>
    /// <c>ListBox2::Update</c> S 004b8590: the container's y, <c>−value × (itemSpacing + first row's height)</c>, 0 with no
    /// count. The original adds the attribute's raw number to the height in screen fractions, so in pixels the spacing counts
    /// <paramref name="screenHeight"/> times (every shipped list has 0).
    /// </summary>
    public static float ScrollY(int value, int count, float itemSpacing, float firstRow, float screenHeight) =>
        count == SliderExState.Unlimited ? 0f : -(value * (itemSpacing * screenHeight + firstRow));

    /// <summary>
    /// <c>ListBox2::Update</c> S 004b8590: a row is shown unless it lies wholly above the list (its y ≤ the list's − its
    /// height) or below it (its y ≥ the list's + the list's height); in the list's coordinates.
    /// </summary>
    public static bool Shown(float rowY, float rowHeight, float listHeight) => !(rowY <= -rowHeight) && !(listHeight <= rowY);
}
