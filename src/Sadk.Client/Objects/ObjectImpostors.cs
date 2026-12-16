using System.Diagnostics;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// One element's far picture (renderer.md §12 "Impostors"): the quad mesh whose material shows the baked atlas, how far its
/// quad reaches from the model's origin, and the model units one texel of the picture covers (the band scales with it).
/// </summary>
public sealed class Impostor
{
    public required Rid Mesh { get; init; }
    public required ShaderMaterial Material { get; init; }
    public required float Radius { get; init; }
    public required float Texel { get; init; }

    /// <summary>
    /// The video memory of its pictures in bytes (with their mip levels).
    /// </summary>
    public required long Bytes { get; init; }

    internal Texture2D[] Textures = Array.Empty<Texture2D>();

    internal void Free()
    {
        RenderingServer.FreeRid(Mesh);
        Textures = Array.Empty<Texture2D>();
    }
}

/// <summary>
/// The map objects' far pictures (the remake's own, docs/remake/renderer.md §12 "Impostors"). For every element that can be
/// one (<see cref="ObjectVisual.CanBeImpostor"/>) it bakes, on the player's machine when a map is shown, a hemi-octahedral
/// atlas: <see cref="Frames"/> × <see cref="Frames"/> orthographic views of the model over the upper half of the directions,
/// drawn by the element's own materials in a bake mode (<c>impostor_bake</c>, <c>objects/impostor_bake.gdshaderinc</c>) in a
/// viewport of its own world, one render per picture with all views as turned copies of the model side by side: the colour
/// before the light with its cover (without the ground's occlusion), the unit normal in the view's axes, the light factor
/// (left out when it is 1 everywhere) and the model height (one channel: the ground's occlusion by height, as the mesh's
/// foot, and the cut at the water). A view's side in texels follows the model's size
/// (<see cref="TargetTexel"/>, 16 to 64), so elements of every size change at about the same distance. The pictures are read
/// back, their empty texels filled with the view's mean so filtering keeps the colour, their mip levels made with each view's
/// cover kept (so a far object does not thin out), and handed to <c>objects/impostor.gdshaderinc</c> with the rectangle each
/// view covers (<c>impostor_depth.gdshader</c>, whose pixels take the model's depth, for the kinds with the water haze). A few elements are baked per frame; until its picture is made an element is drawn as its mesh at every distance.
/// <para>
/// The globals <see cref="EyeGlobal"/> and <see cref="RangeGlobal"/> place the band over which a mesh gives way to its
/// picture, the same for every pass.
/// </para>
/// </summary>
public sealed class ObjectImpostors
{
    /// <summary>
    /// The main camera's position, from which every pass measures an object's distance (vec3).
    /// </summary>
    public const string EyeGlobal = "sadk_impostor_eye";

    /// <summary>
    /// The band (vec2): x the distance at which one model unit covers one screen pixel over the pixels a texel may cover
    /// (an object changes from x × its element's texel × its scale on), y the band's end over its start; x 0 draws every
    /// object as its mesh.
    /// </summary>
    public const string RangeGlobal = "sadk_impostor_range";

    /// <summary>
    /// The globals, declared by the renderer mod before any map object shader is compiled.
    /// </summary>
    public static IReadOnlyList<(string Name, GlobalType Type, Variant Value)> Globals { get; } = new (string, GlobalType, Variant)[]
    {
        (EyeGlobal, GlobalType.Vec3, Vector3.Zero),
        (RangeGlobal, GlobalType.Vec2, Vector2.Zero),
    };

    /// <summary>
    /// Views per side of an atlas (the remake's own; <c>impostor_rects</c> in the shader holds <c>Frames²</c> entries).
    /// </summary>
    public const int Frames = 8;

    /// <summary>
    /// The model units a texel of a view should cover (the remake's own): a view's side is the power of two that comes
    /// nearest, within <see cref="MinFramePixels"/> and <see cref="MaxFramePixels"/>.
    /// </summary>
    public const float TargetTexel = 0.15f;

