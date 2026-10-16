using Godot;
using Core.Game.Rendering.Panels;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// A vertical scroll bar of a layout (template <c>ChatScrollbar</c> of <c>templates.xml</c>: the track <c>&lt;shape&gt;</c>
/// <c>ui_ingame4 677 453 17 2</c> stretched over the bar, the members <c>Decrease</c> (19 × 16, 12 pixels above the top),
/// <c>Increase</c> (19 × 16, 12 pixels below the bottom) and <c>Throttle</c> (17 × 17, centred), each a style-12 button with
/// its hover and pressed pictures), driving a <see cref="ScrollContainer"/> whose own bar is hidden. <c>enabled="false"</c>
/// takes no input; a member <c>Throttle</c> (or <c>throttle</c>) with <c>visible="false"</c> is not drawn.
/// <para>
/// [inferred] the scrolling: the throttle runs from the bar's top to its bottom less its height in proportion to the scroll
/// position, a click on an arrow scrolls by <see cref="Step"/> pixels, a drag of the throttle scrolls with it; the original's
/// <c>nUi::ScrollBar</c> was not read.
/// </para>
/// </summary>
public sealed partial class UiScrollBar : Control
{
    readonly ScrollContainer? target;
    readonly UiButton? throttle;
    bool dragging;

    public UiScrollBar() { }

    /// <param name="ui">builds the members</param>
    /// <param name="e">the bar's element (its template included)</param>
    /// <param name="parent">the control the bar stands in</param>
    /// <param name="target">the scrolled area (null: a bar that only shows)</param>
    public UiScrollBar(UiBuilder ui, UiElement e, Control parent, ScrollContainer? target)
    {
        this.target = target;
        Name = e.Name;
        var r = e.Rect(parent.Size, ui.Screen);
        Position = r.Position;
        Size = r.Size;
        MouseFilter = MouseFilterEnum.Ignore;
        parent.AddChild(this);
        ui.Shape(this, e.Child("shape"), e);
        Enabled = e.Bool("enabled", true) && target is not null;
        if (Member(ui, e, "Decrease") is { } up) up.Pressed += () => ScrollBy(-Step);
        if (Member(ui, e, "Increase") is { } down) down.Pressed += () => ScrollBy(Step);
        throttle = Member(ui, e, "Throttle");
        if (throttle is not null) throttle.GuiInput += Drag;
        if (target is null) return;
        target.VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever;
        target.GetVScrollBar().Changed += Place;
        target.GetVScrollBar().ValueChanged += _ => Place();
    }

    /// <summary>
    /// The scroll of an arrow's click in pixels (the quest list's row height).
    /// </summary>
    public float Step { get; set; } = 20f;

    /// <summary>
    /// The bar takes input.
    /// </summary>
    public bool Enabled { get; set; }

    UiButton? Member(UiBuilder ui, UiElement e, string name)
    {
        var m = e.Child(name);
        if (!m.Exists) m = e.Child(name.ToLowerInvariant());
        if (!m.Exists) return null;
        var b = (UiButton)ui.Build(m, this, Size, "button");
        var lower = e.Child(name.ToLowerInvariant());
        if (lower.Exists && !lower.Bool("visible", true)) b.Visible = false;
        return b;
    }

    void ScrollBy(float pixels)
    {
        if (!Enabled || target is null) return;
        target.ScrollVertical = Math.Max(0, target.ScrollVertical + (int)pixels);
    }

    void Drag(InputEvent ev)
    {
        if (!Enabled || target is null || throttle is null) return;
        if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) dragging = b.Pressed;
        else if (ev is InputEventMouseMotion m && dragging)
        {
            var bar = target.GetVScrollBar();
            float range = Size.Y - throttle.Size.Y;
            float span = (float)(bar.MaxValue - bar.Page - bar.MinValue);
            if (range > 0 && span > 0) target.ScrollVertical = Math.Max(0, target.ScrollVertical + (int)(m.Relative.Y / range * span));
        }
    }

    void Place()
    {
        if (target is null || throttle is null) return;
        var bar = target.GetVScrollBar();
        float span = (float)(bar.MaxValue - bar.Page - bar.MinValue);
        float t = span > 0 ? (float)((bar.Value - bar.MinValue) / span) : 0f;
        throttle.Position = new Vector2(throttle.Position.X, MathF.Floor(t * Math.Max(0, Size.Y - throttle.Size.Y)));
    }
}
