using System.Numerics;
using Sadk.Formats.Gltf;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// One drawn part of a character mesh: the triangles of one material (the original's subset) and the diffuse texture its
/// material names (null where it names none; settlers draw with their colour-index texture instead).
/// </summary>
public sealed record CharacterSurface(int[] Indices, string? Texture);

/// <summary>
/// A character mesh bound to its skeleton for GPU skinning (docs/remake/renderer.md §6, §9): positions, normals and
/// texture coordinates as converted, and per vertex four skeleton bone indices (the mesh's own bone list resolved by name,
/// as <c>KDeformableMesh</c> binds a mesh, animation-models.md §3.6) with their weights, so one animation texture serves
/// every mesh of the skeleton. Plain C#: built on any thread, turned into a rendering-server mesh with
/// <c>CUSTOM0</c> = bone indices and <c>CUSTOM1</c> = weights (both RGBA float).
/// </summary>
public sealed class CharacterMeshData
{
    public required string Name { get; init; }
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uv { get; init; }

    /// <summary>
    /// Four skeleton bone indices per vertex.
    /// </summary>
    public required byte[] Bones { get; init; }

    /// <summary>
    /// Four weights per vertex, summing to 1.
    /// </summary>
    public required float[] Weights { get; init; }

    public required IReadOnlyList<CharacterSurface> Surfaces { get; init; }

    /// <summary>
    /// The bind pose's bounds in model space.
    /// </summary>
    public required (Vector3 Min, Vector3 Max) Bounds { get; init; }

    /// <summary>
    /// Bone names of the mesh that the skeleton lacks (their vertices hang on the root; the original does not guard the
    /// case, animation-models.md §3.6).
    /// </summary>
    public IReadOnlyList<string> Unbound { get; init; } = Array.Empty<string>();

    public int Triangles => Surfaces.Sum(s => s.Indices.Length / 3);

    /// <summary>
    /// The mesh with other triangles over the same vertices (a level of detail made from it).
    /// </summary>
    public CharacterMeshData WithSurfaces(IReadOnlyList<CharacterSurface> surfaces, string name) => new()
    {
        Name = name, Positions = Positions, Normals = Normals, Uv = Uv, Bones = Bones, Weights = Weights, Surfaces = surfaces,
        Bounds = Bounds, Unbound = Unbound,
    };

    /// <summary>
    /// Binds a converted mesh to a skeleton. <paramref name="mergeSurfaces"/> puts every material's triangles into one
    /// surface (settlers, whose material textures the original does not use, animation-models.md §3.15); otherwise one
    /// surface per material with triangles. A mesh without bones hangs entirely on bone 0.
    /// </summary>
    public static CharacterMeshData Bind(SadkMesh mesh, BakedSkeleton skeleton, bool mergeSurfaces)
    {
        int n = mesh.VertexCount;
        var map = new int[mesh.BoneNames.Count];
        var unbound = new List<string>();
        for (int i = 0; i < map.Length; i++)
        {
            int b = -1;
            for (int k = 0; k < skeleton.BoneCount && b < 0; k++)
                if (skeleton.BoneNames[k] == mesh.BoneNames[i]) b = k;
            if (b < 0) unbound.Add(mesh.BoneNames[i]);
            map[i] = Math.Max(0, b);
        }
        var bones = new byte[n * 4];
        var weights = new float[n * 4];
        for (int v = 0; v < n; v++)
        {
            if (!mesh.IsSkinned)
            {
                weights[v * 4] = 1;
                continue;
            }
            var w = mesh.Weights![v];
            float sum = w.X + w.Y + w.Z + w.W;
            for (int k = 0; k < 4; k++)
            {
                int j = mesh.Joints![v * 4 + k];
                bones[v * 4 + k] = (byte)(j < map.Length ? map[j] : 0);
                float wk = k switch { 0 => w.X, 1 => w.Y, 2 => w.Z, _ => w.W };
                // renormalised as CMesh::FillVertices divides by the sum (animation-models.md §2.4)
                weights[v * 4 + k] = sum > 0 ? wk / sum : (k == 0 ? 1 : 0);
            }
        }
        var surfaces = new List<CharacterSurface>();
        var drawn = mesh.Primitives.Where(p => p.Indices.Length > 0 && p.Material is not null).ToList();
        if (mergeSurfaces)
        {
            var all = drawn.SelectMany(p => p.Indices).Select(i => (int)i).ToArray();
            if (all.Length > 0) surfaces.Add(new CharacterSurface(all, null));
        }
        else
            foreach (var p in drawn)
                surfaces.Add(new CharacterSurface(p.Indices.Select(i => (int)i).ToArray(),
                    p.Material!.Texture(SadkTextureUsage.DiffuseColor)?.Path));
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in mesh.Positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (n == 0) min = max = Vector3.Zero;
        return new CharacterMeshData
        {
            Name = mesh.Name, Positions = mesh.Positions, Normals = mesh.Normals ?? new Vector3[n],
            Uv = mesh.TexCoords.Count > 0 ? mesh.TexCoords[0] : new Vector2[n], Bones = bones, Weights = weights, Surfaces = surfaces,
            Bounds = (min, max), Unbound = unbound,
        };
    }

    /// <summary>
    /// How far any vertex lies from the bone that carries most of it, in the bone's space: <c>|p × inverseBind|</c>, which
    /// no pose changes (the skin matrix is <c>inverseBind × world</c> and the world matrices only turn and move). With the
    /// skeleton's bone bounds over every frame (<see cref="BakedSkeleton.BoneBounds"/>) it gives a box that holds the
    /// character whatever it plays.
    /// </summary>
    public float Reach(SadkSkeleton skeleton)
    {
        float reach = 0;
        for (int v = 0; v < Positions.Length; v++)
        {
            int main = 0;
            for (int k = 1; k < 4; k++)
                if (Weights[v * 4 + k] > Weights[v * 4 + main]) main = k;
            int bone = Bones[v * 4 + main];
            if (bone >= skeleton.Bones.Count) continue;
            reach = MathF.Max(reach, Vector3.Transform(Positions[v], skeleton.Bones[bone].InverseBind).Length());
        }
        return reach;
    }
}
