using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's water layer (docs/remake/renderer.md §11): one mesh per region with a quad per block below the water level
/// (<see cref="WaterMesher"/>) and the border skirt (<see cref="BorderSkirt"/>), with no water beyond the map, as the
/// original (<c>CMapRenderer::RenderObjectsAndWater</c> S 006889d0). Its shaders come from the table
/// <c>shaders/water/water.xml</c>: the water's own (planar) shader, its variant per reflection mode
/// (<see cref="ReflectionVariants"/>) and the skirt's. Drawn on <see cref="RenderLayers.Water"/> (and
/// <see cref="RenderLayers.Overview"/>, the minimap's picture) and <see cref="RenderLayers.Border"/>, after the blended objects (render priority 10, the skirt just before it; the original
/// draws the objects, then the skirt, then the water, S 006889d0).
/// <para>
/// When the table says the water reads the mirror, the layer asks for the planar picture
/// (<see cref="WorldRenderer.Mirror"/>) over the blocks whose lowest height sample is at or below the water level, their
/// bounds reaching up to the water; the picture is drawn only in the planar mode.
/// </para>
/// <para>
/// The water's values come from the map's preset (graphics.xml <c>&lt;Water&gt;&lt;WaterProperty&gt;</c>) and
/// <c>&lt;Water&gt;</c> itself. Without a complete preset no water is drawn and the report says so; the skirt is drawn in
/// any case. With the fog other than <see cref="FogMode.Fixed"/> the skirt keeps the original's fog distances at any zoom (<c>shaders/water/edge.gdshaderinc</c>), since a camera that zooms out farther than the
/// original's would otherwise see the black skirt as a frame around the map.
/// </para>
/// <para>
/// Height changes (<see cref="MapChanged"/>): the shore fade's overlay is made again, the water regions whose blocks came
/// or went are rebuilt, the mirror request follows, the refined look's shore field is patched on a worker (one job at a
/// time; the patches are put in by <see cref="Frame"/>), and the skirt is built again when its edge height changed (the original
/// recomputes its edge height when a height change reaches an edge cell, S 006882e0 → S 006a79c0, and draws the segments
/// it built when the map was shown with it, S 006a7400).
/// </para>
/// </summary>
public sealed class WaterLayer : IMapLayer, IMapChangeListener
{
    /// <summary>
    /// The logical path of the water's table.
    /// </summary>
    public const string TablePath = "shaders/water/water.xml";

    MapRenderer? renderer;
    Node3D? root;
    ShaderMaterial? material, skirtMaterial;
    BorderSkirt? skirt;
    string? ownShader, currentShader;
    ReflectionVariants variants = ReflectionVariants.None;
    bool readsMirror;
    List<Aabb> mirrorBoxes = new();
    // each terrain block's place in mirrorBoxes, −1 for none (RequestMirror)
    int[] mirrorAt = Array.Empty<int>();
    // a frame's height changes (MapChanged): the blocks they laid again, and one change's
    readonly List<int> laidAgain = new(), overlapping = new();
    readonly List<string> report = new();
    // the water's meshes by region with the blocks they were made of, and the shore fade's overlay
    readonly Dictionary<int, (List<WaterRect> Rects, MeshInstance3D Node)> regions = new();
    // every block's water quad (null: dry), kept so a height change looks only at the blocks it touches
    WaterRect?[] blockRects = Array.Empty<WaterRect?>();
    int regionBlocks;
    // the overlay in tiles along the terrain's chunks (TiledTexture: a height change sends the tiles whose texels changed)
    TiledTexture? overlay;
    // the overlay's values and bytes, kept so a height change computes only the rows it touches
    float[] overlayBlue = Array.Empty<float>();
    byte[] overlayBytes = Array.Empty<byte>();
    MapData? shownMap;
    // the table's looks by name (RenderSettings.WaterLook), and the shore field a look asks for, made when it is first shown
    readonly Dictionary<string, WaterLook> looks = new();
    ShoreField? shore;
    TiledTexture? shoreTexture;
    // the shore field's patches: the Godot x, z boxes of the height changes not yet worked in (overlapping ones merged), and
    // the job working the last ones out on a worker for the field it was started for
    readonly List<(float X0, float Z0, float X1, float Z1)> shorePending = new();
    WorkerJob<ShoreField.ShorePatch?[]>? shoreJob;
    ShoreField? shoreJobField;

