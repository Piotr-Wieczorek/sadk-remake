using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// The minimap's pictures painted on the CPU, as RGBA bytes at the original's resolutions (hud-panels.md §2.7, §3.7): the map
/// picture's exploration mask (<see cref="Mask"/>) is <see cref="BaseSize"/> × <see cref="BaseSize"/> (512 × 512, whatever the
/// map's size: <c>MiniMap::Create</c> S 005f3be0 <c>CreateTexture(name, 512, 512, hasAlpha = 0, 1)</c>), overlay 0 the territory
/// (<see cref="Territory"/>) and overlay 1 the buildings (<see cref="Objects"/>) are <see cref="OverlaySize"/> ×
/// <see cref="OverlaySize"/> (256 × 256, <c>CreateTexture(name, 0x100, 0x100, 1, 0)</c>). Every pixel samples one cell:
/// pixel <c>(col, row)</c> is the cell <c>x = ⌊col · W / size⌋</c>, <c>y = (H − 1) − ⌊row · H / size⌋</c> (<see cref="CellX"/>,
/// <see cref="CellY"/>; the same truncating expressions in S 005f3fc0, S 005f4390 and S 005f16d0): row 0 holds the far side of
/// the map (the largest y), as the original maps a cell to the texture's <c>(x / W, 1 − y / H)</c> (<c>MapCellToViewPos</c>
/// S 005f20c0). A map smaller than a picture shows each cell on several pixels, a larger one skips cells.
/// <para>
/// The pictures are painted for a rectangle of cells (<see cref="PaintMask"/>, <see cref="PaintTerritory"/>) or whole
/// (<see cref="PaintObjects"/>) at a capture, never per frame. The map picture itself is the scene drawn from above
/// (<see cref="MinimapOverview"/>); the mask goes over it.
/// </para>
/// </summary>
public sealed class MinimapPixels
{
    /// <summary>
    /// The map picture's side in pixels (S 005f3be0).
    /// </summary>
    public const int DefaultBaseSize = 512;

    /// <summary>
    /// The overlays' side in pixels (S 005f3be0).
    /// </summary>
    public const int DefaultOverlaySize = 256;

    /// <summary>
    /// The map's width in cells.
    /// </summary>
    public int MapWidth { get; }

    /// <summary>
    /// The map's height in cells.
    /// </summary>
    public int MapHeight { get; }

    /// <summary>
    /// The map picture's side in pixels.
    /// </summary>
    public int BaseSize { get; }

    /// <summary>
    /// The overlays' side in pixels.
    /// </summary>
    public int OverlaySize { get; }

    /// <summary>
    /// The map picture's exploration mask, RGBA: opaque black on unexplored cells, clear elsewhere (<see cref="MaskPixel"/>).
    /// </summary>
    public byte[] Mask { get; }

    /// <summary>
    /// Overlay 0, the territory.
    /// </summary>
    public byte[] Territory { get; }

    /// <summary>
    /// Overlay 1, the buildings.
    /// </summary>
    public byte[] Objects { get; }

    public MinimapPixels(int mapWidth, int mapHeight, int baseSize = DefaultBaseSize, int overlaySize = DefaultOverlaySize)
    {
        MapWidth = mapWidth;
        MapHeight = mapHeight;
        BaseSize = baseSize;
        OverlaySize = overlaySize;
        Mask = new byte[baseSize * baseSize * 4];
        Territory = new byte[overlaySize * overlaySize * 4];
        Objects = new byte[overlaySize * overlaySize * 4];
    }

    /// <summary>
    /// The column of a picture of <paramref name="size"/> pixels where the cell column <paramref name="col"/> is sampled:
    /// <c>⌊col · W / size⌋</c> (S 005f3fc0).
    /// </summary>
    public static int CellX(int col, int size, int mapWidth) => (int)((long)col * mapWidth / size);

    /// <summary>
    /// The cell row <c>y</c> that pixel row <paramref name="row"/> of a picture of <paramref name="size"/> pixels samples:
    /// <c>(H − 1) − ⌊row · H / size⌋</c> (S 005f3fc0).
    /// </summary>
    public static int CellY(int row, int size, int mapHeight) => mapHeight - 1 - (int)((long)row * mapHeight / size);

