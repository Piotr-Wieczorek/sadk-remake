using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's water layer (docs/remake/renderer.md §11): one mesh per region with a quad per block at or below the
/// water level (<see cref="WaterMesher"/>), the water over the border skirt, which mirrors nothing, and the skirt itself
/// (<see cref="BorderSkirt"/>). Its shaders come from the table <c>shaders/water/water.xml</c>: the water's own (planar)
/// shader, its variant per reflection mode (<see cref="ReflectionVariants"/>), the border water's and the skirt's. Drawn
/// on <see cref="RenderLayers.Water"/> and <see cref="RenderLayers.Border"/>, after the blended objects (render priority
/// 10; the original draws the objects, then the water, CMapRenderer::RenderObjectsAndWater).
/// <para>
/// When the table says the water reads the mirror, the layer asks for the planar picture
/// (<see cref="WorldRenderer.Mirror"/>) over the blocks whose lowest height sample is at or below the water level, their
/// bounds reaching up to the water; the picture is drawn only in the planar mode.
/// </para>
/// <para>
/// The water's values come from the map's preset (graphics.xml <c>&lt;Water&gt;&lt;WaterProperty&gt;</c>) and
/// <c>&lt;Water&gt;</c> itself. Without a complete preset no water is drawn and the report says so; the skirt is drawn in
/// any case. With the fog other than <see cref="FogMode.Fixed"/> the skirt and the border water keep the original's fog
/// distances at any zoom (<c>shaders/water/edge.gdshaderinc</c>), since a camera that zooms out farther than the
/// original's would otherwise see the black skirt as a frame around the map.
/// </para>
/// <para>
/// Height changes (<see cref="MapChanged"/>): the shore fade's overlay is made again, the water regions whose blocks came
/// or went are rebuilt, the mirror request follows, and the skirt is built again when the change reaches the map's edge
/// (the original recomputes its map edge extents on every height change, S 006882e0).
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
    ShaderMaterial? material, borderMaterial, skirtMaterial;
    // the skirt and the terrain surface its wall follows (the terrain detail decides it)
    BorderSkirt? skirt;
    Terrain.SurfaceMode skirtSurface;
    string? ownShader, currentShader;
    ReflectionVariants variants = ReflectionVariants.None;
    bool readsMirror;
    List<Aabb> mirrorBoxes = new();
    readonly List<string> report = new();
    // the water's meshes by region with the blocks they were made of, and the shore fade's overlay
    readonly Dictionary<int, (List<WaterRect> Rects, MeshInstance3D Node)> regions = new();
    ImageTexture? overlay;
    MapData? shownMap;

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
        readsMirror = string.Equals((string?)table.Attribute("mirror"), "true", StringComparison.OrdinalIgnoreCase);
        root = new Node3D { Name = "Water" };
        r.AddChild(root);
        if (Shader(rc, (string?)table.Attribute("skirt"), "skirt") is { } skirtShader)
        {
            skirtMaterial = new ShaderMaterial { Shader = skirtShader };
            skirt = BorderSkirt.Build(map, skirtMaterial);
            skirtSurface = map.Geometry.HeightMode;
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
        borderMaterial = new ShaderMaterial { RenderPriority = 10, Shader = Shader(rc, (string?)table.Attribute("border"), "border") };
        SetParameters(rc, map, preset);
        float y = g.WaterY;
        shownMap = map;
        foreach (var (region, rects) in WaterMesher.Blocks(g, r.Settings.RegionBlocks))
        {
            var node = Mesh($"Region{region}", rects, y, material);
            root.AddChild(node);
            regions[region] = (rects, node);
            BlockCount += rects.Count;
            RegionCount++;
        }
        // the water continues over the border skirt only where the map has water at all
        if (BlockCount > 0) root.AddChild(Mesh("Border", WaterMesher.BorderFrame(g), y, borderMaterial));
        RequestMirror(map);
        ApplySettings();
    }

    // where the mirror picture is read: the blocks at or below the water level, up to the water's height
    void RequestMirror(MapData map)
    {
        var g = map.Geometry;
        float y = g.WaterY;
        mirrorBoxes = map.Blocks.Where(b => b.LowestHeight <= g.SeaLevel).Select(b =>
        {
            var end = b.Bounds.End;
            end.Y = MathF.Max(end.Y, y);
            return new Aabb(b.Bounds.Position, end - b.Bounds.Position);
        }).ToList();
        if (!readsMirror || renderer is null) return;
        if (mirrorBoxes.Count > 0) renderer.Mirror.Set(this, mirrorBoxes);
        else renderer.Mirror.Remove(this);
    }

    /// <summary>
    /// Heights changed: the overlay, the water regions whose blocks changed, the mirror request, and the skirt where the
    /// change reaches the map's edge.
    /// </summary>
    public void MapChanged(IReadOnlyList<MapChange> changes)
    {
        if (renderer is null || root is null || shownMap is not { } map) return;
        var heights = changes.Where(c => c.Layer == Sadk.Engine.Simulation.MapLayer.Heights).ToList();
        if (heights.Count == 0) return;
        var g = map.Geometry;
        var m = g.Map;
        // the skirt reads the outermost cells' sample vertices
        bool edge = heights.Any(c => c.Rect.X0 <= 2 || c.Rect.Y0 <= 0 || c.Rect.X1 >= 4 * (m.Width - 1) || c.Rect.Y1 >= 4 * (m.Height - 1));
        if (edge && skirt is not null && skirtMaterial is not null)
        {
            var next = BorderSkirt.Build(map, skirtMaterial);
            skirt.AddSibling(next);
            skirt.QueueFree();
            skirt = next;
        }
        if (material is null) return;
        overlay?.Update(OverlayImage(g));
        var now = WaterMesher.Blocks(g, renderer.Settings.RegionBlocks);
        foreach (int region in now.Keys.Union(regions.Keys).ToList())
        {
            var want = now.GetValueOrDefault(region);
            var have = regions.TryGetValue(region, out var h) ? h : default;
            if (want is not null && have.Rects is not null && want.SequenceEqual(have.Rects)) continue;
            have.Node?.QueueFree();
            regions.Remove(region);
            if (want is null) continue;
            var node = Mesh($"Region{region}", want, g.WaterY, material);
            root.AddChild(node);
            regions[region] = (want, node);
        }
        BlockCount = regions.Values.Sum(r => r.Rects.Count);
        RegionCount = regions.Count;
        RequestMirror(map);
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
            borderMaterial!.SetShaderParameter(name, v);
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
        overlay = OverlayTexture(g);
        Set("overlay", overlay, "");
        Set("overlay_map", WaterMesher.OverlayMapping(g), "");
    }

    public void Clear()
    {
        renderer?.Mirror.Remove(this);
        root?.QueueFree();
        root = null;
        material = borderMaterial = skirtMaterial = null;
        skirt = null;
        regions.Clear();
        overlay = null;
        shownMap = null;
        mirrorBoxes = new List<Aabb>();
        renderer = null;
    }

    /// <summary>
    /// The water's shader for the reflection mode (swapped at once), the reflection strength, and the edge fade.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null) return;
        var s = renderer.Settings;
        // a new terrain surface: the skirt's wall follows it
        if (skirt is not null && skirtMaterial is not null && renderer.Map is { } shown && shown.Geometry.HeightMode != skirtSurface)
        {
            var next = BorderSkirt.Build(shown, skirtMaterial);
            skirt.AddSibling(next);
            skirt.QueueFree();
            skirt = next;
            skirtSurface = shown.Geometry.HeightMode;
        }
        // beyond the map's edge: the original's fog at any zoom; with the map's fixed fog that is Godot's fog already
        bool fade = s.Fog != FogMode.Fixed;
        skirtMaterial?.SetShaderParameter("edge_fade", fade);
        borderMaterial?.SetShaderParameter("edge_fade", fade);
        if (material is null || borderMaterial is null) return;
        var path = variants.ShaderFor("shader", s.Reflections, ownShader, out bool fellBack);
        if (fellBack && readsMirror) Note($"water: {TablePath} has no {s.Reflections} variant: drawn without reflection");
        if (Shader(renderer.Context, path, "shader") is { } shader && material.Shader != shader)
        {
            material.Shader = shader;
            currentShader = path;
        }
        material.SetShaderParameter("reflection_strength", s.ReflectionStrength);
        borderMaterial.SetShaderParameter("reflection_strength", s.ReflectionStrength);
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

    static MeshInstance3D Mesh(string name, IReadOnlyList<WaterRect> rects, float y, Material material)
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
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return new MeshInstance3D
        {
            Name = name, Mesh = mesh, Layers = RenderLayers.Water, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    /// <summary>
    /// The "WorldElevationMap" overlay as a texture (blue = 1 − relative depth; <see cref="WaterMesher.ElevationOverlay"/>).
    /// </summary>
    static ImageTexture OverlayTexture(MapGeometry g) => ImageTexture.CreateFromImage(OverlayImage(g));

    static Image OverlayImage(MapGeometry g)
    {
        int tw = 2 * g.Map.Width + 1, h = g.Map.Height;
        var blue = WaterMesher.ElevationOverlay(g);
        var bytes = new byte[tw * h * 4];
        for (int i = 0; i < blue.Length; i++)
        {
            bytes[4 * i] = 255;
            bytes[4 * i + 1] = 255;
            bytes[4 * i + 2] = (byte)Math.Clamp((int)MathF.Round(blue[i] * 255), 0, 255);
            bytes[4 * i + 3] = 255;
        }
        return Image.CreateFromData(tw, h, false, Image.Format.Rgba8, bytes);
    }

    static float At(float[]? c, int i) => c is not null && i < c.Length ? c[i] : 0;

    static Variant? Vec3(float[]? c) => c is { Length: >= 3 } ? new Vector3(c[0], c[1], c[2]) : null;

    static Variant? Vec2(float[]? c) => c is { Length: >= 2 } ? new Vector2(c[0], c[1]) : null;

    static Variant? TextureOf(RenderContext rc, string? reference) => rc.Texture(reference) is { } t ? (Variant?)Variant.From(t) : null;
}
