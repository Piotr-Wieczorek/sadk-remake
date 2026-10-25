using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Minimap;

/// <summary>
/// The minimap's three pictures as RGBA bytes, one pixel per cell (hud-panels.md §2.7, §3.7): the map picture
/// (<see cref="Base"/>), overlay 0 the territory (<see cref="Territory"/>) and overlay 1 the buildings (<see cref="Objects"/>).
/// Row <c>r</c> holds the cells of <c>y = H − 1 − r</c>: the original maps a cell to the texture's
/// <c>(x / W, 1 − y / H)</c> (<c>MapCellToViewPos</c> S 005f20c0), so the far side of the default view (larger y) is at the top.
/// <para>
/// The pictures are painted on the CPU for a rectangle of cells (<see cref="PaintBase"/>, <see cref="PaintTerritory"/>) or
/// whole (<see cref="PaintObjects"/>), when the map says it changed, never per frame.
/// </para>
/// <para>
/// Resolution: the original captures a 512 × 512 picture of the map and keeps both overlays at half that resolution
/// (each overlay pixel samples the cell under it, S 005f3fc0, S 005f4390); the remake keeps one pixel per cell for all
/// three, which is the same picture for a 256-cell map [the remake's own].
/// </para>
/// </summary>
public sealed class MinimapPixels
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// The map picture, RGBA, opaque; unexplored cells black (<see cref="BasePixel"/>).
    /// </summary>
    public byte[] Base { get; }

    /// <summary>
    /// Overlay 0, the territory.
    /// </summary>
    public byte[] Territory { get; }

    /// <summary>
    /// Overlay 1, the buildings.
    /// </summary>
    public byte[] Objects { get; }

    public MinimapPixels(int width, int height)
    {
        Width = width;
        Height = height;
        Base = new byte[width * height * 4];
        Territory = new byte[width * height * 4];
        Objects = new byte[width * height * 4];
    }

    /// <summary>
    /// A cell's pixel offset in the pictures; −1 outside the map.
    /// </summary>
    public int Offset(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? -1 : ((Height - 1 - y) * Width + x) * 4;

    /// <summary>
    /// A cell's pixel of a picture as ARGB.
    /// </summary>
    public uint Pixel(byte[] picture, int x, int y)
    {
        int o = Offset(x, y);
        return o < 0 ? 0 : (uint)picture[o + 3] << 24 | (uint)picture[o] << 16 | (uint)picture[o + 1] << 8 | picture[o + 2];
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
    /// The map picture over a rectangle of cells (<see cref="BasePixel"/>): <paramref name="colour"/> gives a cell's colour
    /// (ARGB).
    /// </summary>
    public void PaintBase(GridRect cells, Func<int, int, uint> colour, Func<int, int, bool> explored)
    {
        var r = cells.Clamp(Width, Height);
        if (r.IsEmpty) return;
        for (int y = r.Y0; y <= r.Y1; y++)
            for (int x = r.X0; x <= r.X1; x++)
            {
                bool seen = explored(x, y);
                Put(Base, Offset(x, y), BasePixel(seen, seen ? colour(x, y) : 0u));
            }
    }

    /// <summary>
    /// A cell's pixel of the map picture as the minimap draws it: opaque black where the local player has not explored the
    /// cell, else its colour, opaque.
    /// <para>
    /// <c>MiniMap::CaptureMapTexture</c> S 005f3dd0 masks the copy of the scene's picture (<c>MiniMap_ApplyExplorationMask</c>
    /// S 005f16d0: an unexplored cell's pixel becomes 0, every other gets alpha 0xff) and copies it into the widget's
    /// persistent texture <c>minimap_captureCopy&lt;id&gt;</c>, which <c>MiniMap::Create</c> S 005f3be0 made with
    /// <c>UiResourceManager::CreateTexture(name, 512, 512, hasAlpha = 0, 1)</c> S 00494660: format 22,
    /// <c>D3DFMT_X8R8G8B8</c>, which keeps no alpha. The mask's zero alpha is lost in that copy, the pixel reads as opaque
    /// black, and the round mask (<c>ui_mask_minimap</c>, pass <c>RenderUIElementMaskedTex2</c> of <c>ui_shader.fx</c>: texture
    /// × mask × colour) cuts the black to the circle. The overlays are <c>A8R8G8B8</c> (<c>hasAlpha = 1</c>), so their zero
    /// alpha stays transparent over it.
    /// </para>
    /// </summary>
    public static uint BasePixel(bool explored, uint colour) => (explored ? colour : 0u) | 0xff000000u;

    /// <summary>
    /// Overlay 0 over a rectangle of cells (<see cref="TerritoryPixel"/>).
    /// </summary>
    public void PaintTerritory(GridRect cells, IMapView map, int local, Func<int, uint> playerArgb)
    {
        var r = cells.Clamp(Width, Height);
        if (r.IsEmpty) return;
        var territory = map.Territory;
        var states = map.GridStates;
        for (int y = r.Y0; y <= r.Y1; y++)
            for (int x = r.X0; x <= r.X1; x++)
            {
                int i = y * Width + x;
                if (i >= territory.Length || i >= states.Length) continue;
                Put(Territory, Offset(x, y), TerritoryPixel(territory[i], states[i], map.IsExplored(new MapPos(x, y), local), playerArgb));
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

    /// <summary>
    /// <c>MiniMap::UpdateObjectOverlay</c> S 005f4390, the whole overlay: cleared, then for every building on its anchor cell
    /// (object layer 1) its colour (<see cref="ObjectPixel"/>) on four pixels: its own, the one to the left, and the two above
    /// them (the original's (px, row), (px − 1, row), (px − 1, row − 1), (px, row − 1); row − 1 is the next larger y).
    /// </summary>
    public void PaintObjects(IEnumerable<MinimapBuilding> buildings, Func<int, int, bool> explored, MinimapColours colours)
    {
        Array.Clear(Objects);
        foreach (var b in buildings)
        {
            uint c = ObjectPixel(b, explored(b.X, b.Y), colours);
            Put(Objects, Offset(b.X, b.Y), c);
            Put(Objects, Offset(b.X - 1, b.Y), c);
            Put(Objects, Offset(b.X - 1, b.Y + 1), c);
            Put(Objects, Offset(b.X, b.Y + 1), c);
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
    /// The colour a cell shows inside the circle: the map picture, then overlay 0, then overlay 1, each drawn over the last
    /// with <c>SrcAlpha, InvSrcAlpha</c> (<c>ui_shader.fx</c> pass <c>RenderUIElementMaskedTex2</c>; the overlay pictures are
    /// children of the minimap, drawn after its sprite, <c>MiniMap::Create</c> S 005f3be0, <c>UiWidget_DrawSprite198</c>
    /// S 0062a9f0). Opaque, since the map picture is (<see cref="BasePixel"/>).
    /// </summary>
    public uint Shown(int x, int y) => Over(Over(Pixel(Base, x, y), Pixel(Territory, x, y)), Pixel(Objects, x, y));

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
public readonly record struct MinimapBuilding(int X, int Y, bool TerritoryBuilding, bool Depot, bool Sacrifice, bool Chest);

/// <summary>
/// The colours of <c>menuingame.xml &lt;miniMap&gt;</c> as ARGB: <c>sacrifices_color</c> and <c>chests_color</c> (shipped
/// <c>1 1 0 1</c> and <c>0 1 0 1</c>). A missing attribute keeps the constructor's value, which is not read yet; the remake
/// uses white then and reports it.
/// </summary>
public sealed record MinimapColours(uint Sacrifices, uint Chests);
