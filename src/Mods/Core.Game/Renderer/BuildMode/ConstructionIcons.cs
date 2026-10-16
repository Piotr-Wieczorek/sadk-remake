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
    /// 8 = base 0 + 8): the original's table, kept.
    /// </summary>
    public static int IconIndex(uint flags)
    {
        if (flags == 0) return -1;
        int b;
        if ((flags & 0x04) != 0) b = 0;
        else if ((flags & 0x02) != 0) b = 1;
        else if ((flags & 0x01) != 0) b = 2;
        else if ((flags & 0x08) != 0) b = 3;
        else if ((flags & 0x10) != 0) b = 4;
        else return 16;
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
    /// <c>Building_TypeFitsConstructionFlags</c> S 0052e510 (properties-data.md §3.6): a type with the military bit (0x40)
    /// needs a cell with it; otherwise the type fits when its size mask and the cell's flags share one of the six low bits.
    /// </summary>
    public static bool TypeFits(uint cellFlags, int size)
    {
        if ((size & 0x40) != 0 && (cellFlags & 0x40) == 0) return false;
        return (cellFlags & (uint)size & 0x3f) != 0;
    }
}
