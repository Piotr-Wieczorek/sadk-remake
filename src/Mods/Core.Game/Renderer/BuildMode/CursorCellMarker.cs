using Godot;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The game cursor's cell marker in normal mode (<c>nGame::Cursor::UpdateCellMarker</c> S 007885e0, called every frame by
/// <c>nGame::Cursor::Update</c> S 0078a2b0 from <c>nGame::System::Render</c> S 007835d0; camera-input-cutscenes.md, cell marker):
/// the highlighted construction icon of the cell under the mouse (<see cref="ConstructionIcons.CursorPixels"/>), a UI picture
/// (the cursor's <c>cellMarker</c>) laid over the projection of a camera-facing quad 3.5 world units wide and high standing on
/// the cell's point. It is the cursor's, not the info map's: it shows whether or not info-map mode is on, and the overlay
/// leaves the cell out (S 006b36d0). Nothing is drawn when the cell's construction flags are 0, the point is not in front of
/// the camera, or a building is under the mouse (<c>PickVisibleEntityAtMouse</c>; the remake has no ray pick against the
/// drawn models, so it does not test that).
/// <para>
/// It lies under the HUD's widgets (in the first child of the HUD root): the original draws it while the world renders,
/// before the UI tree.
/// </para>
/// </summary>
public sealed partial class CursorCellMarker : TextureRect
{
    readonly Texture2D? atlas;
    int shown = -1;

    public CursorCellMarker() { }

    /// <param name="atlas">the UI texture <see cref="ConstructionIcons.CursorAtlas"/>, or null (nothing is drawn)</param>
    public CursorCellMarker(Texture2D? atlas)
    {
        this.atlas = atlas;
        Name = "CursorCellMarker";
        MouseFilter = MouseFilterEnum.Ignore;
        ExpandMode = ExpandModeEnum.IgnoreSize;
        StretchMode = StretchModeEnum.Scale;
        Visible = false;
    }

    /// <summary>
    /// The icon shown, −1 for none.
    /// </summary>
    public int Icon => Visible ? shown : -1;

    /// <summary>
    /// Shows icon <paramref name="index"/> (−1 hides it) on the point <paramref name="ground"/>, as
    /// <paramref name="camera"/> sees it.
    /// </summary>
    public void Show(Camera3D? camera, Vector3 ground, int index)
    {
        if (index < 0 || atlas is null || camera is null || camera.IsPositionBehind(ground))
        {
            Visible = false;
            return;
        }
        // the corners in the camera's basis (the view matrix's rotation, S 007885e0 reads it at CGraphicDevice + 0x1f8)
        var b = camera.GlobalBasis;
        var right = b.X * (ConstructionIcons.CursorWorldSize * 0.5f);
        var up = b.Y * ConstructionIcons.CursorWorldSize;
        var rect = ConstructionIcons.CursorScreenRect(camera.UnprojectPosition(ground - right), camera.UnprojectPosition(ground + right),
                                                      camera.UnprojectPosition(ground + right + up));
        if (shown != index || Texture is null)
        {
            shown = index;
            Texture = new AtlasTexture { Atlas = atlas, Region = ConstructionIcons.CursorPixels(index), FilterClip = true };
        }
        Position = rect.Position;
        Size = rect.Size;
        Visible = true;
    }
}
