using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// What the build overlay draws, decided without the rendering server (<see cref="BuildOverlayLayer"/> only carries the
/// decisions out; sadk-resurrected docs/sim/rendering.md §3.14): the map cut into terrain blocks of 4 × 4 cells, each with the
/// icons of its cells as last read from the construction flags, a mark when a cell of it is to be read again, and the
/// picture its rendering-server instance holds: the icons last uploaded (<see cref="Uploaded"/>), how many of them are drawn
/// (<see cref="VisibleInstances"/>) and whether the instance is visible (<see cref="Visible"/>).
/// <para>
/// The original reads every visible cell's flags in every frame (<c>RenderBuildPlacementOverlay</c> S 00688c40 hands each
/// visible terrain block to <c>AddCellsInRect</c> S 006b36d0, which asks <c>ConstructionMap::GetCellFlags</c> S 00675740 and
/// places the quad at <c>TerrainGrid::CellToWorldPos</c> S 00687790), so what it draws is always the flags and the ground of
/// that frame. The remake keeps a block's picture until something it depends on changes and reads the block again then: its
/// cells' flags (<c>MapChanged(ConstructionFlags)</c>, <see cref="Note"/>), the ground under them (<c>MapChanged(Heights)</c>,
/// <see cref="RefreshVertices"/>: the icons stand on it), the cursor's cell (skipped, <see cref="Excluded"/>), the flags'
/// source. A read that finds no icon draws none of the instance's old ones, and a block is visible exactly while the overlay
/// is drawn and the block has icons (<see cref="Shows"/>), also after a fade (<see cref="Alpha"/>); so the drawn icons
/// (<see cref="Drawn"/>) are those the original draws in the same frame.
/// </para>
/// </summary>
public sealed class BuildOverlayBlocks
{
    const int BlockCells = MapGeometry.BlockCells;

    /// <summary>
    /// One icon: the cell and the icon's index (<see cref="ConstructionIcons.IconIndex"/>).
    /// </summary>
    public readonly record struct Icon(MapPos Cell, int Index);

    sealed class Block
    {
        public readonly List<Icon> Icons = new();
        public readonly List<Icon> Uploaded = new();
        public int VisibleInstances;
        public bool Visible;
        public bool Dirty = true;
    }

    readonly Block[] blocks;
    Func<MapPos, uint>? flags;
    MapPos excluded = MapPos.None;
    float alpha;

    /// <param name="width">the map's width in cells</param>
    /// <param name="height">the map's height in cells</param>
    public BuildOverlayBlocks(int width, int height)
    {
        Width = width;
        Height = height;
        BlocksX = (width + BlockCells - 1) / BlockCells;
        BlocksY = (height + BlockCells - 1) / BlockCells;
        blocks = new Block[BlocksX * BlocksY];
        for (int i = 0; i < blocks.Length; i++) blocks[i] = new Block();
    }

    public int Width { get; }
    public int Height { get; }
    public int BlocksX { get; }
    public int BlocksY { get; }

    /// <summary>
    /// The number of blocks (<see cref="BlocksX"/> · <see cref="BlocksY"/>); block <c>i</c> is column <c>i % BlocksX</c>, row
    /// <c>i / BlocksX</c>.
    /// </summary>
    public int Count => blocks.Length;

    /// <summary>
    /// The looks of the match's placement classes, which pick a cell's icon; null: the base game's classes alone. A new set marks
    /// every block.
    /// </summary>
    public PlotLookSet? Looks
    {
        get => looks;
        set
        {
            if (ReferenceEquals(looks, value)) return;
            looks = value;
            MarkAll();
        }
    }

    PlotLookSet? looks;

    /// <summary>
    /// The construction flags of a cell for the player whose overlay this is, or null: no icons. A new source marks every
    /// block.
    /// </summary>
    public Func<MapPos, uint>? Flags
    {
        get => flags;
        set
        {
            flags = value;
            MarkAll();
        }
    }

    /// <summary>
    /// The cell drawn without an icon (the cursor's cell: the original passes its cursor object to the overlay and
    /// <c>AddCellsInRect</c> S 006b36d0 skips that object's cell), or <see cref="MapPos.None"/>. A change marks the old and the
    /// new cell's block.
    /// </summary>
    public MapPos Excluded
    {
        get => excluded;
        set
        {
            if (excluded == value) return;
            Mark(excluded);
            excluded = value;
            Mark(excluded);
        }
    }

    /// <summary>
    /// The overlay colour's alpha (the info map's fade); the original draws the overlay only while it is above 0
    /// (S 00688c40). Every block's <see cref="Visible"/> follows it at once.
    /// </summary>
    public float Alpha
    {
        get => alpha;
        set
        {
            alpha = value;
            for (int i = 0; i < blocks.Length; i++) blocks[i].Visible = Shows(i);
        }
    }

    /// <summary>
    /// The icons of all blocks as last read (shown or not).
    /// </summary>
    public int Icons { get; private set; }

    /// <summary>
    /// The blocks over a rectangle of cells (clamped to the map) are read again.
    /// </summary>
    public void Refresh(GridRect cells)
    {
        if (cells.IsEmpty) return;
        int x0 = Math.Max(cells.X0, 0), y0 = Math.Max(cells.Y0, 0);
        int x1 = Math.Min(cells.X1, Width - 1), y1 = Math.Min(cells.Y1, Height - 1);
        if (x0 > x1 || y0 > y1) return;
        for (int by = y0 / BlockCells; by <= y1 / BlockCells; by++)
            for (int bx = x0 / BlockCells; bx <= x1 / BlockCells; bx++)
                blocks[by * BlocksX + bx].Dirty = true;
    }

