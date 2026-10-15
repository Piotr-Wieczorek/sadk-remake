using System.Numerics;
using Sadk.Formats.Kex;

namespace Sadk.Formats.Gltf;

/// <summary>
/// A KEX file (read with the client's load-time bake, <c>KexReader.Parse(bytes, bake: true)</c>) as a SadkModel: what
/// the original's loader holds after <c>KScene_LoadFile</c> for model scale 1.0 (animation-models.md §3.1), in Godot's
/// axes with every triangle in Godot's order (assets.md §6.3). The converter and the runtime's raw <c>.kex</c> loader both
/// use it, so a mod's raw KEX gives the same model as a converted one.
/// <para>
/// Besides the axes change, the conversion does what the original's loader does to the values (FillVertices
/// normalises normals and divides weights by their sum, TransformKeys makes rotation keys sign-continuous) and a few
/// repairs that change nothing the original draws, so that the output is valid glTF:
/// </para>
/// <list type="bullet">
/// <item><description>normals of zero length or not finite (101 + 13 vertices in seven buildings, one item, three lobby objects) take
/// the normal of their faces;</description></item>
/// <item><description>weights below zero (down to -9.3e-8, 2,924 vertices) become 0; a joint of weight 0 becomes 0; a joint used
/// twice in a vertex (bear.KEX: 5,5,5,5) is merged into its first slot; a bone name listed twice in a mesh (six
/// ship meshes list <c>root</c> twice) is used by its first index. Linear blend skinning gives the same positions.</description></item>
/// <item><description>a track without channels after the bake (25 tracks) is dropped: it never contributes (§3.5).</description></item>
/// </list>
/// </summary>
public static class KexToModel
{
    /// <param name="kex">the parsed scene</param>
    /// <param name="resolveTexture">bare texture file name → logical path, or null when not found</param>
    /// <param name="log">notes about repairs, one line each</param>
    public static SadkModel Convert(KexFile kex, Func<string, string?>? resolveTexture = null, List<string>? log = null)
    {
        var tf = new ImportTransform(kex.AxisX, kex.AxisY, kex.AxisZ, kex.Origin, kex.UnitScale);
        var model = new SadkModel
        {
            Name = kex.Name,
            Source = new SadkSource { AxisX = kex.AxisX, AxisY = kex.AxisY, AxisZ = kex.AxisZ, Origin = kex.Origin, UnitScale = kex.UnitScale },
        };
        foreach (var m in kex.Meshes) model.Meshes.Add(Mesh(m, tf, resolveTexture, log));
        foreach (var s in kex.Skeletons) model.Skeletons.Add(Skeleton(s, tf));
        foreach (var a in kex.Animations) model.Animations.Add(Animation(a, tf, log));
        return model;
    }