    public const int MinFramePixels = 16, MaxFramePixels = 64;

    /// <summary>
    /// The band's end over its start (the remake's own).
    /// </summary>
    public const float BandWidth = 1.1f;

    // the far picture, and its variant whose pixels take the model's depth (the kinds with the water haze)
    const string ShaderPath = "shaders/objects/impostor.gdshader", DepthShaderPath = "shaders/objects/impostor_depth.gdshader";
    // the bake modes (impostor_bake): colour, normal, light factor, model height
    const int Colour = 1, Normal = 2, Light = 3, Height = 4;
    // how many elements start a bake per frame (the remake's own)
    const int BakesPerFrame = 2;
    // where the bake world puts its copies: far above any water level, which the kinds' haze and cut compare with
    static readonly Vector3 BakeOrigin = new(0, 10000, 0);

    readonly Node parent;
    readonly Shader? shader, depthShader;
    readonly Queue<ObjectVisual> waiting = new();
    readonly HashSet<ObjectVisual> asked = new();
    readonly Dictionary<ObjectVisual, Impostor> made = new();
    readonly List<Bake> running = new();
    long bakeTicks, bytes;

    /// <summary>
    /// An element's picture is made: its batches may draw it.
    /// </summary>
    public event Action<ObjectVisual, Impostor>? Ready;

    /// <summary>
    /// Problems, each once (a shader that does not load, a bake that shows nothing).
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// Elements whose picture is made, waiting or being baked, the main thread's time spent on the bakes, and the pictures'
    /// video memory in megabytes.
    /// </summary>
    public (int Made, int Waiting, double Milliseconds, double Megabytes) State =>
        (made.Count, waiting.Count + running.Count, bakeTicks * 1000.0 / Stopwatch.Frequency, bytes / 1048576.0);

    /// <summary>
    /// A folder the baked pictures are saved to as PNG (for looking at them; the environment variable
    /// <c>SADK_IMPOSTOR_DUMP</c>), or null.
    /// </summary>
    public static string? DumpFolder { get; set; } = System.Environment.GetEnvironmentVariable("SADK_IMPOSTOR_DUMP");

    /// <param name="rc">the render context (the shader through the asset cache)</param>
    /// <param name="parent">the node the bake viewports go under while they render</param>
    public ObjectImpostors(RenderContext rc, Node parent)
    {
        this.parent = parent;
        try
        {
            shader = rc.Assets.Load<Shader>(ShaderPath, AssetKinds.Shader);
            depthShader = rc.Assets.Load<Shader>(DepthShaderPath, AssetKinds.Shader);
        }
        catch (AssetLoadException x) { shader = null; Log.Add($"{x.Message}: no far pictures"); }
    }

    /// <summary>
    /// The element's picture, if made.
    /// </summary>
    public Impostor? Of(ObjectVisual v) => made.GetValueOrDefault(v);

    /// <summary>
    /// Asks for an element's picture (once; an element that cannot be one is ignored).
    /// </summary>
    public void Ask(ObjectVisual v)
    {
        if (shader is null || !v.CanBeImpostor || !asked.Add(v)) return;
        waiting.Enqueue(v);
    }

    /// <summary>
    /// The frame's bake work: reads back the bakes drawn since, starts the next ones.
    /// </summary>
    public void Frame()
    {
        if (running.Count == 0 && waiting.Count == 0) return;
        long start = Stopwatch.GetTimestamp();
        ulong drawn = (ulong)Engine.GetFramesDrawn();
        for (int i = running.Count - 1; i >= 0; i--)
        {
            var b = running[i];
            if (drawn < b.Frame + 2) continue;
            running.RemoveAt(i);
            var imp = Finish(b);
            b.Free();
            if (imp is null) continue;
            made[b.Visual] = imp;
            bytes += imp.Bytes;
            Ready?.Invoke(b.Visual, imp);
        }
        for (int n = 0; n < BakesPerFrame && waiting.Count > 0; n++)
            if (Start(waiting.Dequeue(), drawn) is { } b) running.Add(b);
        bakeTicks += Stopwatch.GetTimestamp() - start;
    }

