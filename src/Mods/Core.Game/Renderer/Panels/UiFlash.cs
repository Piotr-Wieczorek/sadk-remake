using Godot;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// A flash (<c>nMenu::Flash</c>, a picture; <c>templates.xml &lt;goodFlashIcon&gt;</c>): a picture that pops up at
/// <c>maxScale</c> times its size when started and shrinks every frame towards <c>minScale</c>, then hides.
/// <list type="bullet">
/// <item><description><c>Create</c> S 0064b760: <c>minScale</c> 0, <c>maxScale</c> 1, the pulse 0, <c>scalePerFrame</c> 0.99
/// (the double S 007dee78).</description></item>
/// <item><description><c>LoadFromXml</c> S 0064b7b0: the picture's attributes, then <c>scalePerFrame</c>, <c>minScale</c>,
/// <c>maxScale</c>; the size of its front deployment kept as the base size.</description></item>
/// <item><description><c>StartPulse</c> S 0064b740: shown, the pulse 1.</description></item>
/// <item><description><c>Update</c> S 0064b880, every frame while shown: scale = (<c>maxScale</c> − <c>minScale</c>) × pulse +
/// <c>minScale</c>; below 0.0001 the flash hides; its front deployment takes scale × the base size
/// (<c>Deployment::SetSize</c> S 004bca30) and is aligned again in the parent by its own <c>alignx</c> / <c>aligny</c> and
/// offset (<c>Deployment::ApplyAlignment</c> S 004bc0b0); then pulse ×= <c>scalePerFrame</c>. The decay is per drawn frame,
/// as in the original (presentation only).</description></item>
/// </list>
/// The list both read (<c>Object +0x128</c>) is the widget's deployment stack, whose front is its own deployment
/// (<c>Object::GetFrontDeployment</c> S 00446cf0), so the flash resizes itself and its picture fills it [known].
/// </summary>
public sealed partial class UiFlash : Control, IUiWidget
{
    /// <summary>
    /// The widget kind the boxes build a flash as.
    /// </summary>
    public const string Kind = "flash";

    Control? shape;
    Vector2 baseSize, offset;
    string? alignX, alignY;

    /// <summary>
    /// <c>+0x288</c>.
    /// </summary>
    public float MinScale { get; private set; }

    /// <summary>
    /// <c>+0x28c</c>.
    /// </summary>
    public float MaxScale { get; private set; } = 1f;

    /// <summary>
    /// <c>+0x294</c>.
    /// </summary>
    public float ScalePerFrame { get; private set; } = 0.99f;

    /// <summary>
    /// <c>+0x290</c>: 1 when started, decaying by <see cref="ScalePerFrame"/> each frame.
    /// </summary>
    public float Pulse { get; private set; }

    /// <summary>
    /// The scale the last frame gave the picture.
    /// </summary>
    public float CurrentScale { get; private set; }

    public void Setup(UiBuilder ui, UiElement e)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        shape = ui.Shape(this, e.Child("shape"), e);
        // the picture fills the flash (UiSprite_RenderToOwnerRect S 004aa310 draws the shape in the owner's rectangle)
        if (shape is not null) shape.SetAnchorsPreset(LayoutPreset.FullRect);
        baseSize = Size;
        alignX = e.DeploymentAttr("alignx");
        alignY = e.DeploymentAttr("aligny");
        offset = e.DeploymentPair("offset") ?? Vector2.Zero;
        ScalePerFrame = e.Float("scalePerFrame", ScalePerFrame);
        MinScale = e.Float("minScale", MinScale);
        MaxScale = e.Float("maxScale", MaxScale);
        // the pulse is 0 from Create: the first update hides the flash (scale minScale = 0 in the shipped template)
        Step();
    }

    /// <summary>
    /// <c>StartPulse</c> S 0064b740.
    /// </summary>
    public void Start()
    {
        Visible = true;
        Pulse = 1f;
    }

    public override void _Process(double delta) => Step();

    /// <summary>
    /// One frame of <c>Update</c> S 0064b880.
    /// </summary>
    public void Step()
    {
        if (!Visible) return;
        float scale = (MaxScale - MinScale) * Pulse + MinScale;
        CurrentScale = scale;
        if (scale < 0.0001f) Visible = false;
        Size = baseSize * scale;
        Realign();
        Pulse = ScalePerFrame * Pulse;
    }

    /// <summary>
    /// <c>Deployment::ApplyAlignment</c> S 004bc0b0 with the flash's own alignment, against its parent's current size: per axis
    /// left/top the offset, centre (parent − own) × 0.5 + offset, right/bottom parent − own + offset; an axis without an
    /// alignment keeps its position. The parent's resize runs it too (<c>Object::NotifySizeChanged</c> S 004a0720 → the child's
    /// <c>RefreshLayout</c> → <c>Deployment::Relayout</c> S 004bc870).
    /// </summary>
    public void Realign()
    {
        var parent = GetParent() is Control p ? p.Size : Vector2.One;
        var pos = Position;
        float x = alignX switch
        {
            "left" => offset.X,
            "center" => (parent.X - Size.X) * 0.5f + offset.X,
            "right" => parent.X - Size.X + offset.X,
            _ => pos.X,
        };
        float y = alignY switch
        {
            "top" => offset.Y,
            "center" => (parent.Y - Size.Y) * 0.5f + offset.Y,
            "bottom" => parent.Y - Size.Y + offset.Y,
            _ => pos.Y,
        };
        Position = new Vector2(x, y);
    }
}