    static SadkMesh Mesh(KexMesh m, ImportTransform tf, Func<string, string?>? resolve, List<string>? log)
    {
        int n = m.VertexCount;
        var mesh = new SadkMesh { Name = m.Name, ExportName = m.ExportName };
        var pos = Stream(m, KexStreamType.Position, 12)?.AsVector3() ?? throw new InvalidDataException($"mesh {m.Name}: no position stream");
        mesh.Positions = new Vector3[n];
        for (int i = 0; i < n; i++) mesh.Positions[i] = tf.Point(pos[i]);
        foreach (uint i in m.Indices)
            if (i >= n) throw new InvalidDataException($"mesh {m.Name}: index {i} of {n} vertices");

        if (Stream(m, KexStreamType.Normal, 12)?.AsVector3() is { } nrm)
        {
            mesh.Normals = new Vector3[n];
            var bad = new List<int>();
            for (int i = 0; i < n; i++)
            {
                var v = tf.Direction(nrm[i]);
                float l = v.Length();
                if (l > 1e-6f && float.IsFinite(l)) mesh.Normals[i] = v / l;
                else bad.Add(i);
            }
            if (bad.Count > 0)
            {
                FaceNormals(mesh, m.Indices, tf, bad);
                log?.Add($"mesh {m.Name}: {bad.Count} normals of zero length or not finite, replaced by the normal of their faces");
            }
        }
        if (Stream(m, KexStreamType.Tangent, 12)?.AsVector3() is { } tan)
        {
            mesh.Tangents = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                var v = tf.Direction(tan[i]);
                float l = v.Length();
                mesh.Tangents[i] = l > 1e-6f && float.IsFinite(l) ? v / l : Vector3.Zero;
            }
        }
        if (Stream(m, KexStreamType.Color, 4) is { } col)
        {
            // one D3DCOLOR per vertex: bytes b, g, r, a
            mesh.Colors = new Vector4[n];
            var d = col.Data;
            for (int i = 0; i < n; i++)
                mesh.Colors[i] = Unorm.U8(d[4 * i + 2], d[4 * i + 1], d[4 * i], d[4 * i + 3]);
        }
        for (int k = 0; k < 4; k++)
        {
            var s = Stream(m, (KexStreamType)((int)KexStreamType.TexCoord0 + k), 8);
            if (s is null)
            {
                for (int j = k + 1; j < 4; j++)
                    if (m.Stream((KexStreamType)((int)KexStreamType.TexCoord0 + j)) is not null)
                        throw new InvalidDataException($"mesh {m.Name}: UV set {j} without set {k}");
                break;
            }
            mesh.TexCoords.Add(s.AsVector2());
        }

        mesh.BoneNames.AddRange(m.BoneNames);
        var bi = Stream(m, KexStreamType.BoneIndices, 4);
        var bw = Stream(m, KexStreamType.BoneWeights, 16);
        if (m.BoneNames.Count > 0 && bi is not null && bw is not null) Skin(mesh, bi.Data, bw.AsVector4(), m.Name);
        else if (m.BoneNames.Count > 0 || bi is not null || bw is not null)
            log?.Add($"mesh {m.Name}: bone names and bone streams do not go together; not skinned");

