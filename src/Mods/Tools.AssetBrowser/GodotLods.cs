using Godot;
using Sadk.Presentation.Rendering;

namespace Tools.AssetBrowser;

/// <summary>
/// One level of detail Godot generated for a model: per mesh name, a mesh holding that level's triangles (index arrays
/// into the full mesh's own vertices, so bones, weights, colours and texture coordinates stay as they are), its triangle
/// count, and the largest of its surfaces' errors as Godot stores it (the screen ratio at which Godot's own LOD
/// selection would switch to it).
/// </summary>
public sealed record GodotLodLevel(int Level, IReadOnlyDictionary<string, ArrayMesh> Meshes, int Triangles, float Error);

/// <summary>
/// Godot's automatic levels of detail (<c>ImporterMesh.GenerateLods</c>, meshoptimizer; docs/remake/godot-capabilities.md
/// §11) for a model's meshes. Godot halves the triangle count per step, with the normals and the vertex colours as
/// attributes the simplifier keeps close, borders between surfaces locked, small disconnected parts pruned, and a more
/// regular tessellation for meshes with bones; vertices with the same position but other texture coordinates, normals
/// beyond <c>normalMergeAngle</c> or other colours stay apart, so texture seams hold.
/// </summary>
public static class GodotLods
{
    /// <summary>
    /// The levels below the full mesh (level 0 is the full model, not part of the list). A model with several meshes gets
    /// level <c>n</c> of each mesh, or its coarsest where it has fewer.
    /// </summary>
    /// <param name="meshes">the model's meshes by name</param>
    /// <param name="normalMergeAngle">degrees between two normals of one position below which Godot merges them before
    /// simplifying (its import default is 60)</param>
    public static IReadOnlyList<GodotLodLevel> Generate(IReadOnlyDictionary<string, ArrayMesh> meshes, float normalMergeAngle)
    {
        // per mesh: its levels as (triangles, error, mesh)
        var perMesh = new Dictionary<string, List<(int Triangles, float Error, ArrayMesh Mesh)>>();
        foreach (var (name, mesh) in meshes)
        {
            var im = ImporterMesh.FromMesh(mesh);
            im.GenerateLods(normalMergeAngle, 0, new Godot.Collections.Array());
            int lodCount = Enumerable.Range(0, im.GetSurfaceCount()).Select(s => im.GetSurfaceLodCount(s)).DefaultIfEmpty(0).Max();
            var levels = new List<(int, float, ArrayMesh)>();
            for (int lod = 0; lod < lodCount; lod++)
            {
                var level = new ArrayMesh { ResourceName = mesh.ResourceName };
                int triangles = 0;
                float error = 0;
                for (int s = 0; s < im.GetSurfaceCount(); s++)
                {
                    var arrays = im.GetSurfaceArrays(s);
                    int count = im.GetSurfaceLodCount(s);
                    if (count > 0)
                    {
                        // a surface with fewer levels keeps its coarsest
                        int at = Math.Min(lod, count - 1);
                        arrays[(int)Mesh.ArrayType.Index] = im.GetSurfaceLodIndices(s, at);
                        error = Math.Max(error, im.GetSurfaceLodSize(s, at));
                    }
                    triangles += ((int[])arrays[(int)Mesh.ArrayType.Index]).Length / 3;
                    MeshSurfaces.Add(level, Mesh.PrimitiveType.Triangles, arrays);
                    level.SurfaceSetName(s, im.GetSurfaceName(s));
                }
                levels.Add((triangles, error, level));
            }
            perMesh[name] = levels;
        }
        int deepest = perMesh.Values.Select(l => l.Count).DefaultIfEmpty(0).Max();
        var result = new List<GodotLodLevel>();
        for (int lod = 0; lod < deepest; lod++)
        {
            var levelMeshes = new Dictionary<string, ArrayMesh>();
            int triangles = 0;
            float error = 0;
            foreach (var (name, levels) in perMesh)
            {
                if (levels.Count == 0)
                {
                    levelMeshes[name] = meshes[name];
                    triangles += Triangles(meshes[name]);
                    continue;
                }
                var l = levels[Math.Min(lod, levels.Count - 1)];
                levelMeshes[name] = l.Mesh;
                triangles += l.Triangles;
                error = Math.Max(error, l.Error);
            }
            result.Add(new GodotLodLevel(lod + 1, levelMeshes, triangles, error));
        }
        return result;
    }

    /// <summary>
    /// The triangles of a mesh, all surfaces.
    /// </summary>
    public static int Triangles(ArrayMesh mesh) =>
        Enumerable.Range(0, mesh.GetSurfaceCount()).Sum(s => mesh.SurfaceGetArrayIndexLen(s) / 3);

    /// <summary>
    /// The triangles of meshes, all of them.
    /// </summary>
    public static int Triangles(IEnumerable<ArrayMesh> meshes) => meshes.Sum(Triangles);

    /// <summary>
    /// The edges of a mesh's triangles as a line mesh (each edge once), for a wireframe drawn over the shaded mesh.
    /// </summary>
    public static ArrayMesh Wireframe(ArrayMesh mesh)
    {
        var lines = new ArrayMesh();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var arrays = mesh.SurfaceGetArrays(s);
            var vertices = (Vector3[])arrays[(int)Mesh.ArrayType.Vertex];
            var indices = (int[])arrays[(int)Mesh.ArrayType.Index];
            var edges = new HashSet<(int, int)>();
            for (int i = 0; i + 2 < indices.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = indices[i + k], b = indices[i + (k + 1) % 3];
                    // the same edge through two vertices of one position (a texture seam) is drawn once as well
                    edges.Add(a < b ? (a, b) : (b, a));
                }
            var lineIndices = new int[edges.Count * 2];
            int n = 0;
            foreach (var (a, b) in edges) { lineIndices[n++] = a; lineIndices[n++] = b; }
            var la = new Godot.Collections.Array();
            la.Resize((int)Mesh.ArrayType.Max);
            la[(int)Mesh.ArrayType.Vertex] = vertices;
            la[(int)Mesh.ArrayType.Index] = lineIndices;
            MeshSurfaces.Add(lines, Mesh.PrimitiveType.Lines, la);
        }
        return lines;
    }
}