    /// <summary>
    /// A map change of a published tick record: the player's construction flags (or every player's, −1) over a rectangle
    /// mark its blocks, a re-initialised map every block; the ground's changes reach the overlay through the renderer
    /// (<see cref="RefreshVertices"/>).
    /// </summary>
    public void Note(MapChanged e, int player)
    {
        if (e.Layer == MapLayer.Reinitialised) MarkAll();
        else if (e.Layer == MapLayer.ConstructionFlags && (e.Player == player || e.Player < 0)) Refresh(e.Rect);
    }

    /// <summary>
    /// The ground changed over an inclusive rectangle of grid vertices (the drawn surface's rectangle of a
    /// <see cref="MapChange"/> of <see cref="MapLayer.Heights"/>): the blocks of the cells whose centre vertex (the sample
    /// vertex, <c>(4x + 2(y &amp; 1), 4y)</c>) lies in it or next to it are read again, so that their icons stand on the new
    /// ground (the original places them at <c>CellToWorldPos</c> S 00687790 in every frame).
    /// </summary>
    public void RefreshVertices(GridRect vertices)
    {
        if (vertices.IsEmpty) return;
        Refresh(new GridRect((vertices.X0 - 2) / 4, vertices.Y0 / 4, (vertices.X1 + 3) / 4, (vertices.Y1 + 3) / 4));
    }

    /// <summary>
    /// Every block is read again.
    /// </summary>
    public void MarkAll()
    {
        foreach (var b in blocks) b.Dirty = true;
    }

    void Mark(MapPos c)
    {
        if (c.IsNone || c.X < 0 || c.Y < 0 || c.X >= Width || c.Y >= Height) return;
        blocks[c.Y / BlockCells * BlocksX + c.X / BlockCells].Dirty = true;
    }

    /// <summary>
    /// Whether a block is to be read again.
    /// </summary>
    public bool IsDirty(int block) => blocks[block].Dirty;

    /// <summary>
    /// Reads a block again and decides its instance's picture. The cells as <c>AddCellsInRect</c> S 006b36d0 walks them (rows
    /// up in y, each row up in x): the cursor's cell skipped, a cell with flags 0 skipped (S 006b36d0's <c>cellFlags != 0</c>),
    /// every other cell's icon. With icons they are the instance's new buffer (<see cref="Uploaded"/>, all drawn); without, the
    /// instance draws none of its old buffer (<see cref="VisibleInstances"/> 0). <see cref="Visible"/> is <see cref="Shows"/>.
    /// Clears the block's mark; returns true when the buffer is to be uploaded.
    /// </summary>
    public bool Read(int block)
    {
        var b = blocks[block];
        b.Dirty = false;
        Icons -= b.Icons.Count;
        b.Icons.Clear();
        if (flags is { } source)
        {
            int bx = block % BlocksX, by = block / BlocksX;
            for (int y = by * BlockCells; y < Math.Min(Height, (by + 1) * BlockCells); y++)
                for (int x = bx * BlockCells; x < Math.Min(Width, (bx + 1) * BlockCells); x++)
                {
                    var c = new MapPos(x, y);
                    if (c == excluded) continue;
                    int index = ConstructionIcons.IconIndex(source(c), looks);
                    if (index >= 0) b.Icons.Add(new Icon(c, index));
                }
        }
        Icons += b.Icons.Count;
        bool upload = b.Icons.Count > 0;
        if (upload)
        {
            b.Uploaded.Clear();
            b.Uploaded.AddRange(b.Icons);
        }
        b.VisibleInstances = b.Icons.Count;
        b.Visible = Shows(block);
        return upload;
    }

    /// <summary>
    /// The icons of a block as last read.
    /// </summary>
    public IReadOnlyList<Icon> IconsOf(int block) => blocks[block].Icons;

    /// <summary>
    /// The icons the block's instance was last given (its buffer, in the cells' order).
    /// </summary>
    public IReadOnlyList<Icon> Uploaded(int block) => blocks[block].Uploaded;

    /// <summary>
    /// How many of the uploaded icons the block's instance draws.
    /// </summary>
    public int VisibleInstances(int block) => blocks[block].VisibleInstances;

    /// <summary>
    /// Whether the block's instance is visible.
    /// </summary>
    public bool Visible(int block) => blocks[block].Visible;

    /// <summary>
    /// The visibility rule: while the overlay is drawn (<see cref="Alpha"/> above 0, S 00688c40) and the block has icons. A
    /// block whose icons all went stays hidden whatever the alpha.
    /// </summary>
    public bool Shows(int block) => alpha > 0 && blocks[block].Icons.Count > 0;

    /// <summary>
    /// The icons drawn now: of every visible block, the first <see cref="VisibleInstances"/> of its uploaded icons.
    /// </summary>
    public IEnumerable<Icon> Drawn()
    {
        foreach (var b in blocks)
            if (b.Visible)
                for (int i = 0; i < Math.Min(b.VisibleInstances, b.Uploaded.Count); i++) yield return b.Uploaded[i];
    }
}
