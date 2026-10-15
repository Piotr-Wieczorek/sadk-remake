using Godot;
using Sadk.Formats.Kex;
using NVec3 = System.Numerics.Vector3;
using NQuat = System.Numerics.Quaternion;

namespace Sadk.Viewer;

/// <summary>
/// Turns KEX data into Godot nodes. Everything below the returned root stays in the file's own space
/// (right-handed, Z up, row-vector matrices read as column-vector transforms); only the root rotates it to
/// Godot's Y up and applies 1 / unitScale.
/// </summary>
public static class KexScene
{
    public static readonly string SkeletonNode = "Skeleton";

    /// <summary>
    /// The client's import transform for every shipped file (animation-models.md §3.1 step 6): a file point
    /// (x, y, z) becomes the engine point (-y, z, x), left-handed with Y up; Godot is the same with z negated,
    /// so the file point lands at (-y, z, -x). Both handedness flips cancel: this is a plain rotation.
    /// Textures by file name, loaded once per run.
    /// </summary>
    public static readonly Dictionary<string, Texture2D?> SharedTextures = new(StringComparer.OrdinalIgnoreCase);

    public static readonly Basis FileToGodot = new(new Vector3(0, 0, -1), new Vector3(-1, 0, 0), new Vector3(0, 1, 0));

    /// <summary>
    /// The root transform for a file loaded with the given model scale: B * (modelScale / file.unitScale).
    /// </summary>
    public static Transform3D Import(KexFile file, float modelScale = 1f)
    {
        float s = modelScale / (file.UnitScale > 0 ? file.UnitScale : 1f);
        return new Transform3D(FileToGodot.Scaled(new Vector3(s, s, s)), Vector3.Zero);
    }

    /// <summary>
    /// Chooses the material of one subset instead of the default diffuse material (settlers, buildings); null keeps
    /// the default.
    /// </summary>
    public delegate Material? MaterialHook(KexMesh mesh, KexMaterial material);

    /// <param name="model">the parsed scene</param>
    /// <param name="skeleton">the skeleton its bones bind to, or null for a rigid model</param>
    /// <param name="install">where textures are looked up</param>
    /// <param name="log">notes about the build, one line each</param>
    /// <param name="modelScale">a scale on top of the file's unit scale</param>
    /// <param name="materials">chooses a subset's material instead of the default one</param>
    /// <param name="rigid">every vertex follows its first bone with weight 1, as the original's buildings do
    /// (house_shader.fx reads BLENDINDICES.x only)</param>
    public static Node3D Build(KexFile model, KexSkeleton? skeleton, GameInstall install, List<string> log, float modelScale = 1f,
        MaterialHook? materials = null, bool rigid = false)
    {
        var root = new Node3D { Name = "Model" };
        root.Transform = Import(model, modelScale);

        Skeleton3D? skel = null;
        if (skeleton is not null)
        {
            skel = new Skeleton3D { Name = SkeletonNode };
            foreach (var b in skeleton.Bones)
            {
                int i = skel.AddBone(b.Name);
                if (b.Parent >= 0) skel.SetBoneParent(i, b.Parent);
                skel.SetBoneRest(i, Local(b.Key.Position, b.Key.Rotation));
            }
            skel.ResetBonePoses();
            root.AddChild(skel);
        }

        AddMeshes(root, skel, skeleton, model, install, log, modelScale, materials, rigid);
        return root;
    }

