using System.Numerics;
using Sadk.Formats.Gltf;

namespace Sadk.Tests.Gltf;

/// <summary>
/// Deep, exact comparison of two models (floats with ==, so -0 equals 0); throws with the path of the first
/// difference.
/// </summary>
static class ModelAssert
{
    public static void Equal(SadkModel a, SadkModel b, bool ignoreTexturePaths = false)
    {
        Same(a.Name, b.Name, "name");
        Same(a.Source is null, b.Source is null, "source present");
        if (a.Source is { } s && b.Source is { } t)
        {
            Same(s.AxisX, t.AxisX, "axisX"); Same(s.AxisY, t.AxisY, "axisY"); Same(s.AxisZ, t.AxisZ, "axisZ");
            Same(s.Origin, t.Origin, "origin"); Same(s.UnitScale, t.UnitScale, "unitScale");
        }
        Same(a.Meshes.Count, b.Meshes.Count, "mesh count");
        for (int i = 0; i < a.Meshes.Count; i++) Mesh(a.Meshes[i], b.Meshes[i], $"mesh {i} ({a.Meshes[i].Name})", ignoreTexturePaths);
        Same(a.Skeletons.Count, b.Skeletons.Count, "skeleton count");
        for (int i = 0; i < a.Skeletons.Count; i++)
        {
            var x = a.Skeletons[i]; var y = b.Skeletons[i];
            var p = $"skeleton {i}";
            Same(x.Name, y.Name, p + " name"); Same(x.ExportName, y.ExportName, p + " exportName");
            Same(x.Bones.Count, y.Bones.Count, p + " bone count");
            for (int k = 0; k < x.Bones.Count; k++)
            {
                var q = $"{p} bone {k}";
                Same(x.Bones[k].Name, y.Bones[k].Name, q + " name");
                Same(x.Bones[k].Parent, y.Bones[k].Parent, q + " parent");
                Same(x.Bones[k].Translation, y.Bones[k].Translation, q + " translation");
                Same(x.Bones[k].Rotation, y.Bones[k].Rotation, q + " rotation");
                Same(x.Bones[k].InverseBind, y.Bones[k].InverseBind, q + " inverse bind");
            }
        }
        Same(a.Animations.Count, b.Animations.Count, "animation count");
        for (int i = 0; i < a.Animations.Count; i++)
        {
            var x = a.Animations[i]; var y = b.Animations[i];
            var p = $"animation {i} ({x.Name})";
            Same(x.Name, y.Name, p + " name"); Same(x.ExportName, y.ExportName, p + " exportName");
            Same(x.Length, y.Length, p + " length"); Same(x.KeyCount, y.KeyCount, p + " key count");
            Same(x.Tracks.Count, y.Tracks.Count, p + " track count");
            for (int k = 0; k < x.Tracks.Count; k++)
            {
                var q = $"{p} track {k}";
                Same(x.Tracks[k].Bone, y.Tracks[k].Bone, q + " bone");
                Arrays(x.Tracks[k].Translations, y.Tracks[k].Translations, q + " translations");
                Arrays(x.Tracks[k].Rotations, y.Tracks[k].Rotations, q + " rotations");
            }
        }
    }

    static void Mesh(SadkMesh x, SadkMesh y, string p, bool ignoreTexturePaths)
    {
        Same(x.Name, y.Name, p + " name"); Same(x.ExportName, y.ExportName, p + " exportName");
        Arrays(x.Positions, y.Positions, p + " positions");
        Arrays(x.Normals, y.Normals, p + " normals");
        Arrays(x.Tangents, y.Tangents, p + " tangents");
        Arrays(x.Colors, y.Colors, p + " colours");
        Same(x.TexCoords.Count, y.TexCoords.Count, p + " UV sets");
        for (int k = 0; k < x.TexCoords.Count; k++) Arrays(x.TexCoords[k], y.TexCoords[k], $"{p} UV set {k}");
        Same(string.Join("|", x.BoneNames), string.Join("|", y.BoneNames), p + " bone names");
        Arrays(x.Joints, y.Joints, p + " joints");
        Arrays(x.Weights, y.Weights, p + " weights");
        Same(x.Primitives.Count, y.Primitives.Count, p + " primitive count");
        for (int k = 0; k < x.Primitives.Count; k++)
        {
            var q = $"{p} primitive {k}";
            Arrays(x.Primitives[k].Indices, y.Primitives[k].Indices, q + " indices");
            var m = x.Primitives[k].Material; var n = y.Primitives[k].Material;
            Same(m is null, n is null, q + " material present");
            if (m is null || n is null) continue;
            Same(m.Name, n.Name, q + " material name"); Same(m.ExportName, n.ExportName, q + " material exportName");
            Same(m.Textures.Count, n.Textures.Count, q + " texture count");
            for (int t = 0; t < m.Textures.Count; t++)
            {
                Same(m.Textures[t].Usage, n.Textures[t].Usage, $"{q} texture {t} usage");
                Same(m.Textures[t].File, n.Textures[t].File, $"{q} texture {t} file");
                if (!ignoreTexturePaths) Same(m.Textures[t].Path, n.Textures[t].Path, $"{q} texture {t} path");
            }
        }
    }

    static void Arrays<T>(T[]? x, T[]? y, string what)
    {
        Same(x is null, y is null, what + " present");
        if (x is null || y is null) return;
        Same(x.Length, y.Length, what + " length");
        for (int i = 0; i < x.Length; i++)
            if (!EqualityComparer<T>.Default.Equals(x[i], y[i]) && !FloatEqual(x[i], y[i]))
                throw new Xunit.Sdk.XunitException($"{what}[{i}]: {x[i]} != {y[i]}");
    }

    /// <summary>
    /// Vector types' Equals treats -0 and 0 alike already; NaN never occurs in a model.
    /// </summary>
    static bool FloatEqual<T>(T a, T b) => (a, b) switch
    {
        (float f, float g) => f == g,
        (Vector3 f, Vector3 g) => f == g,
        (Vector4 f, Vector4 g) => f == g,
        (Quaternion f, Quaternion g) => f == g,
        _ => false,
    };

    static void Same<T>(T x, T y, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(x, y) && !FloatEqual(x, y))
            throw new Xunit.Sdk.XunitException($"{what}: {x} != {y}");
    }
}
