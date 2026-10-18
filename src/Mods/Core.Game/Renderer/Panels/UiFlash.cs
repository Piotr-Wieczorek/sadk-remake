using Godot;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// A flash (<c>nMenu::Flash</c>, a picture; <c>templates.xml &lt;goodFlashIcon&gt;</c>): a picture that pops up at
/// <c>maxScale</c> times its size when started and shrinks every frame towards <c>minScale</c>, then hides.
/// <list type="bullet">
/// <item><description><c>Create</c> S 0064b760: <c>minScale</c> 0, <c>maxScale</c> 1, the pulse 0, <c>scalePerFrame</c> 0.99
/// (the double S 007dee78).</description></item>
/// <item><description><c>LoadFromXml</c> S 0064b7b0: the picture's attributes, then <c>scalePerFrame</c>, <c>minScale</c>,
/// <c>maxScale</c>; the base size of its first child kept.</description></item>
/// <item><description><c>StartPulse</c> S 0064b740: shown, the pulse 1.</description></item>
/// <item><description><c>Update</c> S 0064b880, every frame while shown: scale = (<c>maxScale</c> − <c>minScale</c>) × pulse +
/// <c>minScale</c>; below 0.0001 the flash hides; its first child takes scale × the base size, aligned again; then pulse ×=
/// <c>scalePerFrame</c>. The decay is per drawn frame, as in the original (presentation only).</description></item>
/// </list>
/// The first child is taken to be the picture's shape with the flash's own size, kept centred in it [inferred: the child list
/// the loader reads (<c>+0x124</c>) was not resolved further].
/// </summary>
public sealed partial class UiFlash : Control, IUiWidget
{
    /// <summary>
    /// The widget kind the boxes build a flash as.
    /// </summary>
    public const string Kind = "flash";

    Control? shape;
    Vector2 baseSize;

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
        if (shape is not null) shape.SetAnchorsPreset(LayoutPreset.TopLeft);
        baseSize = Size;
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
        if (shape is not null)
        {
            shape.Size = baseSize * scale;
            shape.Position = (Size - shape.Size) * 0.5f;
        }
        Pulse = ScalePerFrame * Pulse;
    }
}