    // ── The bake ───────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Bake
    {
        public required ObjectVisual Visual;
        public required ulong Frame;
        public required Vector3 Centre;
        public required float Half;
        public required int FramePixels;
        public readonly List<(int Mode, SubViewport View)> Views = new();
        public readonly List<Rid> Instances = new();
        public readonly List<Material> Materials = new();
        public int AtlasPixels => Frames * FramePixels;

        public void Free()
        {
            foreach (var i in Instances) RenderingServer.FreeRid(i);
            Instances.Clear();
            foreach (var (_, v) in Views)
            {
                v.GetParent()?.RemoveChild(v);
                v.QueueFree();
            }
            Views.Clear();
            Materials.Clear();
        }
    }

    // the direction of a view's centre (upper hemisphere, model axes): the inverse of impostor_hemi_oct in the shader
    internal static Vector3 FrameDirection(int i, int j)
    {
        float sx = (i + 0.5f) / Frames * 2f - 1f, sy = (j + 0.5f) / Frames * 2f - 1f;
        float x = (sx - sy) * 0.5f, z = (sx + sy) * 0.5f;
        float y = 1f - MathF.Abs(x) - MathF.Abs(z);
        return new Vector3(x, MathF.Max(y, 0f), z).Normalized();
    }

    // the turn that shows the model from a direction to a camera looking along −z: the view's right, up and toward-camera
    // axes in model space become x, y and z (the shader's quad has the same axes, from the model's up)
    internal static Basis ViewTurn(Vector3 toward)
    {
        var right = Vector3.Up.Cross(toward);
        right = right.LengthSquared() < 1e-8f ? Vector3.Right : right.Normalized();
        var up = toward.Cross(right);
        return new Basis(right, up, toward).Transposed();
    }

    // a view's side in texels for a model whose views are 2 × half units square: the power of two nearest the target texel
    internal static int FramePixelsFor(float half)
    {
        int px = MinFramePixels;
        while (px < MaxFramePixels && 2f * half / px > TargetTexel * 1.4142f) px *= 2;
        return px;
    }