        if (m.Materials.Count == 0)
            mesh.Primitives.Add(new SadkPrimitive { Indices = Triangles(m.Indices, 0, m.Indices.Length, tf) });
        foreach (var km in m.Materials)
        {
            var mat = new SadkMaterial { Name = km.Name, ExportName = km.ExportName };
            foreach (var (usage, file) in km.Textures)
            {
                int cut = file.LastIndexOfAny(new[] { '\\', '/' });
                var bare = cut >= 0 ? file[(cut + 1)..] : file;
                mat.Textures.Add(new SadkTexture(usage, bare, resolve?.Invoke(bare)));
            }
            // startIndex and triangleCount: the material's subset (§2.4); a zero count is skipped by the original
            // whatever its start (RS_Wheatfield01.KEX has 3998580 + 0).
            long start = km.StartIndex, count = (long)km.TriangleCount * 3;
            if (count > 0 && start + count > m.Indices.Length)
            {
                log?.Add($"mesh {m.Name}: material {km.Name} ({start} + {count}) runs past the {m.Indices.Length} indices; cut");
                count = Math.Max(0, m.Indices.Length - start) / 3 * 3;
            }
            mesh.Primitives.Add(new SadkPrimitive
            {
                Material = mat,
                Indices = count > 0 ? Triangles(m.Indices, (int)start, (int)count, tf) : Array.Empty<uint>(),
            });
        }
        return mesh;
    }

    static KexStream? Stream(KexMesh m, KexStreamType type, int size)
    {
        var s = m.Stream(type);
        if (s is not null && s.Data.Length != (long)size * m.VertexCount)
            throw new InvalidDataException($"mesh {m.Name}: stream {type} has {s.Data.Length} bytes for {m.VertexCount} vertices");
        return s;
    }

    /// <summary>
    /// The material's triangles, each reversed when the axes change keeps handedness: in the file's order the front
    /// faces are counter-clockwise in a right-handed frame (the original swaps twice and culls clockwise, §3.1 step
    /// 6, §3.2; the stored normals agree for 1,483,561 of 1,489,485 triangles), Godot's front faces are clockwise.
    /// </summary>
    static uint[] Triangles(uint[] src, int start, int count, ImportTransform tf)
    {
        var dst = new uint[count];
        for (int k = 0; k < count; k += 3)
        {
            dst[k] = src[start + k];
            dst[k + 1] = src[start + k + (tf.ReverseTriangles ? 2 : 1)];
            dst[k + 2] = src[start + k + (tf.ReverseTriangles ? 1 : 2)];
        }
        return dst;
    }

    /// <summary>
    /// Area-weighted normals of the faces around each listed vertex; up where those faces have no area.
    /// </summary>
    static void FaceNormals(SadkMesh mesh, uint[] fileIndices, ImportTransform tf, List<int> vertices)
    {
        var want = new Dictionary<int, Vector3>();
        foreach (int v in vertices) want[v] = Vector3.Zero;
        var p = mesh.Positions;
        float side = tf.ReverseTriangles ? 1f : -1f;
        for (int k = 0; k + 2 < fileIndices.Length; k += 3)
        {
            int a = (int)fileIndices[k], b = (int)fileIndices[k + 1], c = (int)fileIndices[k + 2];
            if (!want.ContainsKey(a) && !want.ContainsKey(b) && !want.ContainsKey(c)) continue;
            var f = Vector3.Cross(p[b] - p[a], p[c] - p[a]) * side;
            if (!float.IsFinite(f.X + f.Y + f.Z)) continue;
            foreach (int v in new[] { a, b, c })
                if (want.TryGetValue(v, out var s)) want[v] = s + f;
        }
        foreach (var (v, s) in want)
        {
            float l = s.Length();
            mesh.Normals![v] = l > 1e-12f && float.IsFinite(l) ? s / l : Vector3.UnitY;
        }
    }

    /// <summary>
    /// Joints and weights as the original blends them: weights divided by their sum (<c>CMesh::FillVertices</c>), joints
    /// indexing the mesh's bone list, which is bound to the skeleton by name (§3.6).
    /// </summary>
    static void Skin(SadkMesh mesh, byte[] joints, Vector4[] weights, string name)
    {
        int n = mesh.VertexCount;
        var first = new int[mesh.BoneNames.Count];
        for (int i = 0; i < first.Length; i++) first[i] = mesh.BoneNames.IndexOf(mesh.BoneNames[i]);
        mesh.Joints = new ushort[4 * n];
        mesh.Weights = new Vector4[n];
        Span<float> w = stackalloc float[4];
        Span<int> j = stackalloc int[4];
        for (int v = 0; v < n; v++)
        {
            w[0] = weights[v].X; w[1] = weights[v].Y; w[2] = weights[v].Z; w[3] = weights[v].W;
            float sum = 0;
            for (int q = 0; q < 4; q++)
            {
                if (!(w[q] > 0)) w[q] = 0;
                sum += w[q];
            }
            if (!(sum > 0) || !float.IsFinite(sum)) throw new InvalidDataException($"mesh {name}: vertex {v} has no weight");
            for (int q = 0; q < 4; q++)
            {
                w[q] /= sum;
                int b = joints[4 * v + q];
                if (w[q] == 0) { j[q] = 0; continue; }
                if (b >= first.Length) throw new InvalidDataException($"mesh {name}: vertex {v} uses bone {b} of {first.Length}");
                j[q] = first[b];
                for (int r = 0; r < q; r++)
                    if (w[r] > 0 && j[r] == j[q]) { w[r] += w[q]; w[q] = 0; j[q] = 0; break; }
            }
            for (int q = 0; q < 4; q++) mesh.Joints[4 * v + q] = (ushort)j[q];
            mesh.Weights[v] = new Vector4(w[0], w[1], w[2], w[3]);
        }
    }

    static SadkSkeleton Skeleton(KexSkeleton s, ImportTransform tf)
    {
        var sk = new SadkSkeleton { Name = s.Name, ExportName = s.ExportName };
        for (int i = 0; i < s.Bones.Count; i++)
        {
            var b = s.Bones[i];
            if (b.Parent >= i) throw new InvalidDataException($"skeleton {s.Name}: bone {b.Name} has parent {b.Parent}");
            var ib = b.InverseBind;
            sk.Bones.Add(new SadkBone
            {
                Name = b.Name,
                Parent = b.Parent < 0 ? -1 : b.Parent,
                Translation = tf.Point(b.Key.Position),
                Rotation = tf.Rotation(b.Key.Rotation),
                InverseBind = tf.Matrix(new Matrix4x4(ib[0], ib[1], ib[2], ib[3], ib[4], ib[5], ib[6], ib[7],
                    ib[8], ib[9], ib[10], ib[11], ib[12], ib[13], ib[14], ib[15])),
            });
        }
        return sk;
    }

    static SadkAnimation Animation(KexAnimation a, ImportTransform tf, List<string>? log)
    {
        if (a.KeyCount <= 0) throw new InvalidDataException($"animation {a.Name}: {a.KeyCount} keys");
        if (!(a.Length > 0) || !float.IsFinite(a.Length)) throw new InvalidDataException($"animation {a.Name}: length {a.Length}");
        var an = new SadkAnimation { Name = a.Name, ExportName = a.ExportName, Length = a.Length, KeyCount = a.KeyCount };
        int dropped = 0;
        foreach (var t in a.Tracks)
        {
            if (t.Positions is null && t.Rotations is null) { dropped++; continue; }
            var tr = new SadkTrack { Bone = t.Bone, Translations = new Vector3[a.KeyCount], Rotations = new Quaternion[a.KeyCount] };
            for (int i = 0; i < a.KeyCount; i++)
            {
                tr.Translations[i] = t.Positions is null ? Vector3.Zero : tf.Point(t.Positions[i]);
                tr.Rotations[i] = t.Rotations is null ? Quaternion.Identity : tf.Rotation(t.Rotations[i]);
                // TransformKeys: a key pointing away from the previous one is negated
                if (i > 0 && Quaternion.Dot(tr.Rotations[i], tr.Rotations[i - 1]) < 0) tr.Rotations[i] = -tr.Rotations[i];
            }
            an.Tracks.Add(tr);
        }
        if (dropped > 0) log?.Add($"animation {a.Name}: {dropped} tracks without a channel after the bake dropped");
        return an;
    }
}