    /// <summary>
    /// The pixels of a picture of <paramref name="size"/> pixels that sample a rectangle of cells: columns and rows,
    /// inclusive (empty when no pixel samples one: a map larger than the picture skips cells).
    /// </summary>
    public (int C0, int C1, int R0, int R1) PixelsOf(GridRect cells, int size)
    {
        var r = cells.Clamp(MapWidth, MapHeight);
        if (r.IsEmpty) return (0, -1, 0, -1);
        static int Ceil(long a, long b) => (int)((a + b - 1) / b);
        return (Ceil((long)r.X0 * size, MapWidth), Ceil((long)(r.X1 + 1) * size, MapWidth) - 1,
                Ceil((long)(MapHeight - 1 - r.Y1) * size, MapHeight), Ceil((long)(MapHeight - r.Y0) * size, MapHeight) - 1);
    }

    /// <summary>
    /// A pixel of a picture as ARGB.
    /// </summary>
    public static uint Pixel(byte[] picture, int size, int col, int row)
    {
        if (col < 0 || row < 0 || col >= size || row >= size) return 0;
        int o = (row * size + col) * 4;
        return (uint)picture[o + 3] << 24 | (uint)picture[o] << 16 | (uint)picture[o + 1] << 8 | picture[o + 2];
    }

    /// <summary>
    /// The pixel of a picture that is the first to sample the cell (<paramref name="x"/>, <paramref name="y"/>) as ARGB; 0 for a
    /// cell no pixel samples (for tests and reports; the game does not read the pictures back).
    /// </summary>
    public uint PixelOfCell(byte[] picture, int size, int x, int y)
    {
        var (c0, c1, r0, r1) = PixelsOf(new GridRect(x, y, x, y), size);
        return c1 < c0 || r1 < r0 ? 0 : Pixel(picture, size, c0, r0);
    }

    static void Put(byte[] picture, int o, uint argb)
    {
        if (o < 0) return;
        picture[o] = (byte)(argb >> 16);
        picture[o + 1] = (byte)(argb >> 8);
        picture[o + 2] = (byte)argb;
        picture[o + 3] = (byte)(argb >> 24);
    }

    /// <summary>
    /// The exploration mask over a rectangle of cells (<see cref="MaskPixel"/>). A pixel takes its cell's exploration
    /// (<c>MiniMap_ApplyExplorationMask</c> S 005f16d0: pixel (x, y) of the picture samples the cell
    /// <c>(⌊x · W / size⌋, (H − 1) − ⌊y · H / size⌋)</c>, <see cref="CellX"/>, <see cref="CellY"/>).
    /// </summary>
    public void PaintMask(GridRect cells, Func<int, int, bool> explored)
    {
        var (c0, c1, r0, r1) = PixelsOf(cells, BaseSize);
        int bytes = (c1 - c0 + 1) * 4, painted = -1, paintedY = -1;
        for (int row = r0; row <= r1; row++)
        {
            int y = CellY(row, BaseSize, MapHeight);
            // a map smaller than the picture samples the same cells on neighbouring rows and columns: such a row is a copy of the
            // one before, such a pixel of the one left of it
            if (y == paintedY)
            {
                Buffer.BlockCopy(Mask, (painted * BaseSize + c0) * 4, Mask, (row * BaseSize + c0) * 4, bytes);
                continue;
            }
            painted = row;
            paintedY = y;
            int lastX = -1;
            uint argb = 0;
            for (int col = c0; col <= c1; col++)
            {
                int x = CellX(col, BaseSize, MapWidth);
                if (x != lastX)
                {
                    argb = MaskPixel(explored(x, y));
                    lastX = x;
                }
                Put(Mask, (row * BaseSize + col) * 4, argb);
            }
        }
    }

    /// <summary>
    /// A pixel of the exploration mask: opaque black where the local player has not explored the cell, clear where it has. Drawn
    /// over the rendered picture, it shows what the original's masked capture shows: black on unexplored cells, the picture's
    /// colour elsewhere.
    /// <para>
    /// <c>MiniMap::CaptureMapTexture</c> S 005f3dd0 masks the copy of the scene's picture (<c>MiniMap_ApplyExplorationMask</c>
    /// S 005f16d0: an unexplored cell's pixel becomes 0, every other gets alpha 0xff) and copies it into the widget's
    /// persistent texture <c>minimap_captureCopy&lt;id&gt;</c>, which <c>MiniMap::Create</c> S 005f3be0 made with
    /// <c>UiResourceManager::CreateTexture(name, 512, 512, hasAlpha = 0, 1)</c> S 00494660: format 22,
    /// <c>D3DFMT_X8R8G8B8</c>, which keeps no alpha. The mask's zero alpha is lost in that copy, the pixel reads as opaque
    /// black, and the round mask (<c>ui_mask_minimap</c>, pass <c>RenderUIElementMaskedTex2</c> of <c>ui_shader.fx</c>: texture
    /// × mask × colour) cuts the black to the circle. The overlays are <c>A8R8G8B8</c> (<c>hasAlpha = 1</c>), so their zero
    /// alpha stays transparent over it. Every pixel of the capture is opaque, so the mask over the opaque render gives the same.
    /// The mask is written for every pixel whenever the gate <c>Game +0xfff8</c> is set; the <c>nMenu::Game</c> constructor
    /// stores 1 there (S 005eec39) and nothing else writes it.
    /// </para>
    /// </summary>
    public static uint MaskPixel(bool explored) => explored ? 0u : 0xff000000u;

