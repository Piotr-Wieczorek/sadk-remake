using System.Numerics;

namespace Sadk.Formats.Gltf;

/// <summary>
/// The engine-neutral model the converter writes as glTF and the runtime reads back (docs/remake/assets.md §6.3,
/// renderer.md §6).
/// </summary>
/// <remarks>
/// <para>Conventions:</para>
/// <list type="bullet">
/// <item><description>Godot's axes: right-handed, Y up. A KEX file point (x, y, z) is (-y, z, -x) here (<c>KexToModel</c>).</description></item>
/// <item><description>Triangles in Godot's order: front faces are clockwise, as an <c>ArrayMesh</c> wants them. glTF's
/// front faces are counter-clockwise, so <c>GlbWriter</c> and <c>GlbReader</c> swap the second and third index of every
/// triangle (as Godot's own glTF importer does).</description></item>
/// <item><description>Matrices and quaternions in System.Numerics' row-vector convention (v' = v * M), the same as the
/// original's (animation-models.md §2.1). Child to parent: world = local * parentWorld; skin = inverseBind * world.</description></item>
/// <item><description>No caller scale: the values are those of the original's loader for model scale 1.0. The model
/// scale of the definition (settlers 1.2, animals and ships from their XML) is applied at run time (assets.md §6.3).</description></item>
/// <item><description>Names are kept exactly: the game addresses meshes and bones by name (<c>House</c>, <c>GROUND</c>,
/// construction stages <c>0..N-1</c>, <c>MILFLAG</c>, <c>FIRE_%02d</c>, <c>SLOT_HandR</c>, <c>SLOT_Goods</c>,
/// <c>ROTATE</c>, <c>ARM_ROTATE</c>, <c>BULLET_POS</c>, <c>boneLink&lt;i&gt;</c>).</description></item>
/// </list>
/// </remarks>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkModel
{
    /// <summary>
    /// The KEX file's own name field (e.g. <c>Terrain.max</c>, often empty); for other glTF the scene's name.
    /// </summary>
    public string Name = "";

    /// <summary>
    /// The KEX header as the file stored it (already applied to every value of the model); null for glTF that does
    /// not come from a KEX file.
    /// </summary>
    public SadkSource? Source;

    public List<SadkMesh> Meshes { get; } = new();
    public List<SadkSkeleton> Skeletons { get; } = new();
    public List<SadkAnimation> Animations { get; } = new();

    public SadkMesh? FindMesh(string name) => Meshes.Find(m => m.Name == name);
}

/// <summary>
/// The coordinate system a KEX file was exported in (<c>KSceneCoordSystem</c>, animation-models.md §2.2). Every shipped
/// file stores axes (1,0,0), (0,0,1), (0,1,0), origin 0 and a unit scale of 1.0, 39.37008 or 100.0.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkSource
{
    public Vector3 AxisX, AxisY, AxisZ, Origin;
    public float UnitScale = 1f;
}

/// <summary>
/// One mesh with one vertex set; its primitives are index lists into it, one per material (the original's subsets,
/// animation-models.md §3.2).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkMesh
{
    public string Name = "", ExportName = "";

    public Vector3[] Positions = Array.Empty<Vector3>();
    public Vector3[]? Normals;                       // unit length (CMesh::FillVertices normalises them)
    public Vector3[]? Tangents;                      // KEX stream 2: unit length, no handedness
    public Vector4[]? Colors;                        // RGBA 0..1 as stored (KEX: the D3DCOLOR bytes / 255, no colour space conversion)
    public List<Vector2[]> TexCoords { get; } = new(); // UV sets 0, 1, ... (KEX streams 4..7; buildings use three)

    /// <summary>
    /// The mesh's own bone list: the joints index it, not the skeleton. Bound to a skeleton by name at run time
    /// (<c>KDeformableMesh</c>, animation-models.md §3.6); the skeleton may live in another file (settlers).
    /// </summary>
    public List<string> BoneNames { get; } = new();
    public ushort[]? Joints;                         // 4 per vertex, indices into BoneNames; 0 where the weight is 0
    public Vector4[]? Weights;                       // per vertex, non-negative, sum 1

    public List<SadkPrimitive> Primitives { get; } = new();

    public int VertexCount => Positions.Length;
    public bool IsSkinned => Joints is not null && Weights is not null && BoneNames.Count > 0;
}