    /// <summary>
    /// Builds the meshes of <c>model</c> into <c>root</c> (an existing Build result): skinned ones on <c>skel</c>, the others below
    /// <c>root</c>. A settler's level-of-detail files go onto the skeleton of its first mesh file this way. Returns the
    /// mesh instances added.
    /// </summary>
    public static List<MeshInstance3D> AddMeshes(Node3D root, Skeleton3D? skel, KexSkeleton? skeleton, KexFile model, GameInstall install,
        List<string> log, float modelScale = 1f, MaterialHook? materials = null, bool rigid = false)
    {
        var added = new List<MeshInstance3D>();
        var textures = SharedTextures;
        // the import scale stays in the root transform: normals 1 / s long as the original bakes them (normal_scale)
        float s = modelScale / (model.UnitScale > 0 ? model.UnitScale : 1f);
        foreach (var m in model.Meshes)
        {
            var mesh = BuildMesh(m, install, textures, log, true, materials, rigid);
            if (mesh is null) continue;
            SetNormalScale(mesh, 1 / (s * s));
            var mi = new MeshInstance3D { Name = Safe(m.Name), Mesh = mesh };
            added.Add(mi);
            bool skinned = m.BoneNames.Count > 0 && m.Stream(KexStreamType.BoneIndices) is not null;
            if (skinned && skel is not null && skeleton is not null)
            {
                var skin = new Skin();
                foreach (var name in m.BoneNames)
                {
                    int bi = skeleton.FindBone(name);
                    if (bi < 0) { log.Add($"mesh {m.Name}: bone {name} is not in the skeleton"); bi = 0; }
                    skin.AddBind(bi, InverseBind(skeleton.Bones[bi].InverseBind));
                }
                mi.Skin = skin;
                skel.AddChild(mi);
                mi.Skeleton = "..";
            }
            else
            {
                if (skinned) log.Add($"mesh {m.Name}: skinned, but no skeleton found; shown unskinned");
                root.AddChild(mi);
            }
        }
        return added;
    }

    /// <summary>
    /// All meshes of a file as one static mesh (map objects: no skeleton), its vertices taken through <c>bake</c>
    /// (the import transform, so the shaders see the original's model space).
    /// </summary>
    public static ArrayMesh? BuildStatic(KexFile file, GameInstall install, List<string> log, Transform3D bake)
    {
        var textures = SharedTextures;
        ArrayMesh? all = null;
        foreach (var m in file.Meshes)
        {
            var one = BuildMesh(m, install, textures, log, skinned: false);
            if (one is null) continue;
            all ??= new ArrayMesh();
            for (int i = 0; i < one.GetSurfaceCount(); i++)
            {
                var arrays = one.SurfaceGetArrays(i);
                arrays[(int)Mesh.ArrayType.Custom0] = new Variant();      // the third UV set: buildings only
                var v = (Vector3[])arrays[(int)Mesh.ArrayType.Vertex];
                for (int k = 0; k < v.Length; k++) v[k] = bake * v[k];
                arrays[(int)Mesh.ArrayType.Vertex] = v;
                if (arrays[(int)Mesh.ArrayType.Normal].VariantType != Variant.Type.Nil)
                {
                    var n = (Vector3[])arrays[(int)Mesh.ArrayType.Normal];
                    for (int k = 0; k < n.Length; k++) n[k] = (bake.Basis * n[k]).Normalized();
                    arrays[(int)Mesh.ArrayType.Normal] = n;
                }
                all.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                all.SurfaceSetMaterial(all.GetSurfaceCount() - 1, one.SurfaceGetMaterial(i));
            }
        }
        // the vertices carry the bake's scale and the normals are unit: the original's are 1 / s long
        float s = bake.Basis.Scale.X;
        if (all is not null && s > 0) SetNormalScale(all, 1 / s);
        return all;
    }

    static void SetNormalScale(ArrayMesh mesh, float factor)
    {
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            (mesh.SurfaceGetMaterial(i) as ShaderMaterial)?.SetShaderParameter("normal_scale", factor);
    }