    /// <summary>
    /// Overlay 0 over a rectangle of cells (<see cref="TerritoryPixel"/>), a cell's exploration as <paramref name="explored"/>
    /// answers it (the map's exploration source).
    /// </summary>
    public void PaintTerritory(GridRect cells, IMapView map, Func<int, int, bool> explored, Func<int, uint> playerArgb)
    {
        var (c0, c1, r0, r1) = PixelsOf(cells, OverlaySize);
        var territory = map.Territory;
        var states = map.GridStates;
        for (int row = r0; row <= r1; row++)
        {
            int y = CellY(row, OverlaySize, MapHeight);
            for (int col = c0; col <= c1; col++)
            {
                int x = CellX(col, OverlaySize, MapWidth);
                int i = y * MapWidth + x;
                if (i >= territory.Length || i >= states.Length) continue;
                Put(Territory, (row * OverlaySize + col) * 4, TerritoryPixel(territory[i], states[i], explored(x, y), playerArgb));
            }
        }
    }

    /// <summary>
    /// <c>MiniMap::UpdateTerritoryOverlay</c> S 005f3fc0: no owner → 0; else the owner's colour as ARGB
    /// (<c>Player::GetColorEntry</c>), its alpha cut to 0x99 (<c>&amp; 0x99ffffff</c>) unless the cell is a territory border
    /// (grid bit 0x20), and to 0 when the local player has not explored the cell.
    /// </summary>
    public static uint TerritoryPixel(int owner, uint gridState, bool explored, Func<int, uint> playerArgb)
    {
        if (owner < 0) return 0;
        uint c = playerArgb(owner);
        if ((gridState & GridBits.Border) == 0) c &= 0x99ffffffu;
        if (!explored) c &= 0x00ffffffu;
        return c;
    }

    // the overlay's building dots of a paint (PaintObjects), kept for the next
    readonly List<(int Pixel, int Order, uint Colour)> dots = new();

    /// <summary>
    /// <c>MiniMap::UpdateObjectOverlay</c> S 005f4390, the whole overlay, row by row from the top (the largest y) and left to
    /// right: a pixel whose cell holds a building (object layer 1: the building's anchor cell) gets the building's colour
    /// (<see cref="ObjectPixel"/>) on four pixels, its own, the one to the left and the two above them (the original's
    /// (col, row), (col − 1, row), (col − 1, row − 1), (col, row − 1); row − 1 is the next larger y, and the writes are plain
    /// buffer offsets without a bounds check on the column: at column 0 the left pixel is the last of the row above, a write
    /// before the buffer's start is dropped); any other pixel gets 0 on itself alone. Later pixels overwrite earlier ones.
    /// <para>
    /// The remake clears the overlay and visits only the pixels that sample a building's cell, in the original's order (by pixel
    /// index): an empty pixel's 0 can overwrite nothing a building wrote, since a building at pixel <c>i</c> writes only
    /// <c>i</c>, <c>i − 1</c>, <c>i − n</c> and <c>i − n − 1</c>, none after <c>i</c>.
    /// </para>
    /// </summary>
    public void PaintObjects(IEnumerable<MinimapBuilding> buildings, Func<int, int, bool> explored, MinimapColours colours)
    {
        int n = OverlaySize;
        // the dots in pixel order, a pixel's dots in the buildings' order (a stable sort: the order breaks the ties), in a list
        // kept for the next paint
        var dots = this.dots;
        dots.Clear();
        foreach (var b in buildings)
        {
            if (b.X < 0 || b.Y < 0 || b.X >= MapWidth || b.Y >= MapHeight) continue;
            var (c0, c1, r0, r1) = PixelsOf(new GridRect(b.X, b.Y, b.X, b.Y), n);
            if (c1 < c0 || r1 < r0) continue;
            uint c = ObjectPixel(b, explored(b.X, b.Y), colours);
            for (int row = r0; row <= r1; row++)
                for (int col = c0; col <= c1; col++) dots.Add((row * n + col, dots.Count, c));
        }
        dots.Sort(static (x, y) => x.Pixel != y.Pixel ? x.Pixel.CompareTo(y.Pixel) : x.Order.CompareTo(y.Order));
        Array.Clear(Objects);
        foreach (var (i, _, c) in dots)
        {
            Put(Objects, i * 4, c);
            Put(Objects, (i - 1) * 4, c);
            Put(Objects, (i - n - 1) * 4, c);
            Put(Objects, (i - n) * 4, c);
        }
    }