    public string Name => "water";

    /// <summary>
    /// How many blocks have water.
    /// </summary>
    public int BlockCount { get; private set; }

    /// <summary>
    /// How many region meshes hold them.
    /// </summary>
    public int RegionCount { get; private set; }

    /// <summary>
    /// The node that holds the water's meshes and the skirt.
    /// </summary>
    public Node3D? Root => root;

    public void Show(MapRenderer r, MapData map)
    {
        renderer = r;
        report.Clear();
        BlockCount = RegionCount = 0;
        var rc = r.Context;
        var table = rc.Document(TablePath)?.Root;
        if (table is null)
        {
            report.Add($"water: {TablePath} not found: no water and no border skirt drawn");
            return;
        }
        var problems = new List<string>();
        variants = ReflectionVariants.Read(table, TablePath, problems);
        report.AddRange(problems);
        ownShader = (string?)table.Attribute("shader");
        var lookProblems = new List<string>();
        foreach (var e in table.Elements("Look"))
            if (WaterLook.Read(e, TablePath, lookProblems) is { } look) looks[look.Name] = look;
        report.AddRange(lookProblems);
        readsMirror = string.Equals((string?)table.Attribute("mirror"), "true", StringComparison.OrdinalIgnoreCase);
        root = new Node3D { Name = "Water" };
        r.AddChild(root);
        if (Shader(rc, (string?)table.Attribute("skirt"), "skirt") is { } skirtShader)
        {
            skirtMaterial = new ShaderMaterial { Shader = skirtShader, RenderPriority = BorderSkirt.Priority };
            skirt = BorderSkirt.Build(map, skirtMaterial);
            root.AddChild(skirt);
        }
        if (map.Water is not { IsComplete: true } preset)
        {
            report.Add(map.Water is null ? "water: no preset, no water drawn" : $"water: preset {map.Water.Name} is incomplete, no water drawn");
            ApplySettings();
            return;
        }
        var g = map.Geometry;
        material = new ShaderMaterial { RenderPriority = 10 };
        SetParameters(rc, map, preset);
        float y = g.WaterY;
        shownMap = map;
        regionBlocks = r.Settings.RegionBlocks;
        var (columns, rows) = WaterMesher.BlockCount(g);
        blockRects = new WaterRect?[columns * rows];
        for (int by = 0; by < rows; by++)
            for (int bx = 0; bx < columns; bx++) blockRects[by * columns + bx] = WaterMesher.Block(g, bx, by);
        foreach (var (region, rects) in WaterMesher.Blocks(g, regionBlocks))
        {
            var node = Mesh($"Region{region}", rects, y, material);
            root.AddChild(node);
            regions[region] = (rects, node);
            BlockCount += rects.Count;
            RegionCount++;
        }
        RequestMirror(map);
        ApplySettings();
    }

    /// <summary>
    /// The shown map's water preset changed (<see cref="MapData.Water"/>, the map editor's Edit, Water shader: the map's water
    /// preset index, <c>WorldRenderer::SetWaterPreset</c> S 006a66e0): the water is built again with the new preset's values.
    /// </summary>
    public void SetPreset(MapData map)
    {
        if (renderer is not { } r) return;
        Clear();
        Show(r, map);
    }

    // where the mirror picture is read: the blocks at or below the water level, up to the water's height
    void RequestMirror(MapData map, List<int>? laidAgain = null)
    {
        var g = map.Geometry;
        var blocks = map.Blocks;
        // the list is the mirror's (it is told it changed, Set): after height changes the boxes of the blocks they laid again
        // (laidAgain; the others kept their bounds) are written in their places, unless one of them came to lie at or below
        // the sea level or left it: then, and at the start, every block's box in block order
        if (laidAgain is null || mirrorAt.Length != blocks.Count
            || !WaterMesher.MirrorBoxesChanged(blocks, g.SeaLevel, g.WaterY, laidAgain, mirrorBoxes, mirrorAt))
        {
            if (mirrorAt.Length != blocks.Count) mirrorAt = new int[blocks.Count];
            WaterMesher.MirrorBoxes(blocks, g.SeaLevel, g.WaterY, mirrorBoxes, mirrorAt);
        }
        if (!readsMirror || renderer is null) return;
        if (mirrorBoxes.Count > 0) renderer.Mirror.Set(this, mirrorBoxes);
        else renderer.Mirror.Remove(this);
    }

