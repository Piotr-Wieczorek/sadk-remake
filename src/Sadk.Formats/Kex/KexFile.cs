using System.Numerics;

namespace Sadk.Formats.Kex;


/// <summary>
/// The game's binary scene format ("KScene", exported from 3ds Max). Layout and semantics:
/// sadk-resurrected/docs/asset-formats.md §2 and docs/sim/animation-models.md §2-§3.
/// <para>
/// Everything is kept in the file's own coordinate system (right-handed, Z up) and the file's row-vector
/// matrix convention (v' = v * M); converting to an engine is the caller's job.
/// </para>
/// </summary>
public sealed class KexFile
{
    public string Name = "";
    public Vector3 AxisX, AxisY, AxisZ, Origin;
    public float UnitScale = 1f;
    public List<KexMesh> Meshes { get; } = new();
    public List<KexSkeleton> Skeletons { get; } = new();
    public List<KexAnimation> Animations { get; } = new();
}

public sealed class KexMesh
{
    public string Name = "", ExportName = "";

    /// <summary>
    /// Triangle list.
    /// </summary>
    public uint[] Indices = Array.Empty<uint>();
    public int VertexCount;
    public List<KexStream> Streams { get; } = new();

    /// <summary>
    /// Stream 13 indexes into this list.
    /// </summary>
    public List<string> BoneNames { get; } = new();
    public List<KexMaterial> Materials { get; } = new();

    public KexStream? Stream(KexStreamType type) => Streams.Find(s => s.Type == type);
}

public enum KexStreamType : byte
{
    Position = 0, Normal = 1, Tangent = 2, Color = 3,
    TexCoord0 = 4, TexCoord1 = 5, TexCoord2 = 6, TexCoord3 = 7,
    BoneWeights = 12, BoneIndices = 13,
}

public sealed class KexStream
{
    public KexStreamType Type;
    public byte[] Data = Array.Empty<byte>();

    public Vector3[] AsVector3() => Cast<Vector3>(12);
    public Vector2[] AsVector2() => Cast<Vector2>(8);
    public Vector4[] AsVector4() => Cast<Vector4>(16);
    public byte[] AsBytes() => Data;

    T[] Cast<T>(int size) where T : struct
    {
        if (Data.Length % size != 0)
            throw new InvalidDataException($"stream {Type}: {Data.Length} bytes is no multiple of {size}");
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, T>(Data).ToArray();
    }
}

public sealed class KexMaterial
{
    public string Name = "", ExportName = "";

    /// <summary>
    /// The material's range in the mesh's index list.
    /// </summary>
    public uint StartIndex, TriangleCount;
    public List<(string Usage, string File)> Textures { get; } = new();

    /// <summary>
    /// The texture file of a usage. The exporter stored the artist's absolute path; the game keeps only the part after the last backslash.
    /// </summary>
    public string? TextureFile(string usage)
    {
        var t = Textures.Find(x => x.Usage == usage);
        if (t.File is null) return null;
        int i = t.File.AsSpan().LastIndexOfAny('\\', '/');
        return i >= 0 ? t.File[(i + 1)..] : t.File;
    }
}

[Flags]
public enum BoneKeyFlags : uint { Position = 1, Rotation = 2, Matrix = 4 }

public struct KexBoneKey
{
    public BoneKeyFlags Flags;
    public Vector3 Position;

    /// <summary>
    /// Stored (x, y, z, w).
    /// </summary>
    public Quaternion Rotation;

    /// <summary>
    /// Scale / shear, row-vector convention.
    /// </summary>
    public Mat3 Matrix;
}

public sealed class KexSkeleton
{
    public string Name = "", ExportName = "";
    public List<KexBone> Bones { get; } = new();
    public int FindBone(string name)
    {
        // a loop, not FindIndex with a lambda over the name: that made a closure and a delegate at every call, and the renderer
        // asks a carrier's link bone for every good it picks up
        var bones = Bones;
        for (int i = 0; i < bones.Count; i++)
            if (bones[i].Name == name) return i;
        return -1;
    }
}

public sealed class KexBone
{
    public string Name = "";

    /// <summary>
    /// Local transform (bind pose).
    /// </summary>
    public KexBoneKey Key;

    /// <summary>
    /// Row-major, row vectors, translation in 12..14.
    /// </summary>
    public float[] InverseBind = new float[16];

    /// <summary>
    /// -1 = root; always smaller than the bone's own index.
    /// </summary>
    public int Parent;
}

public sealed class KexAnimation
{
    public string Name = "", ExportName = "";

    /// <summary>
    /// Seconds.
    /// </summary>
    public float Length;

    /// <summary>
    /// The same for every track, evenly spaced.
    /// </summary>
    public int KeyCount;
    public List<KexTrack> Tracks { get; } = new();
}

public sealed class KexTrack
{
    public string Bone = "";
    public Vector3[]? Positions;
    public Quaternion[]? Rotations;
    public Mat3[]? Scales;
}

/// <summary>
/// 3x3 matrix in the file's row-vector convention (v' = v * M), row-major.
/// </summary>
public struct Mat3
{
    public float M11, M12, M13, M21, M22, M23, M31, M32, M33;

    public static Mat3 Identity => new() { M11 = 1, M22 = 1, M33 = 1 };

    public static Vector3 operator *(Vector3 v, Mat3 m) => new(
        v.X * m.M11 + v.Y * m.M21 + v.Z * m.M31,
        v.X * m.M12 + v.Y * m.M22 + v.Z * m.M32,
        v.X * m.M13 + v.Y * m.M23 + v.Z * m.M33);

    public Mat3 Inverse()
    {
        float c11 = M22 * M33 - M23 * M32, c12 = M23 * M31 - M21 * M33, c13 = M21 * M32 - M22 * M31;
        float det = M11 * c11 + M12 * c12 + M13 * c13;
        if (MathF.Abs(det) < 1e-12f) return Identity;
        float inv = 1f / det;
        return new Mat3
        {
            M11 = c11 * inv, M12 = (M13 * M32 - M12 * M33) * inv, M13 = (M12 * M23 - M13 * M22) * inv,
            M21 = c12 * inv, M22 = (M11 * M33 - M13 * M31) * inv, M23 = (M13 * M21 - M11 * M23) * inv,
            M31 = c13 * inv, M32 = (M12 * M31 - M11 * M32) * inv, M33 = (M11 * M22 - M12 * M21) * inv,
        };
    }

    public bool IsNearIdentity(float eps) =>
        MathF.Abs(M11 - 1) <= eps && MathF.Abs(M22 - 1) <= eps && MathF.Abs(M33 - 1) <= eps &&
        MathF.Abs(M12) <= eps && MathF.Abs(M13) <= eps && MathF.Abs(M21) <= eps &&
        MathF.Abs(M23) <= eps && MathF.Abs(M31) <= eps && MathF.Abs(M32) <= eps;
}
