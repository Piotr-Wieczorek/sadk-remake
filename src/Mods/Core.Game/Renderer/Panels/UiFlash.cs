using Godot;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// A flash (<c>nMenu::Flash</c>, a picture; <c>templates.xml &lt;goodFlashIcon&gt;</c>): a picture that pops up at
/// <c>maxScale</c> times its size when started and shrinks every frame towards <c>minScale</c>, then hides.
/// <list type="bullet">
/// <item><description><c>Create</c> S 0064b760: <c>minScale</c> 0, <c>maxScale</c> 1, the pulse 0, <c>scalePerFrame</c> 0.99
/// (the double S 007dee78).</description></item>
/// <item><description><c>LoadFromXml</c> S 0064b7b0: the picture's attributes, then <c>scalePerFrame</c>, <c>minScale</c>,
/// <c>maxScale</c>; the flash's own layout size kept as its base size.</description></item>
/// <item><description><c>StartPulse</c> S 0064b740: shown, the pulse 1.</description></item>
/// <item><description><c>Update</c> S 0064b880, every frame while shown: scale = (<c>maxScale</c> − <c>minScale</c>) × pulse +
/// <c>minScale</c>; below 0.0001 the flash hides; the flash itself takes scale × the base size
/// (<c>Deployment::SetSize</c> S 004bca30) and is aligned again in its parent by its own <c>alignx</c> / <c>aligny</c> and
/// offset (<c>Deployment::ApplyAlignment</c> S 004bc0b0, <see cref="Align"/>); then pulse ×= <c>scalePerFrame</c>. The decay
/// is per drawn frame, as in the original (presentation only).</description></item>
/// </list>
/// [known] The list both read (S 0064b807: <c>[this + 0x124]</c> on the loader's face, the object's <c>+0x12c</c>) is the
/// widget's deployment list, whose front is its own deployment (<c>Object::GetFrontDeployment</c> S 00446cf0; the same list
/// <c>Object::LoadFromXml</c> S 004a76c0 fills), so the flash's bounds grow with it (1.5 × 62 × 54 for <c>goodFlashIcon</c>)
/// and its picture fills it as any picture's does.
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
        if (shape is not null) shape.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        baseSize = Size;
        // an unknown word leaves the value the layers before gave (Deployment::LoadFromXml S 004bcb80)
        alignX = e.DeploymentWord("alignx", UiElement.AlignXWords);
        alignY = e.DeploymentWord("aligny", UiElement.AlignYWords);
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
    /// One axis of <c>Deployment::ApplyAlignment</c> S 004bc0b0 by the layout's word: left (top) the offset, <c>center</c>
    /// (parent − own) × 0.5 + offset, right (bottom) parent − own + offset; any other word or none keeps the place.
    /// <c>Deployment::LoadFromXml</c> S 004bcb80 reads <c>alignx</c> as none/left/center/right and <c>aligny</c> as
    /// none/top/center/bottom (codes 0..3, <c>__stricmp</c>, so without regard to case); <paramref name="vertical"/> picks the
    /// axis's words.
    /// </summary>
    public static float Align(string? align, float current, float parent, float own, float offset, bool vertical = false)
    {
        bool Is(string word) => string.Equals(align, word, System.StringComparison.OrdinalIgnoreCase);
        if (Is(vertical ? "top" : "left")) return offset;
        if (Is("center")) return (parent - own) * 0.5f + offset;
        if (Is(vertical ? "bottom" : "right")) return parent - own + offset;
        return current;
    }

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
    /// <c>Deployment::ApplyAlignment</c> S 004bc0b0 with the flash's own alignment and offset (<see cref="Align"/>), against its
    /// parent's current size (1 × 1 without a parent). The parent's resize runs it too (<c>Object::NotifySizeChanged</c> S 004a0720 → the child's
    /// <c>RefreshLayout</c> → <c>Deployment::Relayout</c> S 004bc870).
    /// </summary>
    public void Realign()
    {
        // no parent: the parent size 1.0 (ApplyAlignment S 004bc0b0)
        var parent = GetParent() is Control p ? p.Size : Vector2.One;
        Position = new Vector2(Align(alignX, Position.X, parent.X, Size.X, offset.X), Align(alignY, Position.Y, parent.Y, Size.Y, offset.Y, vertical: true));
    }
}
