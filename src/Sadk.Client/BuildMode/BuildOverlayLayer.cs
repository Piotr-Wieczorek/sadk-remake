using System.Globalization;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build overlay (docs/remake/renderer.md §15.3; sadk-resurrected docs/sim/rendering.md §3.14): the construction-place
/// icon of every cell where the local player can build something, drawn as the original's
/// <c>ConstructionMapRenderer</c> draws it (camera-facing quads of <c>&lt;Landscape iconSize&gt;</c> at <c>iconOffset</c>, the
/// icon chosen by <see cref="ConstructionIcons.IconIndex"/>, <c>infomap_shader.fx</c>), but built once and kept: the original
/// asks every visible cell's flags every frame (S 006b36d0); the layer reads a block again only when something its icons
/// depend on changed (<see cref="BuildOverlayBlocks"/>: the simulation's <c>MapChanged(ConstructionFlags)</c> through
/// <see cref="Refresh"/>, the ground under it through <see cref="MapChanged"/>, the cursor's cell, the flags' source). Each
/// terrain block of 4 × 4 cells is one rendering-server MultiMesh with one instance per cell that has an icon: its origin the
/// cell's point on the drawn terrain surface (<see cref="MapGeometry.HeightAt"/>), <c>INSTANCE_CUSTOM.x</c> the icon's table
/// entry. The layer only carries out what <see cref="BuildOverlayBlocks"/> decides (the buffer to upload, how many of its
/// instances are drawn, whether the instance is visible), after every read and every change of <see cref="Alpha"/>, so a
/// block whose icons all went never shows the picture it had before.
/// <para>
/// The order is the original's: <c>RenderBuildPlacementOverlay</c> S 00688c40 hands <c>AddCellsInRect</c> S 006b36d0 the
/// visible terrain blocks (<c>TerrainCell</c>, 4 × 4 cells, S 00881e7c) from the last of the visible list to the first
/// [known]; inside a block the rows go up in y and each row up in x, the player's flag cells only (<c>+0x50</c>), the excluded
/// cell skipped, and the quads are flushed in batches of 50 (<c>FlushQuads</c> S 006b3530 once 50 are queued). The visible list
/// is the reversed quadtree collection order, which is only roughly far to near [known]: <c>GridQuadTree::CullNode</c>
/// S 006db220 visits the nearest child first by squared centre distance (<c>SelectNearestChild</c> S 006dad30) and the rest by
/// the table at S 007fc1b8 (nearest 0: 0, 1, 2, 3; 1: 1, 0, 3, 2; 2: 2, 0, 3, 1; 3: 3, 1, 2, 0), and a subtree wholly inside the
/// frustum goes to <c>CollectVisible</c> S 006daff0 with the nearest-child bits it last stored, which may be stale. The remake
/// has one MultiMesh per block and lets Godot's back-to-front sort of transparent instances order the blocks by distance; the
/// instances keep the cells' order. Where the quadtree order and the distance disagree, the blocks draw in another order: a
/// presentation deviation that shows only where icons of two blocks overlap (they write no depth). The icons test the depth
/// of the drawn scene without writing it [known: <c>infomap_shader.fx</c> technique Default: <c>ZEnable</c>,
/// <c>ZFunc LessEqual</c>, no <c>ZWriteEnable</c>, alpha blending, <c>Cullmode CW</c>], and they are drawn after the whole map,
/// water and blended terrain included, and before the particles [known: <c>Scene::RenderPostFxAndOverlay</c> S 00680a00 draws
/// it after the map passes or the post-processor's combine, so it is never blurred; <see cref="DrawOrder.BuildOverlay"/>]: a
/// plant or a rock nearer to the camera covers an icon, water and the terrain's blend layers never do [known: every pass of
/// <c>water_shader.fx</c> has <c>ZWriteEnable False</c>]. The scene's depth is there to test against in a normal match: only the
/// post-processor (<c>-postFX</c> on the command line, <c>Settings::SetPostFxEnabled</c> S 00695bb0; <c>Settings::Load</c>
/// S 006960a0 clears the saved value) renders the scene into a target of its own, and then the overlay is drawn over a
/// depth buffer without the scene's depth, on top of everything [known: <c>S2CG::PostProcessor</c> S 00696d20, S 00697250,
/// S 00696f10]; the remake has no post-processor path of that kind.
/// </para>
/// <para>
/// Not ported: the shader level 0 path of <c>FlushQuads</c> S 006b3530, one quad at a time with a billboard matrix through
/// <c>infomap_shader.fx</c> technique <c>ffp</c> (<c>ColorOp</c>/<c>AlphaOp SelectArg1 Texture</c>): it draws the icons without
/// the overlay colour, so without tint and without the alpha fade, a different picture; the remake has no fixed-function
/// tier.
/// </para>
/// <para>
/// The quads have the world size of <c>&lt;Landscape iconSize&gt;</c> (3 units in the shipped <c>graphics.xml</c>), as the
/// original's have, down to a view depth of <see cref="FullSizeViewDepth"/>; a quad nearer than that shrinks towards its cell
/// point, so its picture stays as large as at that depth. The original's camera never gets that near (its eye is lifted to at
/// least 10 above the ground, <c>ComputeEyeFromFocus</c> S 00785040, so the nearest ground on screen is about 12 away), so
/// its icons are drawn exactly as the original draws them; the free camera (<see cref="Sadk.Presentation.Rendering.OrbitCamera"/>, from a minimum
/// distance of 5 and down to a tilt of 2°) would otherwise let the icons grow over the whole screen. The cap is the
/// remake's own, for the one camera the original does not have.
/// </para>
/// <para>
/// The cell under the cursor gets no icon here (the original passes its cursor to the overlay and skips that cell,
/// <see cref="Excluded"/>): the game cursor draws that cell's icon itself, highlighted and larger, in and out of info-map mode
/// (<see cref="CursorCellMarker"/>, S 007885e0). The layer draws nothing while <see cref="Alpha"/> is 0 (the original draws the overlay only while
/// its colour's alpha is above 0, S 00688c40); the match's build mode sets it from the info-map fade.
/// </para>
/// </summary>
public sealed class BuildOverlayLayer : IMapLayer, IMapChangeListener, IBuildOverlay
{
    public void ProvideServices(RenderServices services) => services.Provide<IBuildOverlay>(this);

