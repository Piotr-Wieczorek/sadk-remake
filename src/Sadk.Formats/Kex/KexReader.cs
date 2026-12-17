using System.Numerics;
using System.Text;

namespace Sadk.Formats.Kex;

/// <summary>
/// Reads a .KEX file field for field after the client's loader (KFile::Load S 0072b820 and the record loaders
/// it calls; addresses in sadk-resurrected/docs/asset-formats.md §2), then applies the load-time bake the client
/// always applies (docs/sim/animation-models.md §3.1 step 4), so the result has no bone or track scale left.
/// </summary>
public static class KexReader
{
    public static KexFile Load(string path) => Parse(File.ReadAllBytes(path), bake: true);

    public static KexFile Parse(ReadOnlySpan<byte> data, bool bake = true)
    {
        var r = new Reader(data.ToArray());
        var f = new KexFile
        {
            Name = r.Str(),
            AxisX = r.Vec3(), AxisY = r.Vec3(), AxisZ = r.Vec3(), Origin = r.Vec3(),
            UnitScale = r.F32(),
        };
        for (int i = r.U8(); i > 0; i--) f.Meshes.Add(ReadMesh(r));
        for (int i = r.U8(); i > 0; i--) f.Skeletons.Add(ReadSkeleton(r));
        for (int i = r.U8(); i > 0; i--) f.Animations.Add(ReadAnimation(r));
        if (r.Remaining != 0)
            throw new InvalidDataException($"{r.Remaining} bytes left after the last record");
        if (bake) Bake(f);
        return f;
    }

    static KexMesh ReadMesh(Reader r)
    {
        var m = new KexMesh { Name = r.Str(), ExportName = r.Str() };
        uint numIndices = r.U32(), numVertices = r.U32(), numStreams = r.U32(), numBones = r.U32(), numMaterials = r.U32();
        // the counts are checked against what is left before anything is allocated for them
        m.VertexCount = r.Count(numVertices, 0);
        m.Indices = new uint[r.Count(numIndices, 4)];
        for (int i = 0; i < m.Indices.Length; i++) m.Indices[i] = r.U32();
        for (int i = r.Count(numStreams, 5); i > 0; i--)
        {
            var type = (KexStreamType)r.U8();
            m.Streams.Add(new KexStream { Type = type, Data = r.Bytes(r.Count(r.U32(), 1)) });
        }
        for (uint i = 0; i < numBones; i++) m.BoneNames.Add(r.Str());
        for (uint i = 0; i < numMaterials; i++) m.Materials.Add(ReadMaterial(r));
        return m;
    }

    static KexMaterial ReadMaterial(Reader r)
    {
        var m = new KexMaterial { Name = r.Str(), ExportName = r.Str(), StartIndex = r.U32(), TriangleCount = r.U32() };
        for (uint i = r.U32(); i > 0; i--) m.Textures.Add((r.Str(), r.Str()));
        return m;
    }

    static KexSkeleton ReadSkeleton(Reader r)
    {
        var s = new KexSkeleton { Name = r.Str(), ExportName = r.Str() };
        for (uint i = r.U32(); i > 0; i--)
        {
            var b = new KexBone { Name = r.Str(), Key = ReadBoneKey(r) };
            for (int k = 0; k < 16; k++) b.InverseBind[k] = r.F32();
            b.Parent = r.I32();
            s.Bones.Add(b);
        }
        return s;
    }

    static KexBoneKey ReadBoneKey(Reader r)   // KBoneKey_Read S 0072f1d0
    {
        var k = new KexBoneKey { Flags = (BoneKeyFlags)r.U32(), Rotation = Quaternion.Identity, Matrix = Mat3.Identity };
        if (k.Flags.HasFlag(BoneKeyFlags.Position)) k.Position = r.Vec3();
        if (k.Flags.HasFlag(BoneKeyFlags.Rotation)) k.Rotation = r.Quat();
        if (k.Flags.HasFlag(BoneKeyFlags.Matrix)) k.Matrix = r.Mat3();
        return k;
    }

    static KexAnimation ReadAnimation(Reader r)
    {
        var a = new KexAnimation { Name = r.Str(), ExportName = r.Str(), Length = r.F32() };
        int tracks = r.Count(r.U32(), 7);
        a.KeyCount = r.Count(r.U32(), 0);
        for (int t = 0; t < tracks; t++)
        {
            var tr = new KexTrack { Bone = r.Str() };
            if (r.U8() == 1) { tr.Positions = new Vector3[r.Count((uint)a.KeyCount, 12)]; for (int i = 0; i < a.KeyCount; i++) tr.Positions[i] = r.Vec3(); }
            if (r.U8() == 1) { tr.Rotations = new Quaternion[r.Count((uint)a.KeyCount, 16)]; for (int i = 0; i < a.KeyCount; i++) tr.Rotations[i] = r.Quat(); }
            if (r.U8() == 1) { tr.Scales = new Mat3[r.Count((uint)a.KeyCount, 36)]; for (int i = 0; i < a.KeyCount; i++) tr.Scales[i] = r.Mat3(); }
            a.Tracks.Add(tr);
        }
        return a;
    }

