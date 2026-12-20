using Godot;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The construction-place icons of the build overlay (sadk-resurrected docs/sim/rendering.md §3.14): which icon a cell's
/// construction flags choose, and where that icon lies in the atlas. Plain arithmetic, the original's executable constants.
/// <para>
/// <c>ConstructionMapRenderer::AddCellsInRect</c> S 006b36d0 picks an index from the flags (<see cref="IconIndex"/>), the table
/// <c>g_ConstructionMapIconTable</c> (17 floats, filled by S 007cad30) turns it into one float whose fraction is the column's u
/// offset and whose integer part the row, and <c>infomap_shader.fx</c> splits it again:
/// <c>u += frac(w)</c>, <c>v += (w − frac(w)) · 88 / 1024</c>. The quad's own UVs start at (16, 808) and span 88 × 88 pixels of a
/// 1024 × 1024 atlas (S 007cacc0, S 007cacf0, S 007cad10; the size S 00881e70). The shipped <c>ui_ingame3.dds</c> holds there,
/// row 0: large, medium, small, mine, harbour with a flag ring; large, medium, small with crossed swords (military); large,
/// medium, small with swords and flag; row 1: large, medium, small, mine, harbour, flag.
/// </para>
/// <para>
/// The cursor's cell carries the same icon, highlighted (<see cref="CursorPixels"/>), drawn by the game cursor instead of the
/// overlay, in and out of info-map mode (<c>nGame::Cursor::UpdateCellMarker</c> S 007885e0).
/// </para>
/// </summary>
public static class ConstructionIcons
{
    /// <summary>
    /// The entries of <c>g_ConstructionMapIconTable</c> S 0088da78.
    /// </summary>
    public const int Count = 17;

    /// <summary>
    /// The icons per atlas row: S 007cad30 fills entries 0..10 with <c>k · step</c> and 11..16 with <c>(k − 11) · step + 1</c>.
    /// </summary>
    public const int FirstRow = 11;

    /// <summary>
    /// The atlas the overlay binds (<c>CreateResources</c> S 006b3870): an executable constant, an original reference.
    /// </summary>
    public const string Atlas = @"[data]\map\textures\ui_ingame3.dds";

    /// <summary>
    /// The atlas size the UV constants are divided by (S 00881e70, S 00881e74: 1024.0).
    /// </summary>
    public const float AtlasSize = 1024f;

    /// <summary>
    /// The first icon's top left corner in atlas pixels (S 007cacc0: 16 / 1024 and 808 / 1024).
    /// </summary>
    public static Vector2 Origin => new(16, 808);

    /// <summary>
    /// One icon's extent in atlas pixels (S 007cacf0 and S 007cad10: 88 / 1024; the shader's row step 88 / 1024).
    /// </summary>
    public const float IconPixels = 88f;

    /// <summary>
    /// The icon index of a cell's construction flags, or −1 for flags 0 (no icon): base 0 when a large building fits (0x4),
    /// else 1 medium (0x2), 2 small (0x1), 3 mine (0x8), 4 harbour (0x10); then +0 with only the flag bit (0x20), +5 with
    /// only the military bit (0x40), +8 with both, +11 with neither; 16 when none of the five base bits is set (a flag
    /// only, or the military bit alone), whatever the modifiers (S 006b36d0). The modifier ranges overlap (base 3 + 5 is
    /// 8 = base 0 + 8): the original's table, kept. The base is the placement classes' (<see cref="PlotLookSet.Icon"/>, the
    /// lowest icon of the cell's classes; <paramref name="looks"/> null: the base game's classes alone, the order above).
    /// </summary>
    public static int IconIndex(uint flags, PlotLookSet? looks = null)
    {
        if (flags == 0) return -1;
        int b = (looks ?? PlotLooks.For(null)).Icon(flags);
        if (b is < 0 or > 4) return 16;
        bool flag = (flags & 0x20) != 0, military = (flags & 0x40) != 0;
        return b + (flag && military ? 8 : military ? 5 : flag ? 0 : 11);
    }

