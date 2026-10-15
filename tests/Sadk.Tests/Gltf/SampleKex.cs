using System.Numerics;
using System.Runtime.InteropServices;
using Sadk.Formats.Kex;

namespace Sadk.Tests.Gltf;

/// <summary>
/// A KEX file built in memory in the state KexReader leaves it after the bake (no bone or track scale), in the
/// shipped files' axes: a three-bone skeleton whose inverse bind matrices are the inverse rest pose, a skinned
/// house mesh with every stream, a helper mesh without materials, a mesh skinned to bones of another file, and an
/// animation with every channel combination.
/// </summary>
static class SampleKex
{
    public static readonly Vector3[] HousePositions =
    {
        new(0, 0, 0), new(2, 0, 0), new(2, 3, 0), new(0, 3, 1), new(1, 1, 4), new(0.5f, -1, 2),
    };

    public static KexFile Build(float unitScale = 1f)
    {
        var f = new KexFile
        {
            Name = "Sample.max", AxisX = new(1, 0, 0), AxisY = new(0, 0, 1), AxisZ = new(0, 1, 0), UnitScale = unitScale,
        };

        // skeleton in the file's space: root, child, grandchild (and a second `door` with the same name)
        var sk = new KexSkeleton { Name = "Bip01", ExportName = "sample" };
        var q1 = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1, 2, 3)), 0.7f));
        var q2 = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -1.1f));
        Bone(sk, "root", -1, new Vector3(1, 2, 3), q1);
        Bone(sk, "child", 0, new Vector3(0, 0, 5), q2);
        Bone(sk, "grandchild", 1, new Vector3(0, 4, 0), null);
        Bone(sk, "door", 0, new Vector3(3, 0, 0), null);
        Bone(sk, "door", 0, new Vector3(-3, 0, 0), null);
        var world = new Matrix4x4[sk.Bones.Count];
        for (int b = 0; b < sk.Bones.Count; b++)
        {
            var bone = sk.Bones[b];
            var l = Matrix4x4.CreateFromQuaternion(bone.Key.Rotation);
            l.Translation = bone.Key.Position;
            world[b] = bone.Parent >= 0 ? l * world[bone.Parent] : l;
            Matrix4x4.Invert(world[b], out var ib);
            bone.InverseBind = new[] { ib.M11, ib.M12, ib.M13, ib.M14, ib.M21, ib.M22, ib.M23, ib.M24, ib.M31, ib.M32, ib.M33, ib.M34, ib.M41, ib.M42, ib.M43, ib.M44 };
        }
        f.Skeletons.Add(sk);

        // the house: six vertices, four triangles in two materials (and one of zero triangles between them)
        var house = new KexMesh { Name = "House", ExportName = "sample", VertexCount = 6, Indices = new uint[] { 0, 1, 2, 0, 2, 3, 1, 4, 2, 3, 5, 0 } };
        var normals = new Vector3[6];
        for (int i = 0; i < 6; i++) normals[i] = HousePositions[i] - new Vector3(1, 1, 1);   // any, not unit
        house.Streams.Add(S(KexStreamType.Position, HousePositions));
        house.Streams.Add(S(KexStreamType.Normal, normals));
        house.Streams.Add(S(KexStreamType.Tangent, normals.Select(n => Vector3.Cross(n, Vector3.UnitZ) + new Vector3(0.1f, 0, 0)).ToArray()));
        house.Streams.Add(new KexStream { Type = KexStreamType.Color, Data = Enumerable.Range(0, 24).Select(i => (byte)(i * 11)).ToArray() });
        house.Streams.Add(S(KexStreamType.TexCoord0, Enumerable.Range(0, 6).Select(i => new Vector2(i * 0.1f, 1 - i * 0.1f)).ToArray()));
        house.Streams.Add(S(KexStreamType.TexCoord1, Enumerable.Range(0, 6).Select(i => new Vector2(i * 0.2f, i * 0.3f)).ToArray()));
        house.Streams.Add(S(KexStreamType.TexCoord2, Enumerable.Range(0, 6).Select(i => new Vector2(-i, i)).ToArray()));
        house.BoneNames.AddRange(new[] { "child", "root", "child", "grandchild" });
        house.Streams.Add(S(KexStreamType.BoneWeights, new Vector4[]
        {
            new(2, 1, 1, 0), new(1, 0, 0, 0), new(0.5f, 0.5f, -5e-8f, 0), new(1, 1, 1, 1), new(0, 0, 0, 3), new(0.25f, 0.25f, 0.25f, 0.25f),
        }));
        house.Streams.Add(new KexStream
        {
            Type = KexStreamType.BoneIndices,
            Data = new byte[] { 0, 1, 2, 3, 1, 3, 2, 0, 0, 1, 3, 2, 3, 2, 1, 0, 0, 0, 0, 3, 1, 1, 1, 1 },
        });
        var a = new KexMaterial { Name = "16 - Default", ExportName = "", StartIndex = 0, TriangleCount = 2 };
        a.Textures.Add(("DiffuseColor", @"D:\Projekte\SAdK\Gebaeude\PB_B_House01.tga"));
        a.Textures.Add(("Self-Illumination", @"C:\x\PB_B_House01_light.dds"));
        var empty = new KexMaterial { Name = "Material #476", StartIndex = 3998580, TriangleCount = 0 };
        empty.Textures.Add(("DiffuseColor", "unused.dds"));
        var b2 = new KexMaterial { Name = "roof", ExportName = "x", StartIndex = 6, TriangleCount = 2 };
        b2.Textures.Add(("DiffuseColor", "roof.psd"));
        house.Materials.AddRange(new[] { a, empty, b2 });
        f.Meshes.Add(house);

        // a helper mesh without materials, as Bip01 / Box01 in the character meshes
        var helper = new KexMesh { Name = "Box01", VertexCount = 3, Indices = new uint[] { 0, 1, 2 } };
        helper.Streams.Add(S(KexStreamType.Position, new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) }));
        helper.Streams.Add(S(KexStreamType.Normal, new Vector3[] { new(0, 0, 1), new(0, 0, 0), new(0, 0, 2) }));
        f.Meshes.Add(helper);

        // a mesh skinned to a skeleton of another file (settler meshes), with a bone name listed twice (ships)
        var settler = new KexMesh { Name = "settler_mesh_", VertexCount = 3, Indices = new uint[] { 0, 1, 2 } };
        settler.Streams.Add(S(KexStreamType.Position, new Vector3[] { new(0, 0, 0), new(0, 1, 0), new(0, 0, 1) }));
        settler.Streams.Add(S(KexStreamType.Normal, new Vector3[] { new(1, 0, 0), new(1, 0, 0), new(1, 0, 0) }));
        settler.BoneNames.AddRange(new[] { "Bip01 Pelvis", "Bip01 Spine", "Bip01 Pelvis" });
        settler.Streams.Add(S(KexStreamType.BoneWeights, new Vector4[] { new(1, 0, 0, 0), new(0.5f, 0.5f, 0, 0), new(0.3f, 0.3f, 0.4f, 0) }));
        settler.Streams.Add(new KexStream { Type = KexStreamType.BoneIndices, Data = new byte[] { 2, 0, 0, 0, 0, 1, 0, 0, 0, 1, 2, 0 } });
        var sm = new KexMaterial { Name = "settler", StartIndex = 0, TriangleCount = 1 };
        sm.Textures.Add(("DiffuseColor", "settler_colors.dds"));
        settler.Materials.Add(sm);
        f.Meshes.Add(settler);

        // an animation over every channel combination, a track for a bone the skeleton lacks, a bone twice
        var anim = new KexAnimation { Name = "Bip01", ExportName = "sample_walk", Length = 1.2f, KeyCount = 4 };
        anim.Tracks.Add(new KexTrack
        {
            Bone = "root",
            Positions = Enumerable.Range(0, 4).Select(i => new Vector3(1 + i, 2, 3 - i)).ToArray(),
            Rotations = Enumerable.Range(0, 4).Select(i => Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f * i)) * (i == 2 ? -1 : 1)).ToArray(),
        });
        anim.Tracks.Add(new KexTrack { Bone = "child", Rotations = Enumerable.Range(0, 4).Select(i => Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.3f * i)).ToArray() });
        anim.Tracks.Add(new KexTrack { Bone = "grandchild", Positions = Enumerable.Range(0, 4).Select(i => new Vector3(0, 4 + i, 0)).ToArray() });
        anim.Tracks.Add(new KexTrack { Bone = "missing", Positions = Enumerable.Range(0, 4).Select(i => new Vector3(i, 0, 0)).ToArray() });
        anim.Tracks.Add(new KexTrack { Bone = "door", Rotations = Enumerable.Range(0, 4).Select(i => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.2f * i)).ToArray() });
        anim.Tracks.Add(new KexTrack { Bone = "door", Rotations = Enumerable.Range(0, 4).Select(i => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.2f * i)).ToArray() });
        anim.Tracks.Add(new KexTrack { Bone = "nothing" });
        f.Animations.Add(anim);
        // animations without a channel (map stones hold one with no track, GO_Water01 one with a scale track only)
        f.Animations.Add(new KexAnimation { Name = "RS_Stone", ExportName = "", Length = 3.3333333f, KeyCount = 60 });
        var water = new KexAnimation { Name = "GO_Water01", Length = 3.3333333f, KeyCount = 60 };
        water.Tracks.Add(new KexTrack { Bone = "GO_Water01" });
        f.Animations.Add(water);
        return f;
    }

    /// <summary>
    /// An animation-only file, as most of the shipped ones (no skeleton of its own).
    /// </summary>
    public static KexFile AnimationOnly()
    {
        var f = new KexFile { AxisX = new(1, 0, 0), AxisY = new(0, 0, 1), AxisZ = new(0, 1, 0), UnitScale = 1 };
        var anim = new KexAnimation { Name = "Bip01", Length = 0.0333333f, KeyCount = 1 };
        anim.Tracks.Add(new KexTrack { Bone = "Bip01", Positions = new[] { new Vector3(0, 0, 1) }, Rotations = new[] { Quaternion.Identity } });
        anim.Tracks.Add(new KexTrack { Bone = "Bip01 Spine", Rotations = new[] { Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1) } });
        f.Animations.Add(anim);
        return f;
    }

    static void Bone(KexSkeleton sk, string name, int parent, Vector3 position, Quaternion? rotation)
    {
        var flags = BoneKeyFlags.Position | (rotation is null ? 0 : BoneKeyFlags.Rotation);
        sk.Bones.Add(new KexBone
        {
            Name = name, Parent = parent,
            Key = new KexBoneKey { Flags = flags, Position = position, Rotation = rotation ?? Quaternion.Identity, Matrix = Mat3.Identity },
        });
    }

    static KexStream S<T>(KexStreamType type, T[] data) where T : struct =>
        new() { Type = type, Data = MemoryMarshal.AsBytes(data.AsSpan()).ToArray() };
}