    /// <summary>
    /// Cells per block side: the original's terrain block (<c>TerrainCell</c>, 4 × 4 cells, S 00881e7c and S 00881e80), the
    /// unit <c>AddCellsInRect</c> S 006b36d0 walks.
    /// </summary>
    public const int RegionCells = MapGeometry.BlockCells;

    /// <summary>
    /// The layer's shader, an asset of core.game.
    /// </summary>
    public const string ShaderPath = "shaders/overlay/buildicons.gdshader";

    /// <summary>
    /// The view-space depth up to which the icons keep their full world size; nearer quads shrink in proportion (the free
    /// camera's cap, see the class). The original's eye is never lower than 10 above the ground
    /// (<c>ComputeEyeFromFocus</c> S 00785040), so none of its icons is nearer than this.
    /// </summary>
    public const float FullSizeViewDepth = 10;

    const int Stride = 12 + 4;

    // the rendering server's part of a block: its MultiMesh and instance, the buffer it was last given
    sealed class Region
    {
        public Rid Multimesh, Instance;
        public float[] Buffer = Array.Empty<float>();
        public int Capacity;
    }

    readonly List<string> log = new();
    Region[] regions = Array.Empty<Region>();
    BuildOverlayBlocks? blocks;
    MapRenderer? renderer;
    MapData? map;
    Rid mesh;
    ShaderMaterial? material;
    Func<MapPos, uint>? flags;
    MapPos excluded = MapPos.None;
    float alpha;
    float iconSize;
    Vector3 iconOffset;
    int rebuilt;

    public string Name => "core.game.buildoverlay";

    /// <summary>
    /// The construction flags of a cell for the player whose overlay this is (the local player), or null: no icons.
    /// </summary>
    public Func<MapPos, uint>? Flags
    {
        get => flags;
        set
        {
            flags = value;
            if (blocks is not null) blocks.Flags = value;
        }
    }

    /// <inheritdoc/>
    public PlotLookSet? Looks
    {
        get => looks;
        set
        {
            looks = value;
            if (blocks is not null) blocks.Looks = value;
        }
    }

    PlotLookSet? looks;

    /// <summary>
    /// The overlay colour's alpha (the original's <c>CMapRenderer</c> tint, faded by the info-map toggle); 0 draws nothing.
    /// </summary>
    public float Alpha
    {
        get => alpha;
        set
        {
            if (alpha == value) return;
            alpha = value;
            material?.SetShaderParameter("overlay_color", new Color(1, 1, 1, alpha));
            if (blocks is null) return;
            blocks.Alpha = alpha;
            for (int i = 0; i < regions.Length; i++)
                if (regions[i].Instance.IsValid) RenderingServer.InstanceSetVisible(regions[i].Instance, blocks.Visible(i));
        }
    }

    /// <summary>
    /// The cell drawn without an icon (the cursor's cell), or <see cref="MapPos.None"/>.
    /// </summary>
    public MapPos Excluded
    {
        get => excluded;
        set
        {
            excluded = value;
            if (blocks is not null) blocks.Excluded = value;
        }
    }

    /// <summary>
    /// The icons the blocks hold (shown or not).
    /// </summary>
    public int Icons => blocks?.Icons ?? 0;