    static ArrayMesh? BuildMesh(KexMesh m, GameInstall install, Dictionary<string, Texture2D?> textures, List<string> log, bool skinned = true,
        MaterialHook? materials = null, bool rigid = false)
    {
        var posStream = m.Stream(KexStreamType.Position);
        if (posStream is null || m.Materials.Count == 0) return null;
        var pos = posStream.AsVector3().Select(V).ToArray();
        var nrm = m.Stream(KexStreamType.Normal)?.AsVector3().Select(n => V(NVec3.Normalize(n))).ToArray();
        var uv = m.Stream(KexStreamType.TexCoord0)?.AsVector2().Select(t => new Vector2(t.X, t.Y)).ToArray();
        // the second set (buildings: the light map) as UV2, the third (buildings: the colour map) in CUSTOM0
        var uv2 = m.Stream(KexStreamType.TexCoord1)?.AsVector2().Select(t => new Vector2(t.X, t.Y)).ToArray();
        float[]? uv3 = null;
        if (m.Stream(KexStreamType.TexCoord2)?.AsVector2() is { } t2 && t2.Length == pos.Length)
        {
            uv3 = new float[t2.Length * 2];
            for (int k = 0; k < t2.Length; k++) { uv3[2 * k] = t2[k].X; uv3[2 * k + 1] = t2[k].Y; }
        }
        // stream 3: one D3DCOLOR per vertex, bytes b, g, r, a
        Color[]? col = null;
        if (m.Stream(KexStreamType.Color) is { } cs && cs.Data.Length == 4 * m.VertexCount)
        {
            col = new Color[m.VertexCount];
            for (int k = 0; k < col.Length; k++)
                col[k] = new Color(cs.Data[4 * k + 2] / 255f, cs.Data[4 * k + 1] / 255f, cs.Data[4 * k] / 255f, cs.Data[4 * k + 3] / 255f);
        }
        int[]? bones = null; float[]? weights = null;
        if (skinned && m.Stream(KexStreamType.BoneIndices) is { } bs && m.Stream(KexStreamType.BoneWeights) is { } ws)
        {
            bones = bs.AsBytes().Select(b => (int)b).ToArray();
            var w = ws.AsVector4();
            weights = new float[w.Length * 4];
            if (rigid)
                for (int i = 0; i < w.Length; i++) weights[i * 4] = 1;
            else for (int i = 0; i < w.Length; i++)
            {
                float sum = w[i].X + w[i].Y + w[i].Z + w[i].W;   // CMesh::FillVertices divides by the sum
                if (sum <= 0) sum = 1;
                weights[i * 4] = w[i].X / sum; weights[i * 4 + 1] = w[i].Y / sum;
                weights[i * 4 + 2] = w[i].Z / sum; weights[i * 4 + 3] = w[i].W / sum;
            }
        }

        var mesh = new ArrayMesh();
        foreach (var mat in m.Materials)
        {
            if (mat.TriangleCount == 0) continue;
            int start = (int)mat.StartIndex, count = (int)mat.TriangleCount * 3;
            if (start + count > m.Indices.Length) { log.Add($"mesh {m.Name}: material {mat.Name} out of range"); continue; }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = pos;
            if (nrm is not null) arrays[(int)Mesh.ArrayType.Normal] = nrm;
            if (uv is not null) arrays[(int)Mesh.ArrayType.TexUV] = uv;
            if (uv2 is not null && uv2.Length == pos.Length) arrays[(int)Mesh.ArrayType.TexUV2] = uv2;
            if (uv3 is not null) arrays[(int)Mesh.ArrayType.Custom0] = uv3;
            if (col is not null) arrays[(int)Mesh.ArrayType.Color] = col;
            if (bones is not null && weights is not null)
            {
                arrays[(int)Mesh.ArrayType.Bones] = bones;
                arrays[(int)Mesh.ArrayType.Weights] = weights;
            }
            // Front faces are counter-clockwise on screen in the original (D3DCULL_CW) and the import keeps the
            // file's order (two swaps, animation-models.md §3.1 step 5 and §3.2 step 3); Godot's front faces are
            // clockwise, so every triangle is reversed.
            var idx = new int[count];
            for (int k = 0; k < count; k += 3)
            {
                idx[k] = (int)m.Indices[start + k];
                idx[k + 1] = (int)m.Indices[start + k + 2];
                idx[k + 2] = (int)m.Indices[start + k + 1];
            }
            arrays[(int)Mesh.ArrayType.Index] = idx;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, uv3 is null ? 0
                : (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, materials?.Invoke(m, mat) ?? Material(mat, install, textures, log));
        }
        return mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    /// <summary>
    /// The diffuse texture under the original's light (OriginalLight), alpha-tested when it has alpha.
    /// The meta "alpha" tells MapScene which shader a blend-mode copy needs.
    /// </summary>
    static ShaderMaterial Material(KexMaterial mat, GameInstall install, Dictionary<string, Texture2D?> textures, List<string> log)
    {
        var file = mat.TextureFile("DiffuseColor");
        Texture2D? tex = null;
        if (file is not null && !textures.TryGetValue(file, out tex))
        {
            tex = LoadTexture(file, install, log);
            textures[file] = tex;
        }
        bool alpha = tex?.HasMeta("alpha") == true;
        var sm = new ShaderMaterial { Shader = ShaderFiles.Object(new ShaderFiles.ObjectStyle(0, alpha)) };
        sm.SetMeta("alpha", alpha);
        if (tex is not null) { sm.SetShaderParameter("albedo_tex", tex); sm.SetShaderParameter("has_tex", true); }
        else sm.SetShaderParameter("tint", file is null ? new Vector3(0.7f, 0.7f, 0.7f) : new Vector3(1f, 0.3f, 1f));
        return sm;
    }

    /// <summary>
    /// A texture of a material, by file name, loaded once per run.
    /// </summary>
    public static Texture2D? Texture(string file, GameInstall install, List<string> log)
    {
        if (SharedTextures.TryGetValue(file, out var t)) return t;
        return SharedTextures[file] = LoadTexture(file, install, log);
    }

    static Texture2D? LoadTexture(string file, GameInstall install, List<string> log)
    {
        var path = install.Texture(file);
        if (path is null) { log.Add($"texture {file} not found"); return null; }
        return TextureLoader.Load(path, log);
    }

    /// <summary>
    /// The file's animations as Godot animations on the skeleton's bones, keyed at i * length / keyCount and
    /// looped back to key 0 (KAnimation::ComputeKeyInterp, animation-models.md §3.4).
    /// </summary>
    public static Animation BuildAnimation(KexAnimation a, KexSkeleton skeleton, string skeletonPath)
    {
        var anim = new Animation { Length = a.Length > 0 ? a.Length : 1f, LoopMode = Animation.LoopModeEnum.Linear };
        float step = a.KeyCount > 0 ? (float)anim.Length / a.KeyCount : 0;     // Animation.Length is a double in Godot 4.7
        foreach (var t in a.Tracks)
        {
            if (skeleton.FindBone(t.Bone) < 0) continue;     // KAnimationControl ignores tracks without a bone
            if (t.Positions is null && t.Rotations is null) continue;   // no channel left after the bake: no contribution
            var path = new NodePath($"{skeletonPath}:{t.Bone}");
            // A sampled pose without a position (or rotation) channel has that flag clear, and
            // KBoneKey_ToMat4 then uses no translation (identity rotation) instead of the bind pose (§3.4, §3.5).
            int pt = anim.AddTrack(Animation.TrackType.Position3D);
            anim.TrackSetPath(pt, path);
            int rt = anim.AddTrack(Animation.TrackType.Rotation3D);
            anim.TrackSetPath(rt, path);
            for (int i = 0; i < a.KeyCount; i++)
            {
                anim.PositionTrackInsertKey(pt, i * step, t.Positions is null ? Vector3.Zero : V(t.Positions[i]));
                anim.RotationTrackInsertKey(rt, i * step, t.Rotations is null ? Quaternion.Identity : Q(t.Rotations[i]));
            }
        }
        return anim;
    }

    static Transform3D Local(NVec3 p, NQuat q) => new(new Basis(Q(q)), V(p));

    // The file's row-vector 4x4 read as a column-vector transform: its rows 0-2 become the basis columns,
    // elements 12-14 the origin (animation-models.md §2.1, §3.6: skin = inverseBind * world).
    static Transform3D InverseBind(float[] m) =>
        new(new Basis(new Vector3(m[0], m[1], m[2]), new Vector3(m[4], m[5], m[6]), new Vector3(m[8], m[9], m[10])),
            new Vector3(m[12], m[13], m[14]));

    static Vector3 V(NVec3 v) => new(v.X, v.Y, v.Z);
    // The row-vector matrix of a quaternion is the usual rotation matrix transposed (§2.1), so as a
    // column-vector rotation it is the quaternion itself.
    static Quaternion Q(NQuat q) { var g = new Quaternion(q.X, q.Y, q.Z, q.W); return g.LengthSquared() > 0 ? g.Normalized() : Quaternion.Identity; }
    static string Safe(string n) => string.IsNullOrEmpty(n) ? "Mesh" : n.Replace(':', '_').Replace('/', '_').Replace('.', '_');
}