    Bake? Start(ObjectVisual v, ulong frame)
    {
        int surfaces = RenderingServer.MeshGetSurfaceCount(v.Mesh);
        if (surfaces == 0 || v.Materials.Count < surfaces) return null;
        var centre = v.Bounds.GetCenter();
        float sphere = v.Bounds.Size.Length() * 0.5f;
        int framePixels = FramePixelsFor(sphere);
        float half = sphere * (1f + 2f / framePixels);
        float cell = 2f * half;
        var bake = new Bake { Visual = v, Frame = frame, Centre = centre, Half = half, FramePixels = framePixels };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 0, 0),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.Black, AmbientLightEnergy = 0,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled, TonemapMode = Godot.Environment.ToneMapper.Linear,
        };
        foreach (int mode in new[] { Colour, Normal, Light, Height })
        {
            var world = new World3D();
            var view = new SubViewport
            {
                Name = $"ImpostorBake{mode}", Size = new Vector2I(bake.AtlasPixels, bake.AtlasPixels), TransparentBg = true,
                UseHdr2D = true, World3D = world, RenderTargetUpdateMode = SubViewport.UpdateMode.Once, Msaa3D = Viewport.Msaa.Disabled,
                ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled, PositionalShadowAtlasSize = 0,
            };
            var camera = new Camera3D
            {
                Projection = Camera3D.ProjectionType.Orthogonal, Size = Frames * cell, KeepAspect = Camera3D.KeepAspectEnum.Height,
                Near = 0.01f, Far = 4f * cell + 10f, Environment = env, Current = true,
                // the overview's marker: the object shaders draw without fog and fog of war (sadk_is_overview_pass)
                CullMask = 1u | RenderLayers.OverviewMarker,
                Position = BakeOrigin + new Vector3(0, 0, 2f * cell + 5f),
            };
            view.AddChild(camera);
            parent.AddChild(view);
            bake.Views.Add((mode, view));
            var materials = new Rid[surfaces];
            for (int s = 0; s < surfaces; s++)
            {
                var m = (Material)v.Materials[s].Duplicate();
                if (m is ShaderMaterial sm)
                {
                    sm.SetShaderParameter("impostor_bake", mode);
                    sm.SetShaderParameter("impostor_bake_height", new Vector2(v.Bounds.Position.Y, v.Bounds.End.Y));
                }
                bake.Materials.Add(m);
                materials[s] = m.GetRid();
            }
            for (int j = 0; j < Frames; j++)
                for (int i = 0; i < Frames; i++)
                {
                    var turn = ViewTurn(FrameDirection(i, j));
                    var at = BakeOrigin + new Vector3((i + 0.5f - Frames * 0.5f) * cell, (Frames * 0.5f - j - 0.5f) * cell, 0);
                    var inst = RenderingServer.InstanceCreate2(v.Mesh, world.Scenario);
                    RenderingServer.InstanceSetTransform(inst, new Transform3D(turn, at - turn * centre));
                    RenderingServer.InstanceSetLayerMask(inst, 1u);
                    RenderingServer.InstanceGeometrySetCastShadowsSetting(inst, RenderingServer.ShadowCastingSetting.Off);
                    for (int s = 0; s < surfaces; s++) RenderingServer.InstanceSetSurfaceOverrideMaterial(inst, s, materials[s]);
                    bake.Instances.Add(inst);
                }
        }
        return bake;
    }

    Impostor? Finish(Bake b)
    {
        var images = new Dictionary<int, Image>();
        foreach (var (mode, view) in b.Views)
        {
            var img = view.GetTexture().GetImage();
            if (img is null || img.IsEmpty()) { Log.Add($"{b.Visual.Element.Name}: bake picture {mode} not read back: drawn as its mesh"); return null; }
            if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
            images[mode] = img;
        }
        int fp = b.FramePixels;
        var colour = images[Colour];
        var (cover, rects) = Cover(colour, fp);
        if (cover.All(c => c == 0)) { Log.Add($"{b.Visual.Element.Name}: bake shows nothing: drawn as its mesh"); return null; }
        // a light factor of 1 everywhere needs no picture (the shader's default is white)
        if (Uniform(images[Light], colour, 250)) images.Remove(Light);
        // the height picture's green marks a kind that darkens its foot by the ground's occlusion; one channel is kept
        bool groundOcclusion = Marked(images[Height], colour);
        var own = (ShaderMaterial)b.Visual.Materials[0];
        // a kind with the water haze (haze.gdshaderinc) has it as uniforms: the picture applies it by the pixel's height and
        // takes the model's depth, so the water surface covers what lies under it
        var haze = new List<(string, Variant)>();
        foreach (var name in new[] { "haze_top", "haze_bottom", "haze_max" })
        {
            var value = own.GetShaderParameter(name);
            if (value.VariantType == Variant.Type.Nil) value = RenderingServer.ShaderGetParameterDefault(own.Shader.GetRid(), name);
            if (value.VariantType != Variant.Type.Nil) haze.Add((name, value));
        }
        var mat = new ShaderMaterial { Shader = haze.Count > 0 ? depthShader : shader };
        foreach (var (name, value) in haze) mat.SetShaderParameter(name, value);
        mat.SetShaderParameter("impostor_haze", haze.Count > 0);
        var textures = new List<Texture2D>();
        long size = 0;
        foreach (var (mode, img) in images.OrderBy(kv => kv.Key))
        {
            Fill(img, colour, fp);
            if (mode == Height) img.Convert(Image.Format.R8);
            img.GenerateMipmaps();
            if (mode == Colour) KeepCover(img, cover, fp);
            if (DumpFolder is { Length: > 0 } dump) img.SavePng(System.IO.Path.Combine(dump, $"{b.Visual.Element.Name}-{mode}.png"));
            var tex = ImageTexture.CreateFromImage(img);
            textures.Add(tex);
            size += img.GetData().Length;
            mat.SetShaderParameter(mode switch { Colour => "impostor_colour", Normal => "impostor_normal", Light => "impostor_light", _ => "impostor_height" }, tex);
        }
        float texel = 2f * b.Half / fp;
        mat.SetShaderParameter("impostor_has_height", images.ContainsKey(Height));
        mat.SetShaderParameter("impostor_ground_occlusion", groundOcclusion);
        mat.SetShaderParameter("impostor_height_range", new Vector2(b.Visual.Bounds.Position.Y, b.Visual.Bounds.End.Y));
        mat.SetShaderParameter("impostor_frames", Frames);
        mat.SetShaderParameter("impostor_max_lod", MathF.Log2(fp));
        mat.SetShaderParameter("impostor_square", new Vector4(b.Centre.X, b.Centre.Y, b.Centre.Z, b.Half));
        mat.SetShaderParameter("impostor_rects", rects);
        mat.SetShaderParameter("impostor_texel", texel);
        mat.SetShaderParameter("normal_scale", own.GetShaderParameter("normal_scale"));
        mat.SetShaderParameter("receive_shadow", own.GetShaderParameter("receive_shadow"));
        mat.SetShaderParameter("clip_water", own.GetShaderParameter("clip_water"));
        var mesh = RenderingServer.MeshCreate();
        RenderingServer.MeshAddSurfaceFromArrays(mesh, RenderingServer.PrimitiveType.Triangles, QuadArrays());
        RenderingServer.MeshSurfaceSetMaterial(mesh, 0, mat.GetRid());
        // the quad stands up to a radius in front of the centre and reaches a view's half diagonal around it
        float reach = b.Half * (1f + MathF.Sqrt(2f)) + b.Centre.Length();
        RenderingServer.MeshSetCustomAabb(mesh, new Aabb(-Vector3.One * reach, Vector3.One * 2f * reach));
        return new Impostor { Mesh = mesh, Material = mat, Radius = reach, Texel = texel, Bytes = size, Textures = textures.ToArray() };
    }

    static Godot.Collections.Array QuadArrays()
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) };
        arrays[(int)Mesh.ArrayType.TexUV] = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 2, 1, 0, 3, 2 };
        return arrays;
    }

    // the share of covered texels per view and the rectangle each view covers (in its square, 0..1, a texel wider each way);
    // the alpha made 0 or 255 (the bake's cutout leaves nothing between)
    static (float[] Cover, Vector4[] Rects) Cover(Image colour, int fp)
    {
        int ap = Frames * fp;
        var data = colour.GetData();
        var cover = new float[Frames * Frames];
        var lo = new Vector2I[Frames * Frames];
        var hi = new Vector2I[Frames * Frames];
        Array.Fill(lo, new Vector2I(fp, fp));
        Array.Fill(hi, new Vector2I(-1, -1));
        for (int y = 0; y < ap; y++)
            for (int x = 0; x < ap; x++)
            {
                int o = (y * ap + x) * 4 + 3;
                data[o] = data[o] > 4 ? (byte)255 : (byte)0;
                if (data[o] == 0) continue;
                int f = y / fp * Frames + x / fp, lx = x % fp, ly = y % fp;
                cover[f]++;
                lo[f] = new Vector2I(Math.Min(lo[f].X, lx), Math.Min(lo[f].Y, ly));
                hi[f] = new Vector2I(Math.Max(hi[f].X, lx), Math.Max(hi[f].Y, ly));
            }
        colour.SetData(ap, ap, false, Image.Format.Rgba8, data);
        var rects = new Vector4[Frames * Frames];
        for (int i = 0; i < cover.Length; i++)
        {
            cover[i] /= fp * fp;
            rects[i] = hi[i].X < 0 ? new Vector4(0.5f, 0.5f, 0.5f, 0.5f)
                : new Vector4(Math.Max(lo[i].X - 1, 0), Math.Max(lo[i].Y - 1, 0), Math.Min(hi[i].X + 2, fp), Math.Min(hi[i].Y + 2, fp)) / fp;
        }
        return (cover, rects);
    }

    // whether every covered texel of a picture has all three channels at least a value
    // whether a covered texel has its green channel set
    static bool Marked(Image img, Image colour)
    {
        var data = img.GetData();
        var mask = colour.GetData();
        for (int o = 0; o < data.Length; o += 4)
            if (mask[o + 3] != 0 && data[o + 1] > 127) return true;
        return false;
    }

    static bool Uniform(Image img, Image colour, byte least)
    {
        var data = img.GetData();
        var mask = colour.GetData();
        for (int o = 0; o < data.Length; o += 4)
            if (mask[o + 3] != 0 && (data[o] < least || data[o + 1] < least || data[o + 2] < least)) return false;
        return true;
    }

    // the empty texels of each view take the mean of its covered ones, so filtering and mip levels keep the colour
    static void Fill(Image img, Image colour, int fp)
    {
        int ap = Frames * fp;
        var data = img.GetData();
        var mask = colour.GetData();
        for (int fy = 0; fy < Frames; fy++)
            for (int fx = 0; fx < Frames; fx++)
            {
                long r = 0, g = 0, bl = 0, n = 0;
                for (int y = fy * fp; y < (fy + 1) * fp; y++)
                    for (int x = fx * fp; x < (fx + 1) * fp; x++)
                    {
                        int o = (y * ap + x) * 4;
                        if (mask[o + 3] == 0) continue;
                        r += data[o]; g += data[o + 1]; bl += data[o + 2]; n++;
                    }
                if (n == 0) continue;
                byte mr = (byte)(r / n), mg = (byte)(g / n), mb = (byte)(bl / n);
                for (int y = fy * fp; y < (fy + 1) * fp; y++)
                    for (int x = fx * fp; x < (fx + 1) * fp; x++)
                    {
                        int o = (y * ap + x) * 4;
                        if (mask[o + 3] != 0) continue;
                        data[o] = mr; data[o + 1] = mg; data[o + 2] = mb;
                    }
            }
        img.SetData(ap, ap, false, Image.Format.Rgba8, data);
    }

    // every mip level of each view keeps the view's cover at the alpha test (0.5): its alpha scaled so that the same share
    // of its texels passes as at level 0, so a far object neither thins out nor vanishes
    static void KeepCover(Image img, float[] cover, int fp)
    {
        int ap = Frames * fp;
        var data = img.GetData();
        int levels = (int)MathF.Log2(fp);
        var values = new List<byte>();
        for (int level = 1; level <= levels; level++)
        {
            long offset = img.GetMipmapOffset(level);
            int side = ap >> level, frame = fp >> level;
            for (int fy = 0; fy < Frames; fy++)
                for (int fx = 0; fx < Frames; fx++)
                {
                    float want = cover[fy * Frames + fx];
                    if (want <= 0) continue;
                    values.Clear();
                    for (int y = fy * frame; y < (fy + 1) * frame; y++)
                        for (int x = fx * frame; x < (fx + 1) * frame; x++)
                            values.Add(data[offset + (y * side + x) * 4 + 3]);
                    values.Sort((a, c) => c.CompareTo(a));
                    int k = Math.Clamp((int)MathF.Round(want * values.Count), 1, values.Count);
                    float scale = 128f / Math.Max((int)values[k - 1], 1);
                    for (int y = fy * frame; y < (fy + 1) * frame; y++)
                        for (int x = fx * frame; x < (fx + 1) * frame; x++)
                        {
                            long o = offset + (y * side + x) * 4 + 3;
                            data[o] = (byte)Math.Min(255f, data[o] * scale);
                        }
                }
        }
        img.SetData(ap, ap, true, Image.Format.Rgba8, data);
    }

    /// <summary>
    /// Frees the pictures and stops the bakes.
    /// </summary>
    public void Free()
    {
        foreach (var b in running) b.Free();
        running.Clear();
        foreach (var i in made.Values) i.Free();
        made.Clear();
        waiting.Clear();
        asked.Clear();
        bytes = 0;
    }
}