    /// <summary>
    /// A building's colour on overlay 1 (S 005f4390): <c>0xffaaaaaa</c>; a type with <c>territoryBuilding</c> white when it is
    /// also a <c>depot</c> (a headquarters), else <c>0xffff8888</c>; a type without <c>territoryBuilding</c> whose working
    /// mode is 9 (a sacrifice site) <c>sacrifices_color</c>; a chest on the cell overrides them all with <c>chests_color</c>.
    /// The alpha is 0xff, 0 on a cell the local player has not explored.
    /// </summary>
    public static uint ObjectPixel(MinimapBuilding b, bool explored, MinimapColours colours)
    {
        uint c = 0xffaaaaaau;
        if (b.TerritoryBuilding) c = b.Depot ? 0xffffffffu : 0xffff8888u;
        else if (b.Sacrifice) c = colours.Sacrifices;
        if (b.Chest) c = colours.Chests;
        c |= 0xff000000u;
        return explored ? c : c & 0x00ffffffu;
    }

    /// <summary>
    /// The colour a map picture pixel shows inside the circle, for a rendered pixel <paramref name="picture"/> (ARGB; its alpha
    /// is not kept, the capture is <c>X8R8G8B8</c>): the picture, the exploration mask, then overlay 0, then overlay 1 (at the
    /// pixels of the same place; the overlays are half the resolution), each drawn over the last with <c>SrcAlpha, InvSrcAlpha</c>
    /// (<c>ui_shader.fx</c> pass <c>RenderUIElementMaskedTex2</c>; the overlay pictures are children of the minimap, drawn
    /// after its sprite, <c>MiniMap::Create</c> S 005f3be0, <c>UiWidget_DrawSprite198</c> S 0062a9f0). Opaque, since the map
    /// picture is. For tests and reports; the game blends the pictures on the GPU.
    /// </summary>
    public uint Shown(int col, int row, uint picture)
    {
        int oc = (int)((long)col * OverlaySize / BaseSize), or = (int)((long)row * OverlaySize / BaseSize);
        uint masked = Over(picture | 0xff000000u, Pixel(Mask, BaseSize, col, row));
        return Over(Over(masked, Pixel(Territory, OverlaySize, oc, or)), Pixel(Objects, OverlaySize, oc, or));
    }

    /// <summary>
    /// <paramref name="src"/> blended over <paramref name="dst"/> by its alpha (both ARGB); the result keeps the destination's
    /// alpha.
    /// </summary>
    public static uint Over(uint dst, uint src)
    {
        uint a = src >> 24;
        uint Mix(int shift) => (((src >> shift) & 0xff) * a + ((dst >> shift) & 0xff) * (255 - a) + 127) / 255;
        return dst & 0xff000000u | Mix(16) << 16 | Mix(8) << 8 | Mix(0);
    }

    /// <summary>
    /// A colour of floats 0..1 as ARGB.
    /// </summary>
    public static uint Argb(float r, float g, float b, float a = 1f)
    {
        static uint C(float v) => (uint)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        return C(a) << 24 | C(r) << 16 | C(g) << 8 | C(b);
    }
}

/// <summary>
/// What overlay 1 needs of a building on its anchor cell: the cell and the type's flags (<c>territoryBuilding</c>,
/// <c>depot</c>, working mode 9), and whether a chest lies on the cell (<c>LogicChestSystem::FindChestAt</c>).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct MinimapBuilding(int X, int Y, bool TerritoryBuilding, bool Depot, bool Sacrifice, bool Chest);

/// <summary>
/// The colours of <c>menuingame.xml &lt;miniMap&gt;</c> as ARGB: <c>sacrifices_color</c> and <c>chests_color</c> (shipped
/// <c>1 1 0 1</c> and <c>0 1 0 1</c>). A missing attribute keeps the constructor's value, which is not read yet; the remake
/// uses white then and reports it.
/// </summary>
public sealed record MinimapColours(uint Sacrifices, uint Chests);