    /// <summary>
    /// Heights changed: the overlay's texels and the blocks the changes touch (their regions' meshes made again where blocks
    /// came or went), the mirror request's boxes of the terrain blocks they laid again, and the skirt where the change reaches
    /// the map's edge. Only what the rectangles touch is computed (every changed height lies in one: the shown map's
    /// <see cref="MapData.HeightsChanged"/> rectangle), so a building's levelling costs the main thread a fraction of a
    /// millisecond.
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (renderer is null || root is null || shownMap is not { } map) return;
        var heights = changes.Where(c => c.Layer == Sadk.Engine.Simulation.MapLayer.Heights).ToList();
        if (heights.Count == 0) return;
        var g = map.Geometry;
        var m = g.Map;
        // the skirt's one height reads the edge cells' sample vertices only (S 006a79c0): recomputed when a change reaches
        // them, the skirt made again when it moved
        bool edge = false;
        foreach (var c in heights)
            edge |= c.Rect.X0 <= 2 || c.Rect.Y0 <= 0 || c.Rect.X1 >= 4 * (m.Width - 1) || c.Rect.Y1 >= 4 * (m.Height - 1);
        if (edge && skirt is not null && skirtMaterial is not null && WaterMesher.MinEdgeHeight(g) != skirt.EdgeHeight)
        {
            var next = BorderSkirt.Build(map, skirtMaterial);
            skirt.AddSibling(next);
            skirt.QueueFree();
            skirt = next;
        }
        if (material is null) return;
        int tw = 2 * m.Width + 1;
        var (columns, rows) = WaterMesher.BlockCount(g);
        var touched = new SortedSet<int>();
        laidAgain.Clear();
        foreach (var c in heights)
        {
            // the overlay's texels: those of the cells whose sample vertices lie in the rectangle
            int ry0 = Math.Max(0, c.Rect.Y0 / 4), ry1 = Math.Min(m.Height - 1, (c.Rect.Y1 + 3) / 4);
            var (t0, t1) = WaterMesher.OverlayColumns(g, c.Rect.X0, c.Rect.X1);
            WaterMesher.ElevationOverlay(g, overlayBlue, ry0, ry1, t0, t1);
            for (int ty = ry0; ty <= ry1; ty++)
                for (int i = ty * tw + t0; i <= ty * tw + t1; i++)
                {
                    byte blue = (byte)Math.Clamp((int)MathF.Round(overlayBlue[i] * 255), 0, 255);
                    if (overlayBytes[4 * i + 2] == blue) continue;
                    overlayBytes[4 * i + 2] = blue;
                    overlay?.Mark(i % tw, i / tw, i % tw, i / tw);
                }
            // the terrain blocks the change laid again (MapData.HeightsChanged), for the mirror request
            MapData.BlocksOverlapping(m.Width, m.Height, m.VertexWidth, m.VertexHeight, c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1, overlapping);
            laidAgain.AddRange(overlapping);
            // the blocks whose vertices the rectangle touches
            for (int by = Math.Max(0, c.Rect.Y0 / MapGeometry.BlockVertexSteps - 1); by <= Math.Min(rows - 1, c.Rect.Y1 / MapGeometry.BlockVertexSteps + 1); by++)
                for (int bx = Math.Max(0, c.Rect.X0 / MapGeometry.BlockVertexSteps - 1); bx <= Math.Min(columns - 1, c.Rect.X1 / MapGeometry.BlockVertexSteps + 1); bx++)
                {
                    var (vx0, vy0, vx1, vy1) = WaterMesher.BlockVertices(g, bx, by);
                    if (vx1 < c.Rect.X0 || vx0 > c.Rect.X1 || vy1 < c.Rect.Y0 || vy0 > c.Rect.Y1) continue;
                    var now = WaterMesher.Block(g, bx, by);
                    if (now == blockRects[by * columns + bx]) continue;
                    blockRects[by * columns + bx] = now;
                    touched.Add(WaterMesher.RegionOf(g, bx, by, regionBlocks));
                }
        }
        overlay?.Upload();
        if (shore is not null)
        {
            foreach (var c in heights) AddShore(g.VertexBox(c.Rect));
            StartShore(g);
        }
        // the regions where blocks came or went: their quads in block order, as Blocks lists them; only their own blocks are read
        int side = Math.Max(1, regionBlocks), regionsX = (m.Width + MapGeometry.BlockCells * side - 1) / (MapGeometry.BlockCells * side);
        foreach (int region in touched)
        {
            var want = new List<WaterRect>();
            int rx = region % regionsX, ry = region / regionsX;
            for (int by = ry * side; by < Math.Min(rows, (ry + 1) * side); by++)
                for (int bx = rx * side; bx < Math.Min(columns, (rx + 1) * side); bx++)
                    if (blockRects[by * columns + bx] is { } rect) want.Add(rect);
            if (regions.Remove(region, out var have))
            {
                have.Node.QueueFree();
                BlockCount -= have.Rects.Count;
            }
            if (want.Count == 0) continue;
            var node = Mesh($"Region{region}", want, g.WaterY, material);
            root.AddChild(node);
            regions[region] = (want, node);
            BlockCount += want.Count;
        }
        RegionCount = regions.Count;
        RequestMirror(map, laidAgain);
    }

    /// <summary>
    /// The preset's and <c>&lt;Water&gt;</c>'s values on both materials. <c>&lt;Water&gt;</c>'s scroll values are 0 when
    /// absent, as in the original (Gfx_Water_LoadFromXml S 006a93c0 reads them into globals that start at zero).
    /// </summary>
    void SetParameters(RenderContext rc, MapData map, WaterPreset preset)
    {
        var missing = new List<string>();
        void Set(string name, Variant? value, string attribute)
        {
            if (value is not { } v) { missing.Add(attribute); return; }
            material!.SetShaderParameter(name, v);
        }
        var g = map.Geometry;
        Set("normal0", TextureOf(rc, preset.NormalMap0), "normalMap0");
        Set("normal1", TextureOf(rc, preset.NormalMap1), "normalMap1");
        Set("water_color", Vec3(preset.WaterColor), "waterColor");
        Set("wave_color", Vec3(preset.WaveColor), "waveColor");
        Set("opacity", Vec2(preset.Opacity), "opacity");
        Set("reflection_factor", preset.ReflectionFactor, "reflectionFactor");
        Set("reflection_noise", Vec2(preset.ReflectionNoise), "reflectionNoise");
        if (missing.Count > 0) report.Add($"water preset {preset.Name}: {string.Join(", ", missing)} not loaded (left at zero)");
        var w = map.Settings.Water;
        float r0 = Mathf.DegToRad(w.Tex0Rot), r1 = Mathf.DegToRad(w.Tex1Rot);
        Set("tex_rot", new Vector4(MathF.Cos(r0), MathF.Sin(r0), MathF.Cos(r1), MathF.Sin(r1)), "");
        Set("phase", new Vector4(At(w.PhaseSpeed0, 0), At(w.PhaseSpeed0, 1), At(w.PhaseSpeed1, 0), At(w.PhaseSpeed1, 1)), "");
        overlayBlue = WaterMesher.ElevationOverlay(g);
        overlayBytes = OverlayBytes(g, overlayBlue);
        overlay = new TiledTexture(overlayBytes, TileLayout.Fit(2 * g.Map.Width + 1, g.Map.Height, Image.Format.Rgba8, 4,
            2 * ChunkCells, ChunkCells, 1, false, TileLayout.MostLayers()));
        Set("overlay", overlay.Texture, "");
        Set("overlay_tiles", overlay.Layout.Shape, "");
        Set("overlay_map", WaterMesher.OverlayMapping(g), "");
    }

    public void Clear()
    {
        renderer?.Mirror.Remove(this);
        root?.QueueFree();
        root = null;
        material = skirtMaterial = null;
        skirt = null;
        regions.Clear();
        blockRects = Array.Empty<WaterRect?>();
        overlay = null;
        overlayBlue = Array.Empty<float>();
        overlayBytes = Array.Empty<byte>();
        shownMap = null;
        looks.Clear();
        shore = null;
        shoreTexture = null;
        shoreJob?.Abandon();
        shoreJob = null;
        shoreJobField = null;
        shorePending.Clear();
        mirrorBoxes = new List<Aabb>();
        mirrorAt = Array.Empty<int>();
        renderer = null;
    }

    /// <summary>
    /// The water's shader for the reflection mode (swapped at once), the reflection strength, and the edge fade.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null) return;
        var s = renderer.Settings;
        // beyond the map's edge: the original's fog at any zoom; with the map's fixed fog that is Godot's fog already
        bool fade = s.Fog != FogMode.Fixed;
        skirtMaterial?.SetShaderParameter("edge_fade", fade);
        if (material is null) return;
        // the look: a <Look> of the table by the setting's name draws with its own shaders and values, the original's
        // look (no <Look> of that name) with the water's own
        var look = looks.GetValueOrDefault(s.WaterLook.ToString());
        var path = (look?.Variants ?? variants).ShaderFor("shader", s.Reflections, look?.Shader ?? ownShader, out bool fellBack);
        if (fellBack && readsMirror) Note($"water: {TablePath} has no {s.Reflections} variant: drawn without reflection");
        if (Shader(renderer.Context, path, "shader") is { } shader && material.Shader != shader)
        {
            material.Shader = shader;
            currentShader = path;
        }
        material.SetShaderParameter("reflection_strength", s.ReflectionStrength);
        if (look is null) return;
        foreach (var (name, value) in look.Values) material.SetShaderParameter(name, value);
        if (look.ShoreCells > 0 && shownMap is { } map)
        {
            var g = map.Geometry;
            float reach = look.ShoreCells * g.StepX;
            if (shore is null || shore.MaxDistance != reach)
            {
                // a new field holds every change so far: the patches for the old one go
                shorePending.Clear();
                shore = ShoreField.Build(g, reach);
                shoreTexture = new TiledTexture(shore.Bytes, TileLayout.Fit(shore.Width, shore.Height, Image.Format.R8, 1,
                    ShoreField.TexelsPerCell * ChunkCells, ShoreField.TexelsPerCell * ChunkCells, 1, false, TileLayout.MostLayers()));
            }
            material.SetShaderParameter("shore_field", shoreTexture!.Texture);
            material.SetShaderParameter("shore_tiles", shoreTexture.Layout.Shape);
            material.SetShaderParameter("shore_map", shore.Mapping);
        }
    }

    /// <summary>
    /// Every frame: a finished shore patch job's patches put in and their tiles sent, and the next job started with the
    /// height changes gathered since.
    /// </summary>
    public void Frame(double delta)
    {
        if (shoreJob is { IsCompleted: true } done)
        {
            shoreJob = null;
            if (done.Error is { } e) GD.PrintErr($"water: patching the shore field failed: {e}");
            else if (shore is not null && shoreJobField == shore && shoreTexture is not null)
            {
                foreach (var patch in done.Result)
                    if (patch is not null)
                    {
                        var (x0, y0, x1, y1) = shore.Put(patch);
                        shoreTexture.Mark(x0, y0, x1, y1);
                    }
                shoreTexture.Upload();
            }
        }
        if (shownMap is { } map) StartShore(map.Geometry);
    }

    // a height change's box joins the shore field's pending ones, merged with every one it overlaps
    void AddShore((float X0, float Z0, float X1, float Z1) box)
    {
        for (int i = shorePending.Count - 1; i >= 0; i--)
        {
            var o = shorePending[i];
            if (o.X0 > box.X1 || box.X0 > o.X1 || o.Z0 > box.Z1 || box.Z0 > o.Z1) continue;
            box = (MathF.Min(o.X0, box.X0), MathF.Min(o.Z0, box.Z0), MathF.Max(o.X1, box.X1), MathF.Max(o.Z1, box.Z1));
            shorePending.RemoveAt(i);
            i = shorePending.Count;
        }
        shorePending.Add(box);
    }

    // the pending boxes' patches worked out on a worker, unless a job runs: it reads the surface only, and a height change
    // while it runs waits for the next job, whose windows cover every texel that change can reach
    void StartShore(MapGeometry g)
    {
        if (shoreJob is not null || shore is null || shorePending.Count == 0) return;
        StartShoreJob(g, shore);
    }

    // the job itself, in a method of its own: the worker's lambda makes its closure where the method that holds it begins, and
    // StartShore runs every frame
    void StartShoreJob(MapGeometry g, ShoreField shore)
    {
        var boxes = shorePending.ToArray();
        shorePending.Clear();
        var field = shoreJobField = shore;
        shoreJob = WorkerJob<ShoreField.ShorePatch?[]>.Start(GodotTerrainWorkers.Shared, "shore field", () =>
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var patches = new ShoreField.ShorePatch?[boxes.Length];
            long texels = 0;
            for (int i = 0; i < boxes.Length; i++)
            {
                var (x0, z0, x1, z1) = boxes[i];
                patches[i] = field.Patch(g, x0, z0, x1, z1);
                texels += patches[i]?.Texels.Length ?? 0;
            }
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"water: shore field patched over {boxes.Length} windows ({texels} texels) in {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.00} ms on a worker"));
            return patches;
        });
    }

    public void Report(List<string> lines)
    {
        if (renderer is null) return;
        if (BlockCount > 0)
            lines.Add($"water: {BlockCount} blocks in {RegionCount} regions"
                      + (readsMirror ? $"; mirror wanted over {mirrorBoxes.Count} blocks" : "")
                      + $"; shader {currentShader}");
        lines.AddRange(report);
    }

    void Note(string line)
    {
        if (!report.Contains(line)) report.Add(line);
    }

    Shader? Shader(RenderContext rc, string? path, string role)
    {
        if (path is null) { Note($"water: {TablePath} names no {role} shader"); return null; }
        try { return rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            Note($"water: {path}: {e.Message}");
            return null;
        }
    }

    static MeshInstance3D Mesh(string name, List<WaterRect> rects, float y, Material material)
    {
        var verts = new Vector3[rects.Count * 4];
        var idx = new int[rects.Count * 6];
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            int b = 4 * i;
            verts[b] = new(r.X0, y, r.Z1);
            verts[b + 1] = new(r.X1, y, r.Z1);
            verts[b + 2] = new(r.X1, y, r.Z0);
            verts[b + 3] = new(r.X0, y, r.Z0);
            int k = 6 * i;
            idx[k] = b; idx[k + 1] = b + 1; idx[k + 2] = b + 2;
            idx[k + 3] = b; idx[k + 4] = b + 2; idx[k + 5] = b + 3;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = Enumerable.Repeat(Vector3.Up, verts.Length).ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = idx;
        var mesh = new ArrayMesh();
        MeshSurfaces.Add(mesh, Godot.Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return new MeshInstance3D
        {
            // the minimap's overview draws the water too (RenderWaterPass S 00688f70), the skirt not
            Name = name, Mesh = mesh, Layers = RenderLayers.Water | RenderLayers.Overview, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    // the cells a tile of the overlay and the shore field spans: a terrain chunk's
    const int ChunkCells = TerrainGpu.ChunkBlocks * MapGeometry.BlockCells;

    /// <summary>
    /// The "WorldElevationMap" overlay's RGBA8 bytes (blue = 1 − relative depth; <see cref="WaterMesher.ElevationOverlay(MapGeometry)"/>).
    /// </summary>
    static byte[] OverlayBytes(MapGeometry g, float[] blue)
    {
        int tw = 2 * g.Map.Width + 1, h = g.Map.Height;
        var bytes = new byte[tw * h * 4];
        for (int i = 0; i < blue.Length; i++)
        {
            bytes[4 * i] = 255;
            bytes[4 * i + 1] = 255;
            bytes[4 * i + 2] = (byte)Math.Clamp((int)MathF.Round(blue[i] * 255), 0, 255);
            bytes[4 * i + 3] = 255;
        }
        return bytes;
    }

    static float At(float[]? c, int i) => c is not null && i < c.Length ? c[i] : 0;

    static Variant? Vec3(float[]? c) => c is { Length: >= 3 } ? new Vector3(c[0], c[1], c[2]) : null;

    static Variant? Vec2(float[]? c) => c is { Length: >= 2 } ? new Vector2(c[0], c[1]) : null;

    static Variant? TextureOf(RenderContext rc, string? reference) => rc.Texture(reference) is { } t ? (Variant?)Variant.From(t) : null;
}