    /// <summary>
    /// The blocks and their icons (what is drawn: <see cref="BuildOverlayBlocks.Drawn"/> with <see cref="Alpha"/>).
    /// </summary>
    public BuildOverlayBlocks? Blocks => blocks;

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        this.map = map;
        blocks = new BuildOverlayBlocks(map.Map.Width, map.Map.Height) { Looks = looks, Flags = flags, Excluded = excluded, Alpha = alpha };
        regions = new Region[blocks.Count];
        for (int i = 0; i < regions.Length; i++) regions[i] = new Region();
        ReadSettings(renderer.Context);
        mesh = Quad();
        if (Shader(renderer.Context) is { } shader)
        {
            material = new ShaderMaterial { Shader = shader };
            if (renderer.Context.Texture(ConstructionIcons.Atlas) is { } atlas) material.SetShaderParameter("atlas", atlas);
            else log.Add($"{ConstructionIcons.Atlas}: not found; the icons have no picture");
            material.SetShaderParameter("overlay_color", new Color(1, 1, 1, alpha));
            material.SetShaderParameter("icon_size", iconSize);
            material.SetShaderParameter("icon_offset", iconOffset);
            material.SetShaderParameter("min_view_depth", FullSizeViewDepth);
            var o = ConstructionIcons.Origin / ConstructionIcons.AtlasSize;
            float d = ConstructionIcons.IconPixels / ConstructionIcons.AtlasSize;
            material.SetShaderParameter("icon_rect", new Vector4(o.X, o.Y, d, d));
            // after every map pass, before the particles (S 00680a00)
            material.RenderPriority = DrawOrder.BuildOverlay;
            RenderingServer.MeshSurfaceSetMaterial(mesh, 0, material.GetRid());
        }
    }

    public void Clear()
    {
        foreach (var r in regions)
        {
            if (r.Instance.IsValid) RenderingServer.FreeRid(r.Instance);
            if (r.Multimesh.IsValid) RenderingServer.FreeRid(r.Multimesh);
        }
        regions = Array.Empty<Region>();
        blocks = null;
        if (mesh.IsValid) RenderingServer.FreeRid(mesh);
        mesh = default;
        material = null;
        renderer = null;
        map = null;
    }

    /// <summary>
    /// The flags of a rectangle of cells changed: its blocks are read again in the next frame.
    /// </summary>
    public void Refresh(GridRect rect) => blocks?.Refresh(rect);

    /// <summary>
    /// A map change of a published tick record for the overlay of a player (<see cref="BuildOverlayBlocks.Note"/>).
    /// </summary>
    public void Note(Sadk.Engine.Simulation.MapChanged e, int player) => blocks?.Note(e, player);

    /// <summary>
    /// Every block is read again in the next frame.
    /// </summary>
    public void MarkAll() => blocks?.MarkAll();

    /// <summary>
    /// The ground changed: the icons standing on it are placed again (the original places them at <c>CellToWorldPos</c>
    /// S 00687790 in every frame).
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (blocks is null) return;
        foreach (var c in changes)
            if (c.Layer == MapLayer.Heights) blocks.RefreshVertices(c.Rect);
            else if (c.Layer == MapLayer.Reinitialised) blocks.MarkAll();
    }

    // the terrain detail moves the surface the icons stand on
    public void ApplySettings() => MarkAll();

    public void Frame(double delta)
    {
        if (map is null || renderer is null || blocks is null) return;
        for (int i = 0; i < regions.Length; i++)
            if (blocks.IsDirty(i)) Build(i);
    }

    public void Report(List<string> lines)
    {
        lines.Add($"build overlay: {Icons} icons in {regions.Length} blocks, {rebuilt} block builds, alpha {alpha:0.##}");
        lines.AddRange(log);
    }

    void Build(int block)
    {
        var r = regions[block];
        bool upload = blocks!.Read(block);
        rebuilt++;
        if (upload)
        {
            var icons = blocks.Uploaded(block);
            var g = map!.Geometry;
            float y0 = float.MaxValue, y1 = float.MinValue, xa = float.MaxValue, xb = float.MinValue, za = float.MaxValue, zb = float.MinValue;
            if (icons.Count > r.Capacity)
            {
                r.Capacity = Math.Max(16, r.Capacity);
                while (r.Capacity < icons.Count) r.Capacity *= 2;
                Array.Resize(ref r.Buffer, r.Capacity * Stride);
            }
            for (int i = 0; i < icons.Count; i++)
            {
                var p = g.CellCenter(icons[i].Cell);
                p.Y = g.HeightAt(p.X, p.Z);
                int o = i * Stride;
                // a 3 × 4 transform, rows: basis x, basis y, basis z, each with its origin component
                r.Buffer[o + 0] = 1; r.Buffer[o + 1] = 0; r.Buffer[o + 2] = 0; r.Buffer[o + 3] = p.X;
                r.Buffer[o + 4] = 0; r.Buffer[o + 5] = 1; r.Buffer[o + 6] = 0; r.Buffer[o + 7] = p.Y;
                r.Buffer[o + 8] = 0; r.Buffer[o + 9] = 0; r.Buffer[o + 10] = 1; r.Buffer[o + 11] = p.Z;
                r.Buffer[o + 12] = ConstructionIcons.TableEntry(icons[i].Index);
                r.Buffer[o + 13] = 0; r.Buffer[o + 14] = 0; r.Buffer[o + 15] = 0;
                xa = MathF.Min(xa, p.X); xb = MathF.Max(xb, p.X);
                y0 = MathF.Min(y0, p.Y); y1 = MathF.Max(y1, p.Y);
                za = MathF.Min(za, p.Z); zb = MathF.Max(zb, p.Z);
            }
            if (!r.Multimesh.IsValid)
            {
                r.Multimesh = RenderingServer.MultimeshCreate();
                RenderingServer.MultimeshSetMesh(r.Multimesh, mesh);
            }
            if (RenderingServer.MultimeshGetInstanceCount(r.Multimesh) != r.Capacity)
                RenderingServer.MultimeshAllocateData(r.Multimesh, r.Capacity, RenderingServer.MultimeshTransformFormat.Transform3D, false, true);
            // the buffer holds Capacity instances, as allocated; those past the visible count are not drawn
            RenderingServer.MultimeshSetBuffer(r.Multimesh, r.Buffer);
            // the quads grow from the points by the icon size towards the camera, in any direction
            float m = iconSize + iconOffset.Length();
            RenderingServer.MultimeshSetCustomAabb(r.Multimesh, new Aabb(new Vector3(xa - m, y0 - m, za - m), new Vector3(xb - xa + 2 * m, y1 - y0 + 2 * m, zb - za + 2 * m)));
            if (!r.Instance.IsValid)
            {
                r.Instance = RenderingServer.InstanceCreate2(r.Multimesh, renderer!.GetWorld3D().Scenario);
                RenderingServer.InstanceSetLayerMask(r.Instance, RenderLayers.Overlays);
                RenderingServer.InstanceGeometrySetCastShadowsSetting(r.Instance, RenderingServer.ShadowCastingSetting.Off);
            }
        }
        if (r.Multimesh.IsValid) RenderingServer.MultimeshSetVisibleInstances(r.Multimesh, blocks.VisibleInstances(block));
        if (r.Instance.IsValid) RenderingServer.InstanceSetVisible(r.Instance, blocks.Visible(block));
    }

    // one quad in corner units: x −0.5 .. 0.5, y 0 .. 1 (scaled by the icon size in the shader), v from the icon's bottom
    // (the original's first corner (−s/2, 0) samples (u0, v0 + dv)); UV.x/UV.y are 0..1 within the icon
    static Rid Quad()
    {
        var verts = new[] { new Vector3(-0.5f, 0, 0), new Vector3(0.5f, 0, 0), new Vector3(-0.5f, 1, 0), new Vector3(0.5f, 1, 0) };
        var uvs = new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0) };
        var normals = Enumerable.Repeat(new Vector3(0, 0, 1), 4).ToArray();
        // the original's index order per quad: 0 1 2, 3 2 1
        var indices = new[] { 0, 1, 2, 3, 2, 1 };
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var rid = RenderingServer.MeshCreate();
        MeshSurfaces.Add(rid, RenderingServer.PrimitiveType.Triangles, arrays);
        return rid;
    }

    // <Landscape iconSize iconOffset> (MapRender_LoadSettingsXml S 00688170 into S 008814ec and S 0088cf68, read by the
    // ConstructionMapRenderer's constructor); missing values keep the executable's (1.5, zero)
    void ReadSettings(RenderContext rc)
    {
        iconSize = 1.5f;
        iconOffset = Vector3.Zero;
        var land = rc.Document("game/settings/graphics.xml")?.Descendants("Landscape").FirstOrDefault();
        if (land is null) { log.Add("graphics.xml: no <Landscape>; the icons keep the program's size 1.5 and no offset"); return; }
        if (float.TryParse((string?)land.Attribute("iconSize"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) iconSize = s;
        else log.Add("graphics.xml: <Landscape iconSize> missing; the program's 1.5");
        var o = ((string?)land.Attribute("iconOffset") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN).ToArray();
        if (o.Length == 3 && o.All(v => !float.IsNaN(v))) iconOffset = new Vector3(o[0], o[1], o[2]);
        else log.Add("graphics.xml: <Landscape iconOffset> missing; no offset");
    }

    Shader? Shader(RenderContext rc)
    {
        try { return rc.Assets.Load<Shader>(ShaderPath, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            log.Add($"{ShaderPath}: {e.Message}; no build overlay");
            return null;
        }
    }
}
