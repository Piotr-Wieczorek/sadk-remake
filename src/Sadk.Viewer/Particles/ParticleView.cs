using Godot;
using Sadk.Formats.Effects;
using N = System.Numerics;

namespace Sadk.Viewer.Particles;

/// <summary>
/// ai::render::ParticleManager for the viewer (sadk-resurrected docs/sim/particles.md §2.7, §3.8 - §3.10, §4): the
/// live emitters, their deletion, the frustum test, the update and one mesh per emitter rebuilt every frame from
/// the six-vertex quads of the original's builders. Emitter positions are in the original's world; the meshes are
/// in Godot's (z negated).
/// </summary>
public partial class ParticleView : Node3D
{
    /// <summary>
    /// The effect name table (EffectScriptMgr::ScanEffectNames S 00686af0): every *.pfx of the effect folder, by
    /// lower-case base name; mods add effects by adding files.
    /// </summary>
    readonly Dictionary<string, string> effectFiles = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, PfxFile> loaded = new(StringComparer.OrdinalIgnoreCase);
    readonly List<Entry> entries = new();
    readonly ShaderMaterial?[] passMaterials = new ShaderMaterial?[6];
    readonly Texture2D? atlas, sphereNormal;
    /// <summary>
    /// The half texel of the atlas (ParticleQuad +0x1c, 0.5 / width and 0.5 / height).
    /// </summary>
    readonly Vector2 halfTexel = new(0.5f / 512, 0.5f / 512);
    public readonly List<string> Log = new();
    public uint Layers = 1;
    /// <summary>
    /// The device fog range of the distance fade (§3.10): the environment's fog start and end.
    /// </summary>
    public float FogStart, FogEnd;

    sealed class Entry
    {
        public required ParticleEmitter Emitter;
        public required MeshInstance3D Instance;
        public required ArrayMesh Mesh;
        public ShaderMaterial? Material;
    }

    public IEnumerable<string> EffectNames => effectFiles.Keys.Order(StringComparer.OrdinalIgnoreCase);
    public int EmitterCount => entries.Count;

    public ParticleView(string effectsFolder, string atlasPath, string sphereNormalPath)
    {
        if (Directory.Exists(effectsFolder))
            foreach (var f in Directory.EnumerateFiles(effectsFolder, "*.pfx").Order(StringComparer.Ordinal))
                effectFiles.TryAdd(Path.GetFileNameWithoutExtension(f), f);
        else Log.Add($"effect folder {effectsFolder} not found");
        atlas = TextureLoader.Load(atlasPath, Log);
        sphereNormal = TextureLoader.Load(sphereNormalPath, Log);
    }

    public ParticleView() : this("", "", "") { }