/// <summary>
/// The original's import transform for model scale 1.0 (<c>KFile::ApplyImportTransform</c> S 0072a9a0, animation-models.md
/// §3.1 step 5), followed by the change from the engine's left-handed axes to Godot's (z negated). With F and T the
/// matrices whose columns are the file's and the engine's axes: B = F * T / file.unitScale, d = -file.origin. For
/// every shipped file this maps (x, y, z) to (-y, z, -x) / unitScale: a rotation, the two handedness flips cancel.
/// </summary>
public readonly struct ImportTransform
{
    /// <summary>
    /// The engine's target system (S 0087c550): axisX (0,0,-1), axisY (0,1,0), axisZ (1,0,0), as columns.
    /// </summary>
    static readonly Matrix4x4 EngineAxes = new(0, 0, 1, 0, 0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 0, 1);
    static readonly Matrix4x4 MirrorZ = Matrix4x4.CreateScale(1, 1, -1);

    /// <summary>
    /// File axes to Godot's, orthonormal, row vectors.
    /// </summary>
    public readonly Matrix4x4 Basis;
    public readonly Matrix4x4 Inverse;
    /// <summary>
    /// 1 / file.unitScale.
    /// </summary>
    public readonly float Scale;
    /// <summary>
    /// target.origin - file.origin; zero in every shipped file.
    /// </summary>
    public readonly Vector3 Offset;
    /// <summary>
    /// True when the change keeps handedness, so file-order triangles must be reversed for Godot.
    /// </summary>
    public readonly bool ReverseTriangles;

    public ImportTransform(Vector3 axisX, Vector3 axisY, Vector3 axisZ, Vector3 origin, float unitScale)
    {
        if (!(unitScale > 0) || !float.IsFinite(unitScale)) throw new InvalidDataException($"unit scale {unitScale}");
        var f = new Matrix4x4(axisX.X, axisY.X, axisZ.X, 0, axisX.Y, axisY.Y, axisZ.Y, 0, axisX.Z, axisY.Z, axisZ.Z, 0, 0, 0, 0, 1);
        Basis = f * EngineAxes * MirrorZ;
        var check = Basis * Matrix4x4.Transpose(Basis);
        if (!Near(check, Matrix4x4.Identity, 1e-4f) || !Matrix4x4.Invert(Basis, out Inverse))
            throw new NotSupportedException($"file axes {axisX} {axisY} {axisZ} are not orthonormal");
        Scale = 1f / unitScale;
        Offset = new Vector3(-origin.X, -origin.Y, origin.Z);
        ReverseTriangles = Basis.GetDeterminant() > 0;
    }

    /// <summary>
    /// A position (vertex, bone key, key frame): p * B + d (KMesh::TransformVertices, TransformBones, TransformKeys).
    /// </summary>
    public Vector3 Point(Vector3 p) => Vector3.TransformNormal(p, Basis) * Scale + Offset;

    /// <summary>
    /// A direction (normal, tangent), not normalised. For an orthonormal basis the inverse transpose the original
    /// applies to normals is the basis itself.
    /// </summary>
    public Vector3 Direction(Vector3 v) => Vector3.TransformNormal(v, Basis);

    /// <summary>
    /// A rotation: quat(N * mat(q) * B), normalised (<c>Quat_TransformBasisInPlace</c> S 0072f9c0).
    /// </summary>
    public Quaternion Rotation(Quaternion q)
    {
        var m = Inverse * Matrix4x4.CreateFromQuaternion(q) * Basis;
        var r = Quaternion.CreateFromRotationMatrix(m);
        float l = r.Length();
        return l > 0 && float.IsFinite(l) ? r * (1f / l) : Quaternion.Identity;
    }

    /// <summary>
    /// An affine matrix (the inverse bind matrices): rotation part N * R * B, translation t * B + d, last column
    /// (0, 0, 0, 1) as <c>Mat4_MultiplyAffine</c> treats it (<c>Mat4_ApplyBasisChange</c> S 0072fa20).
    /// </summary>
    public Matrix4x4 Matrix(Matrix4x4 m)
    {
        var t = m.Translation;
        m.Translation = Vector3.Zero;
        m.M14 = m.M24 = m.M34 = 0; m.M44 = 1;
        var r = Inverse * m * Basis;
        r.Translation = Point(t);
        r.M14 = r.M24 = r.M34 = 0; r.M44 = 1;
        return r;
    }

    static bool Near(Matrix4x4 a, Matrix4x4 b, float eps) =>
        MathF.Abs(a.M11 - b.M11) <= eps && MathF.Abs(a.M12 - b.M12) <= eps && MathF.Abs(a.M13 - b.M13) <= eps &&
        MathF.Abs(a.M21 - b.M21) <= eps && MathF.Abs(a.M22 - b.M22) <= eps && MathF.Abs(a.M23 - b.M23) <= eps &&
        MathF.Abs(a.M31 - b.M31) <= eps && MathF.Abs(a.M32 - b.M32) <= eps && MathF.Abs(a.M33 - b.M33) <= eps;
}
