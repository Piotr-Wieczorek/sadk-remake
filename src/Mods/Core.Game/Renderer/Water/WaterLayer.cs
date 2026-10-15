using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// core.game's water layer (docs/remake/renderer.md §11): one mesh per region with a quad per block at or below the
/// water level (<see cref="WaterMesher"/>), the water over the border skirt, which mirrors nothing
/// (<c>shaders/water/water_border.gdshader</c>), and the skirt itself (<see cref="BorderSkirt"/>). One material for the
/// map's water, whose shader follows <see cref="RenderSettings.WaterReflection"/>: <c>water</c> (planar mirror),
/// <c>water_plain</c> (none) or <c>water_ssr</c> (screen-space). Drawn on <see cref="RenderLayers.Water"/>, after the
/// blended objects (render priority 10; the original draws the objects, then the water,
/// CMapRenderer::RenderObjectsAndWater).
/// <para>
/// In the planar mode the layer asks for the mirror picture (<see cref="MapRenderer.Mirror"/>) over the blocks whose
/// lowest height sample is at or below the water level, their bounds reaching up to the water.
/// </para>
/// <para>
/// The water's values come from the map's preset (graphics.xml <c>&lt;Water&gt;&lt;WaterProperty&gt;</c>) and
/// <c>&lt;Water&gt;</c> itself. Without a complete preset no water is drawn and the report says so; the skirt is drawn in
/// any case.
/// </para>
/// </summary>
public sealed class WaterLayer : IMapLayer
{
    MapRenderer? renderer;
    Node3D? root;
    ShaderMaterial? material, borderMaterial;
    List<Aabb> mirrorBoxes = new();
    readonly List<string> report = new();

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
        root = new Node3D { Name = "Water" };
        root.AddChild(BorderSkirt.Build(map));
        r.AddChild(root);
        if (map.Water is not { IsComplete: true } preset)
        {
            report.Add(map.Water is null ? "water: no preset, no water drawn" : $"water: preset {map.Water.Name} is incomplete, no water drawn");
            return;
        }
        var g = map.Geometry;
        var rc = r.Context;
        material = new ShaderMaterial { RenderPriority = 10 };
        borderMaterial = new ShaderMaterial { RenderPriority = 10, Shader = Shader(rc, "shaders/water/water_border.gdshader") };
        SetParameters(rc, map, preset);
        float y = g.WaterY;
        foreach (var (region, rects) in WaterMesher.Blocks(g, r.Settings.RegionBlocks))
        {
            root.AddChild(Mesh($"Region{region}", rects, y, material));
            BlockCount += rects.Count;
            RegionCount++;
        }
        // the water continues over the border skirt only where the map has water at all
        if (BlockCount > 0) root.AddChild(Mesh("Border", WaterMesher.BorderFrame(g), y, borderMaterial));
        // where the mirror picture is read: the blocks at or below the water level, up to the water's height
        mirrorBoxes = map.Blocks.Where(b => b.LowestHeight <= g.SeaLevel).Select(b =>
        {
            var end = b.Bounds.End;
            end.Y = MathF.Max(end.Y, y);
            return new Aabb(b.Bounds.Position, end - b.Bounds.Position);
        }).ToList();
        ApplySettings();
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
        Set("overlay", OverlayTexture(g), "");
        Set("overlay_map", WaterMesher.OverlayMapping(g), "");
    }

    public void Clear()
    {
        renderer?.Mirror.Remove(this);
        root?.QueueFree();
        root = null;
        material = borderMaterial = null;
        mirrorBoxes = new List<Aabb>();
        renderer = null;
    }

    /// <summary>
    /// The reflection mode and strength; the mirror is asked for only in the planar mode.
    /// </summary>
    public void ApplySettings()
    {
        if (renderer is null || material is null || borderMaterial is null) return;
        var s = renderer.Settings;
        var path = s.WaterReflection switch
        {
            WaterReflection.Planar => "shaders/water/water.gdshader",
            WaterReflection.ScreenSpace => "shaders/water/water_ssr.gdshader",
            _ => "shaders/water/water_plain.gdshader",
        };
        var shader = Shader(renderer.Context, path);
        if (material.Shader != shader) material.Shader = shader;
        material.SetShaderParameter("reflection_strength", s.ReflectionStrength);
        borderMaterial.SetShaderParameter("reflection_strength", s.ReflectionStrength);
        if (s.WaterReflection == WaterReflection.Planar && mirrorBoxes.Count > 0) renderer.Mirror.Set(this, mirrorBoxes);
        else renderer.Mirror.Remove(this);
    }

    public void Report(List<string> lines)
    {
        if (renderer is null) return;
        if (BlockCount > 0) lines.Add($"water: {BlockCount} blocks in {RegionCount} regions; mirror wanted over {mirrorBoxes.Count} blocks");
        lines.AddRange(report);
    }

    static Shader Shader(RenderContext rc, string path) => rc.Assets.Load<Shader>(path, AssetKinds.Shader);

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
    static ImageTexture OverlayTexture(MapGeometry g)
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
        return ImageTexture.CreateFromImage(Image.CreateFromData(tw, h, false, Image.Format.Rgba8, bytes));
    }

    static float At(float[]? c, int i) => c is not null && i < c.Length ? c[i] : 0;

    static Variant? Vec3(float[]? c) => c is { Length: >= 3 } ? new Vector3(c[0], c[1], c[2]) : null;

    static Variant? Vec2(float[]? c) => c is { Length: >= 2 } ? new Vector2(c[0], c[1]) : null;

    static Variant? TextureOf(RenderContext rc, string? reference) => rc.Texture(reference) is { } t ? (Variant?)Variant.From(t) : null;
}