    /// <summary>
    /// LoadEffectByName S 00685bb0 + LoadEmitterFile S 004e0950: a fresh emitter from the file (every start loads
    /// the file again in the original; the parsed definition is shared here, which changes nothing).
    /// </summary>
    public ParticleEmitter? Load(string name, float managerTime)
    {
        if (!loaded.TryGetValue(name, out var def))
        {
            if (!effectFiles.TryGetValue(name, out var path)) { Log.Add($"effect {name} not found"); return null; }
            try { def = PfxFile.Load(path); }
            catch (Exception e) { Log.Add($"effect {name}: {e.Message}"); return null; }
            loaded[name] = def;
        }
        var em = new ParticleEmitter(def, name, managerTime);
        var mesh = new ArrayMesh();
        var mi = new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = Layers };
        AddChild(mi);
        entries.Add(new Entry { Emitter = em, Instance = mi, Mesh = mesh, Material = MaterialFor(def) });
        return em;
    }

    /// <summary>
    /// Particles::StartByIndex S 006964c0: load, switches, position and rotation, Restart(startTime), then the
    /// reseed with the start position.
    /// </summary>
    public ParticleEmitter? Start(string name, bool active, bool emitting, float startTime, N.Vector3 pos, float managerTime)
    {
        var em = Load(name, managerTime);
        if (em is null) return null;
        em.Active = active;
        em.Emitting = emitting;
        em.SetPosition(pos);
        em.Rotation = N.Quaternion.Identity;
        em.Restart(startTime);
        em.Reseed((int)(pos.X + pos.Y + pos.Z));
        return em;
    }

    /// <summary>
    /// ParticleManager::RemoveEmitter S 004dfd40 (an owner lets go of its emitter for good).
    /// </summary>
    public void Remove(ParticleEmitter em)
    {
        int i = entries.FindIndex(e => e.Emitter == em);
        if (i < 0) return;
        entries[i].Instance.QueueFree();
        entries.RemoveAt(i);
    }

    public void Clear()
    {
        foreach (var e in entries) e.Instance.QueueFree();
        entries.Clear();
    }

    ShaderMaterial? MaterialFor(PfxFile def)
    {
        if (def.Renderer == PfxRenderer.Default) return null;          // one point per particle; no shipped effect
        int pass = def.PassIndex is >= 0 and <= 5 ? def.PassIndex : 0;
        bool billboard = def.Renderer is PfxRenderer.Decal or PfxRenderer.TexAnim;
        // pass 2 needs its own material for the emitter's bounds; the others share one per pass and kind
        if (pass != 2 && billboard && passMaterials[pass] is { } shared) return shared;
        var m = new ShaderMaterial { Shader = ShaderFiles.Particle(pass) };
        // a texture that did not load stays unset (the shader's default)
        if (atlas is not null)
        {
            m.SetShaderParameter("atlas", atlas);
            m.SetShaderParameter("atlas_raw", atlas);
        }
        if (sphereNormal is not null) m.SetShaderParameter("sphere_normal", sphereNormal);
        m.SetShaderParameter("billboard", billboard);
        if (pass != 2 && billboard) passMaterials[pass] = m;
        return m;
    }

    /// <summary>
    /// One frame (§4 steps 3 and 4): ParticleManager::CullAndSortEmitters S 004e0660 deletes the emitters that have
    /// shown a particle and show none (or are switched off), then every active emitter whose bounds are in the view
    /// is updated at <c>now</c> (RenderAll S 004dfdc0) and its quads are built. The scene's fog does not apply.
    /// </summary>
    public void Frame(Camera3D camera, float now)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i].Emitter;
            if (e.AutoDelete == 1 && (e.VisibleCount == 0 || !e.Active))
            {
                entries[i].Instance.QueueFree();
                entries.RemoveAt(i);
            }
        }
        var planes = camera.GetFrustum();
        var cg = camera.GlobalPosition;
        var cam = new N.Vector3(cg.X, cg.Y, -cg.Z);
        foreach (var en in entries)
        {
            var e = en.Emitter;
            en.Instance.Layers = Layers;
            if (!e.Active || !InFrustum(planes, Bounds(e)))
            {
                en.Instance.Visible = false;
                continue;
            }
            e.Update(now, cam);
            Build(en);
        }
    }

    static Aabb Bounds(ParticleEmitter e)
    {
        var lo = e.BoundsMin; var hi = e.BoundsMax;
        if (lo.X > hi.X) return new Aabb(new Vector3(e.Position.X, e.Position.Y, -e.Position.Z), Vector3.Zero);
        return new Aabb(new Vector3(lo.X, lo.Y, -hi.Z), new Vector3(hi.X - lo.X, hi.Y - lo.Y, hi.Z - lo.Z));
    }

    /// <summary>
    /// The box is outside when all its corners lie in front of one plane (Godot's frustum planes face outward).
    /// </summary>
    public static bool InFrustum(Godot.Collections.Array<Plane> planes, Aabb b)
    {
        foreach (var p in planes)
        {
            bool allOut = true;
            for (int k = 0; k < 8 && allOut; k++) allOut = p.DistanceTo(b.GetEndpoint(k)) > 0;
            if (allOut) return false;
        }
        return true;
    }

    /// <summary>
    /// FillVertices S 004f0530 with the builders of §3.10: per visible particle, far to near, six vertices; colour
    /// = (curColor.rgb, curColor.a * fade) clamped and packed to 8 bits.
    /// </summary>
    void Build(Entry en)
    {
        var e = en.Emitter;
        var def = e.Def;
        en.Mesh.ClearSurfaces();
        int n = e.Sorted.Count;
        if (n == 0 || en.Material is null) { en.Instance.Visible = false; return; }
        en.Instance.Visible = true;
        var pos = new Vector3[n * 6];
        var col = new Color[n * 6];
        var uv = new Vector2[n * 6];
        var corner = new Vector2[n * 6];
        var half = new float[n * 6];
        float s2 = FogStart * FogStart, e2 = FogEnd * FogEnd;
        bool billboard = def.Renderer is PfxRenderer.Decal or PfxRenderer.TexAnim;
        bool anim = def.Renderer is PfxRenderer.TexAnim or PfxRenderer.GroundDecalAnimated;
        int v = 0;
        foreach (var p in e.Sorted)
        {
            float fade = e2 > s2 ? 1 - (p.CamDistSq - s2) / (e2 - s2) : 1;
            var c = new Color(Pack(p.CurColor.X), Pack(p.CurColor.Y), Pack(p.CurColor.Z), Pack(p.CurColor.W * fade));
            float u0, u1, v0, v1;
            if (anim)
            {
                int k = (int)((def.NumFrames - 1) * p.LifeT + 0.5f);
                float w = def.TexMax.X - def.TexMin.X;
                u0 = def.TexMin.X + k * w; u1 = def.TexMax.X + k * w; v0 = def.TexMin.Y; v1 = def.TexMax.Y;
            }
            else
            {
                var h = def.Renderer == PfxRenderer.Decal ? halfTexel : Vector2.Zero;
                u0 = def.TexMin.X + h.X; u1 = def.TexMax.X + h.X; v0 = def.TexMin.Y + h.Y; v1 = def.TexMax.Y + h.Y;
            }
            float s = p.CurSize / 2;
            var P = p.CurPos;
            // the corners in the original's order: (-1, 1), (-1, -1), (1, 1), (1, -1), (1, 1), (-1, -1)
            ReadOnlySpan<(int X, int Y)> cs = [(-1, 1), (-1, -1), (1, 1), (1, -1), (1, 1), (-1, -1)];
            N.Vector3 A = default, B = default;
            if (!billboard)
            {
                // the horizontal direction of the curved velocity, (0, 0, 1) when it has none; axes up x d and d
                var d = new N.Vector3(p.CurVelocity.X, 0, p.CurVelocity.Z);
                d = d.X == 0 && d.Z == 0 ? new N.Vector3(0, 0, 1) : N.Vector3.Normalize(d);
                A = new N.Vector3(d.Z, 0, -d.X);
                B = d;
            }
            foreach (var (cx, cy) in cs)
            {
                var w = billboard ? P : P + s * (cx * A + cy * B);
                pos[v] = new Vector3(w.X, w.Y, -w.Z);
                col[v] = c;
                uv[v] = new Vector2(cx < 0 ? u0 : u1, cy > 0 ? v0 : v1);
                corner[v] = new Vector2(cx, cy);
                half[v] = s;
                v++;
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos;
        arrays[(int)Mesh.ArrayType.Color] = col;
        arrays[(int)Mesh.ArrayType.TexUV] = uv;
        arrays[(int)Mesh.ArrayType.TexUV2] = corner;
        arrays[(int)Mesh.ArrayType.Custom0] = half;
        en.Mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null,
            (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        if (def.PassIndex == 2)
        {
            // VOLUME_MIN and VOLUME_EX of the emitter's bounds, the size at least 0.001 per axis (RenderAll)
            en.Material.SetShaderParameter("volume_min_y", e.BoundsMin.Y);
            en.Material.SetShaderParameter("volume_ex_y", MathF.Max(e.BoundsMax.Y - e.BoundsMin.Y, 0.001f));
        }
        en.Mesh.SurfaceSetMaterial(0, en.Material);
        // the quads are expanded in the shader: the emitter's bounds hold every particle with its size
        var b = Bounds(e);
        en.Instance.CustomAabb = b.Grow(0.01f);
    }

    /// <summary>
    /// D3DCOLOR packing: clamp to 0..1, times 255, rounded.
    /// </summary>
    static float Pack(float x) => MathF.Round(Math.Clamp(x, 0, 1) * 255) / 255;
}