    // ── The client's bake on read (bakeFlag is always 1 in the engine) ──────────────────────────────────────
    static void Bake(KexFile f)
    {
        foreach (var s in f.Skeletons)
        {
            // KBoneKey_StripIdentityComponents S 0072f720: drop components within 1e-5 of neutral.
            foreach (var b in s.Bones)
            {
                ref var k = ref b.Key;
                if (k.Flags.HasFlag(BoneKeyFlags.Position) && MathF.Abs(k.Position.X) <= 1e-5f
                    && MathF.Abs(k.Position.Y) <= 1e-5f && MathF.Abs(k.Position.Z) <= 1e-5f)
                { k.Flags &= ~BoneKeyFlags.Position; k.Position = Vector3.Zero; }
                if (k.Flags.HasFlag(BoneKeyFlags.Rotation) && MathF.Abs(k.Rotation.X) <= 1e-5f
                    && MathF.Abs(k.Rotation.Y) <= 1e-5f && MathF.Abs(k.Rotation.Z) <= 1e-5f
                    && MathF.Abs(k.Rotation.W - 1) <= 1e-5f)
                { k.Flags &= ~BoneKeyFlags.Rotation; k.Rotation = Quaternion.Identity; }
                if (k.Flags.HasFlag(BoneKeyFlags.Matrix) && k.Matrix.IsNearIdentity(1e-5f))
                { k.Flags &= ~BoneKeyFlags.Matrix; k.Matrix = Mat3.Identity; }
            }
            // FlattenBoneOrientations S 0072ce50: a child's position goes through the inverse of its own 3x3,
            // then every bone's 3x3 becomes the identity.
            foreach (var b in s.Bones)
            {
                if (b.Parent >= 0 && b.Key.Flags.HasFlag(BoneKeyFlags.Matrix))
                    b.Key.Position = b.Key.Position * b.Key.Matrix.Inverse();
                b.Key.Matrix = Mat3.Identity;
                b.Key.Flags &= ~BoneKeyFlags.Matrix;
            }
        }
        // KAnimation::Load S 0072dcf0: positions go through the inverse scale key, the scale channel is dropped.
        foreach (var a in f.Animations)
            foreach (var t in a.Tracks)
            {
                if (t.Scales is null) continue;
                if (t.Positions is not null)
                    for (int i = 0; i < t.Positions.Length; i++) t.Positions[i] = t.Positions[i] * t.Scales[i].Inverse();
                t.Scales = null;
            }
    }

    sealed class Reader
    {
        readonly byte[] d; int p;
        public Reader(byte[] data) => d = data;
        public int Remaining => d.Length - p;

        ReadOnlySpan<byte> Take(int n)
        {
            if (n < 0 || p + n > d.Length) throw new InvalidDataException($"read of {n} bytes past the end at {p}");
            var s = new ReadOnlySpan<byte>(d, p, n); p += n; return s;
        }
        public byte U8() => Take(1)[0];
        public uint U32() => BitConverter.ToUInt32(Take(4));
        public int I32() => BitConverter.ToInt32(Take(4));
        public float F32() => BitConverter.ToSingle(Take(4));
        public byte[] Bytes(int n) => Take(n).ToArray();

        /// <summary>
        /// A count from the file, refused when that many records of <paramref name="bytesEach"/> bytes cannot fit in what is left
        /// (0: a count of something read elsewhere, only kept within an int).
        /// </summary>
        public int Count(uint n, int bytesEach)
        {
            if (n > int.MaxValue || (long)n * bytesEach > Remaining) throw new InvalidDataException($"a count of {n} cannot fit in {Remaining} bytes at {p}");
            return (int)n;
        }
        public string Str() { int n = I32(); return n > 0 ? Encoding.Latin1.GetString(Take(n)) : ""; }
        public Vector3 Vec3() => new(F32(), F32(), F32());
        public Quaternion Quat() => new(F32(), F32(), F32(), F32());
        public Mat3 Mat3() => new()
        {
            M11 = F32(), M12 = F32(), M13 = F32(), M21 = F32(), M22 = F32(), M23 = F32(), M31 = F32(), M32 = F32(), M33 = F32(),
        };
    }
}
