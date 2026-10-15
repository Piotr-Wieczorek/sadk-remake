using System.Numerics;

namespace Sadk.Formats.Kex;

// The game's binary scene format ("KScene", exported from 3ds Max). Layout and semantics:
// sadk-resurrected/docs/asset-formats.md §2 and docs/sim/animation-models.md §2-§3.
// Everything is kept in the file's own coordinate system (right-handed, Z up) and the file's row-vector
// matrix convention (v' = v * M); converting to an engine is the caller's job.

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
    public uint[] Indices = Array.Empty<uint>();      // triangle list
    public int VertexCount;
    public List<KexStream> Streams { get; } = new();
    public List<string> BoneNames { get; } = new();    // stream 13 indexes into this list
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
    public uint StartIndex, TriangleCount;              // the material's range in the mesh's index list
    public List<(string Usage, string File)> Textures { get; } = new();

    // The exporter stored the artist's absolute path; the game keeps only the part after the last backslash.
    public string? TextureFile(string usage)
    {
        var t = Textures.Find(x => x.Usage == usage);
        if (t.File is null) return null;
        int i = t.File.LastIndexOfAny(new[] { '\\', '/' });
        return i >= 0 ? t.File[(i + 1)..] : t.File;
    }
}

[Flags]
public enum BoneKeyFlags : uint { Position = 1, Rotation = 2, Matrix = 4 }

public struct KexBoneKey
{
    public BoneKeyFlags Flags;
    public Vector3 Position;
    public Quaternion Rotation;                         // stored (x, y, z, w)
    public Mat3 Matrix;                                 // scale / shear, row-vector convention
}

public sealed class KexSkeleton
{
    public string Name = "", ExportName = "";
    public List<KexBone> Bones { get; } = new();
    public int FindBone(string name) => Bones.FindIndex(b => b.Name == name);
}

public sealed class KexBone
{
    public string Name = "";
    public KexBoneKey Key;                              // local transform (bind pose)
    public float[] InverseBind = new float[16];         // row-major, row vectors, translation in 12..14
    public int Parent;                                  // -1 = root; always smaller than the bone's own index
}

public sealed class KexAnimation
{
    public string Name = "", ExportName = "";
    public float Length;                                // seconds
    public int KeyCount;                                // the same for every track, evenly spaced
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