    /// <summary>
    /// The table entry of an icon (S 007cad30): the column times the step, plus 1 on the second row. The step is
    /// <c>88 / 1024</c> in single precision, as the original computes it.
    /// </summary>
    public static float TableEntry(int index)
    {
        float step = IconPixels / AtlasSize;
        var (column, row) = Cell(index);
        return row == 0 ? step * column : step * column + 1f;
    }

    /// <summary>
    /// The atlas column and row of an icon.
    /// </summary>
    public static (int Column, int Row) Cell(int index)
    {
        if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index), index, "an icon index is 0..16");
        return index < FirstRow ? (index, 0) : (index - FirstRow, 1);
    }

    /// <summary>
    /// An icon's rectangle in atlas pixels.
    /// </summary>
    public static Rect2 Pixels(int index)
    {
        var (column, row) = Cell(index);
        return new Rect2(Origin.X + column * IconPixels, Origin.Y + row * IconPixels, IconPixels, IconPixels);
    }

    /// <summary>
    /// The cursor's icon (<c>nGame::Cursor::UpdateCellMarker</c> S 007885e0): the same index as the overlay's, taken from the
    /// two highlighted rows above the overlay's (the glowing pictures of <c>[data]\gfx\ui_ingame3.dds</c>): the table entry
    /// plus <c>16 / 1024</c> (S 008352e0), its whole part the row, its fraction the column's u; v <c>0.625 + row · 88 / 1024</c>
    /// (S 008352d8, S 00835328), 88 × 88 pixels. The overlay leaves the cursor's cell out (S 006b36d0) and the cursor draws
    /// this one there instead.
    /// </summary>
    public static Vector2 CursorOrigin => new(16, 640);

    /// <summary>
    /// The texture of the cursor's icon, a UI texture (<c>"ui_ingame3.dds"</c> through the UI resource manager, S 007885e0).
    /// </summary>
    public const string CursorAtlas = "game/gfx/ui_ingame3.dds";

    /// <summary>
    /// The cursor icon's quad in world units: 3.5 wide (<c>UnitX · 0.5 · 3.5</c> either side) and 3.5 high
    /// (<c>(0, 1, 0) · 3.5</c>), S 007885e0 with the constants S 007d877c (0.5), S 007e6954 (3.5).
    /// </summary>
    public const float CursorWorldSize = 3.5f;

    /// <summary>
    /// The cursor icon's rectangle in atlas pixels.
    /// </summary>
    public static Rect2 CursorPixels(int index)
    {
        var (column, row) = Cell(index);
        return new Rect2(CursorOrigin.X + column * IconPixels, CursorOrigin.Y + row * IconPixels, IconPixels, IconPixels);
    }

    /// <summary>
    /// The cursor icon's screen rectangle from its projected corners (S 007885e0): the quad's bottom left
    /// <paramref name="bottomLeft"/>, bottom right <paramref name="bottomRight"/> and top right <paramref name="topRight"/> (the
    /// corners <c>∓1.75</c> along the camera's right axis, the top ones 3.5 along its up axis, from the cell's world point).
    /// The original takes x and the width from the bottom edge, the height from the right edge, and puts the top that height
    /// above the bottom left corner.
    /// </summary>
    public static Rect2 CursorScreenRect(Vector2 bottomLeft, Vector2 bottomRight, Vector2 topRight)
    {
        float height = bottomRight.Y - topRight.Y;
        return new Rect2(bottomLeft.X, bottomLeft.Y - height, bottomRight.X - bottomLeft.X, height);
    }

    /// <summary>
    /// <c>Building_TypeFitsConstructionFlags</c> S 0052e510 (properties-data.md §3.6): a type with the military bit (0x40)
    /// needs a cell with it; otherwise the type fits when its size mask and the cell's flags share one of the six low bits (or a
    /// mod's placement class bit above them: <see cref="Core.Game.Map.PlacementClassSet.FitsFlags"/>).
    /// </summary>
    public static bool TypeFits(uint cellFlags, int size) => Core.Game.Map.PlacementClassSet.FitsFlags(cellFlags, size);
}
