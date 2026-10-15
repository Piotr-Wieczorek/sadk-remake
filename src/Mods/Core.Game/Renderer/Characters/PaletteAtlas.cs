using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Where the blocks of a palette atlas go and which are free (docs/remake/renderer.md §9; animation-models.md §3.15 part
/// 5): blocks of 16 × 16 texels in an atlas of <c>side</c> blocks per row and column, handed out in the original's packing
/// order for equal blocks (<c>CTextureAtlas::InsertNode</c> S 004ee1d0, the binary split: the first row left to right,
/// then alternately a column and a row of the rest), and given back when a settler goes, which the original never does
/// (its atlas holds 4096 palettes over a scene's life; the remake's holds 4096 at once). Plain C#.
/// </summary>
public sealed class PaletteBlocks
{
    readonly int side;
    readonly List<(int X, int Y)> order;
    readonly SortedSet<int> free = new();
    int next;

    /// <param name="side">blocks per row and column (1024 / 16 = 64 for the original's atlas)</param>
    public PaletteBlocks(int side)
    {
        this.side = side;
        order = PackingOrder(side);
    }

    public int Capacity => side * side;

    /// <summary>
    /// Blocks in use.
    /// </summary>
    public int Used => next - free.Count;

    /// <summary>
    /// A free block (the earliest freed one first, else the next of the packing order), or null when the atlas is full.
    /// </summary>
    public (int X, int Y)? Take()
    {
        if (free.Count > 0)
        {
            int i = free.Min;
            free.Remove(i);
            return order[i];
        }
        if (next >= order.Count) return null;
        return order[next++];
    }

    /// <summary>
    /// Gives a block back.
    /// </summary>
    public void Give((int X, int Y) block)
    {
        int i = block.Y >= 0 && block.X >= 0 ? IndexOf(block) : -1;
        if (i < 0 || i >= next) throw new ArgumentException($"block {block} was not handed out");
        if (!free.Add(i)) throw new ArgumentException($"block {block} is free already");
    }

    int IndexOf((int X, int Y) block) => order.IndexOf(block);

    /// <summary>
    /// The order in which the original's binary split packs equal square images into a square atlas of
    /// <paramref name="side"/> × <paramref name="side"/> of them: a free node larger than the image is split once across its
    /// longer leftover, the left or top part keeping exactly the image's width or height; the search is depth-first, first
    /// child first. For the 64 × 64 atlas: palettes 0..63 along the top row, then palette 64 at (0, 1) going down, palette
    /// 127 at (1, 1) going right, ... (animation-models.md §3.15 part 5, derived from the split rule).
    /// </summary>
    public static List<(int X, int Y)> PackingOrder(int side)
    {
        var result = new List<(int, int)>();
        // a node: a rectangle (x, y, w, h) in blocks; leaves are placed images or free rectangles
        var root = new Node(0, 0, side, side);
        while (Insert(root) is { } placed) result.Add(placed);
        return result;
    }

    sealed class Node(int x, int y, int w, int h)
    {
        public readonly int X = x, Y = y, W = w, H = h;
        public Node? A, B;
        public bool Used, Full;
    }

    // CTextureAtlas::InsertNode for a 1 × 1 image: split the node across its longer leftover, the first child keeps the
    // image's width (vertical cut) or height (horizontal cut)
    static (int, int)? Insert(Node n)
    {
        if (n.Full) return null;
        if (n.A is not null)
        {
            var r = Insert(n.A) ?? Insert(n.B!);
            // a subtree without room is not searched again (the result is the same, the search shorter)
            if (r is null) n.Full = true;
            return r;
        }
        if (n.Used || n.W < 1 || n.H < 1) return null;
        if (n.W == 1 && n.H == 1)
        {
            n.Used = true;
            return (n.X, n.Y);
        }
        int dw = n.W - 1, dh = n.H - 1;
        if (dw > dh)
        {
            n.A = new Node(n.X, n.Y, 1, n.H);
            n.B = new Node(n.X + 1, n.Y, n.W - 1, n.H);
        }
        else
        {
            n.A = new Node(n.X, n.Y, n.W, 1);
            n.B = new Node(n.X, n.Y + 1, n.W, n.H - 1);
        }
        return Insert(n.A);
    }
}

/// <summary>
/// The settlers' palette atlas (renderer.md §9; animation-models.md §3.15 part 5): a 1024 × 1024 RGBA8 texture of 16 × 16
/// blocks, one block per settler (row = slot, column = shade, column 0 the darkest), drawn when the settler is added and
/// freed when it goes. Changes reach the GPU once per frame (<see cref="Flush"/>), the whole texture in one upload.
/// </summary>
public sealed class PaletteAtlas
{
    /// <summary>
    /// The atlas side in texels (<c>CCharacterMgr::LoadFromXml</c> S 00695130).
    /// </summary>
    public const int Size = 1024;

    /// <summary>
    /// A palette's side in texels (<c>Palette256</c>, S 0050e4a0).
    /// </summary>
    public const int Block = 16;

    readonly Image image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgba8);
    readonly PaletteBlocks blocks = new(Size / Block);
    bool dirty;

    public ImageTexture Texture { get; }

    public int Used => blocks.Used;
    public int Capacity => blocks.Capacity;

    public PaletteAtlas()
    {
        Texture = ImageTexture.CreateFromImage(image);
    }

    /// <summary>
    /// Places a palette (256 ARGB colours, row = slot); returns its block, or null when the atlas is full.
    /// </summary>
    public (int X, int Y)? Add(uint[] palette)
    {
        if (blocks.Take() is not { } b) return null;
        for (int row = 0; row < Block; row++)
            for (int col = 0; col < Block; col++)
            {
                uint c = palette[row * Block + col];
                image.SetPixel(b.X * Block + col, b.Y * Block + row,
                    Color.Color8((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24)));
            }
        dirty = true;
        return b;
    }

    /// <summary>
    /// Frees a palette's block (its texels stay until the block is reused).
    /// </summary>
    public void Remove((int X, int Y) block) => blocks.Give(block);

    /// <summary>
    /// Uploads the atlas when palettes were added since the last call.
    /// </summary>
    public void Flush()
    {
        if (!dirty) return;
        dirty = false;
        Texture.Update(image);
    }
}