[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkPrimitive
{
    /// <summary>
    /// Null for helper meshes without materials (<c>Bip01</c>, <c>Box01</c>), which the original never draws.
    /// </summary>
    public SadkMaterial? Material;

    /// <summary>
    /// Triangle list in Godot's order. Empty for a material of zero triangles, which the original skips
    /// (<c>Mesh_AppendSubsetsFromKMesh</c>); kept for its texture references.
    /// </summary>
    public uint[] Indices = Array.Empty<uint>();
}

[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkMaterial
{
    public string Name = "", ExportName = "";
    public List<SadkTexture> Textures { get; } = new();

    /// <summary>
    /// The first texture of a usage, as <c>KMaterialDesc::GetTextureFile</c> is used.
    /// </summary>
    public SadkTexture? Texture(string usage) => Textures.Find(t => t.Usage == usage);
}

/// A material's texture slot.
/// <param name="Usage">the 3ds Max map slot (SadkTextureUsage)</param>
/// <param name="File">the bare file name as the KEX wrote it (the part after the last backslash, which is all the
/// original keeps, S 0076d010)</param>
/// <param name="Path">the logical path it resolved to in the installation (`game/buildings/PB_B_Bakery01.dds`), or
/// null when the original finds nothing</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record SadkTexture(string Usage, string File, string? Path);

/// <summary>
/// The usages seen in the shipped data (asset-formats.md §2), with their counts.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class SadkTextureUsage
{
    public const string DiffuseColor = "DiffuseColor";             // 7,006
    public const string Opacity = "Opacity";                       // 423
    public const string SelfIllumination = "Self-Illumination";    // 416: the light map (UV set 1)
    public const string SpecularColor = "SpecularColor";           // 274
    public const string SpecularLevel = "SpecularLevel";           // 230
    public const string Glossiness = "Glossiness";                 // 172
    public const string Bump = "Bump";                             // 7
    public const string Reflection = "Reflection";                 // 1
}

[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkSkeleton
{
    public string Name = "", ExportName = "";

    /// <summary>
    /// Parents come before their children (every shipped skeleton; <c>KModel::UpdateBoneMatrices</c> relies on it).
    /// </summary>
    public List<SadkBone> Bones { get; } = new();

    /// <summary>
    /// The first bone of that name, as KexSkeleton.FindBone. Six shipped skeletons hold a name twice.
    /// </summary>
    public int FindBone(string name)
    {
        // a loop, not FindIndex with a lambda over the name: that made a closure and a delegate at every call, and the renderer
        // asks a carrier's link bone for every good it picks up
        var bones = Bones;
        for (int i = 0; i < bones.Count; i++)
            if (bones[i].Name == name) return i;
        return -1;
    }

    /// <summary>
    /// Model-space rest matrices: world[b] = local[b] * world[parent].
    /// </summary>
    public Matrix4x4[] RestWorld()
    {
        var w = new Matrix4x4[Bones.Count];
        for (int i = 0; i < Bones.Count; i++)
            w[i] = Bones[i].Parent >= 0 ? Bones[i].Local * w[Bones[i].Parent] : Bones[i].Local;
        return w;
    }
}

[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkBone
{
    public string Name = "";
    public int Parent = -1;                  // -1 = root
    public Vector3 Translation;              // local rest pose (the bind key after the load-time bake)
    public Quaternion Rotation = Quaternion.Identity;

    /// <summary>
    /// The file's per-bone matrix, used as it is: skin = InverseBind * world (§3.6). In 181 of 189 shipped skeletons
    /// it is the inverse of the rest world matrix; in six it is one other constant per file (the settler skeleton's
    /// is a quarter turn), in two lobby files it varies per bone (animation-models.md §2.6).
    /// </summary>
    public Matrix4x4 InverseBind = Matrix4x4.Identity;

    public Matrix4x4 Local
    {
        get { var m = Matrix4x4.CreateFromQuaternion(Rotation); m.Translation = Translation; return m; }
    }
}

/// <summary>
/// An animation with evenly spaced keys: key i at i * Length / KeyCount; after the last key a looping animation
/// blends back to key 0 (<c>KAnimation::ComputeKeyInterp</c>, animation-models.md §3.4). Nothing is resampled.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkAnimation
{
    /// <summary>
    /// Matched against the skeleton's name by the original (§3.7).
    /// </summary>
    public string Name = "", ExportName = "";
    public float Length;                     // seconds
    public int KeyCount;                     // every track has this many keys
    public List<SadkTrack> Tracks { get; } = new();

    public float KeyTime(int i) => KeyCount > 0 ? (float)((double)i * Length / KeyCount) : 0f;
}

/// <summary>
/// One bone's keys, local to its parent. A null channel keeps the bone's rest value (glTF's rule). Tracks converted
/// from KEX always carry both: the original samples a missing channel as position 0 or rotation identity, not as
/// the rest value (<c>KBoneKey_ToMat4</c> with the flag clear, §3.4, §3.5), so the converter writes those values out.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SadkTrack
{
    public string Bone = "";
    public Vector3[]? Translations;
    public Quaternion[]? Rotations;
}
