using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Formats.Kex;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Assets;

/// <summary>
/// A model as the presentation keeps it (docs/remake/assets.md §6.3, renderer.md §6): the engine-neutral data
/// (skeletons, animations, material texture paths) and one <c>ArrayMesh</c> per drawn mesh, one surface per material.
/// The renderer turns these into its own batch resources; every model goes through this step.
/// </summary>
public sealed class ModelAsset
{
    public required SadkModel Data { get; init; }
    public required IReadOnlyDictionary<string, ArrayMesh> Meshes { get; init; }

    /// <summary>
    /// The model mesh each of <see cref="Meshes"/> was built from.
    /// </summary>
    internal IReadOnlyDictionary<string, SadkMesh> Sources { get; init; } = new Dictionary<string, SadkMesh>();

    /// <summary>
    /// Adds a surface of one of <see cref="Meshes"/> (its index among that mesh's surfaces) to a rendering-server mesh, made on
    /// the CPU from the model's data as the <see cref="ArrayMesh"/>'s was, so the two are the same surface.
    /// <para>
    /// In place of <c>RenderingServer.MeshAddSurface(mesh, RenderingServer.MeshGetSurface(arrayMesh.GetRid(), surface))</c>:
    /// Godot reads that surface back from the video memory and waits for the GPU to finish its frame for it, up to 65 ms on
    /// integrated graphics, which was a hitch each time a good, a map object or a border was first shown.
    /// </para>
    /// </summary>
    public void AddSurfaceTo(Rid mesh, string meshName, int surface)
    {
        var m = Sources[meshName];
        var primitive = m.Primitives.Where(p => p.Indices.Length > 0).ElementAt(surface);
        using var arrays = ModelLoader.Arrays(ModelLoader.Attributes(m), primitive);
        MeshSurfaces.Add(mesh, RenderingServer.PrimitiveType.Triangles, arrays);
    }
}

public static class ModelLoader
{
    public static void Register(AssetLoaders loaders)
    {
        loaders.Register(new AssetLoader<SadkModel>(AssetKinds.Model, ".glb", s => GlbReader.Read(s.ReadAllBytes()), Finish));
        loaders.Register(new AssetLoader<SadkModel>(AssetKinds.Model, ".gltf",
            s => GlbReader.Read(s.ReadAllBytes(), uri => s.Vfs.ReadAllBytes(s.Sibling(uri) ?? throw new InvalidDataException($"{uri} not found"))), Finish));
        // raw .KEX, as a mod made for the original ships it (assets.md §5.2): converted on load, textures by bare name
        // in the model's folder
        loaders.Register(new AssetLoader<SadkModel>(AssetKinds.Model, ".kex",
            s => KexToModel.Convert(KexReader.Parse(s.ReadAllBytes(), bake: true), name => s.Sibling(name)?.Path), Finish));
    }

    static ModelAsset Finish(SadkModel model)
    {
        var meshes = new Dictionary<string, ArrayMesh>();
        var sources = new Dictionary<string, SadkMesh>();
        foreach (var m in model.Meshes)
            if (!meshes.ContainsKey(m.Name) && BuildMesh(m) is { } mesh)
            {
                meshes.Add(m.Name, mesh);
                sources.Add(m.Name, m);
            }
        return new ModelAsset { Data = model, Meshes = meshes, Sources = sources };
    }

    /// <summary>
    /// One surface per primitive with triangles. Bones and weights are indices into the mesh's own bone list, bound
    /// to a skeleton by name at run time (animation-models.md §3.6).
    /// </summary>
    static ArrayMesh? BuildMesh(SadkMesh m)
    {
        if (m.VertexCount == 0) return null;
        var attributes = Attributes(m);
        var mesh = new ArrayMesh { ResourceName = m.Name };
        foreach (var p in m.Primitives)
        {
            if (p.Indices.Length == 0) continue;
            using var arrays = Arrays(attributes, p);
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetName(mesh.GetSurfaceCount() - 1, p.Material?.Name ?? "");
        }
        return mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    /// <summary>
    /// A mesh's vertex attributes in Godot's types, shared by its surfaces.
    /// </summary>
    internal sealed record MeshAttributes(Vector3[] Positions, Vector3[]? Normals, Color[]? Colors, Vector2[]? Uv, Vector2[]? Uv2,
        int[]? Bones, float[]? Weights);

    internal static MeshAttributes Attributes(SadkMesh m) => new(
        m.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray(),
        m.Normals?.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray(),
        m.Colors?.Select(c => new Color(c.X, c.Y, c.Z, c.W)).ToArray(),
        m.TexCoords.Count > 0 ? m.TexCoords[0].Select(t => new Vector2(t.X, t.Y)).ToArray() : null,
        m.TexCoords.Count > 1 ? m.TexCoords[1].Select(t => new Vector2(t.X, t.Y)).ToArray() : null,
        m.IsSkinned ? m.Joints!.Select(j => (int)j).ToArray() : null,
        m.IsSkinned ? m.Weights!.SelectMany(w => new[] { w.X, w.Y, w.Z, w.W }).ToArray() : null);

    /// <summary>
    /// One surface's arrays: the mesh's attributes and the primitive's triangles.
    /// </summary>
    internal static Godot.Collections.Array Arrays(MeshAttributes a, SadkPrimitive p)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = a.Positions;
        if (a.Normals is not null) arrays[(int)Mesh.ArrayType.Normal] = a.Normals;
        if (a.Colors is not null) arrays[(int)Mesh.ArrayType.Color] = a.Colors;
        if (a.Uv is not null) arrays[(int)Mesh.ArrayType.TexUV] = a.Uv;
        if (a.Uv2 is not null) arrays[(int)Mesh.ArrayType.TexUV2] = a.Uv2;
        if (a.Bones is not null)
        {
            arrays[(int)Mesh.ArrayType.Bones] = a.Bones;
            arrays[(int)Mesh.ArrayType.Weights] = a.Weights!;
        }
        arrays[(int)Mesh.ArrayType.Index] = p.Indices.Select(i => (int)i).ToArray();
        return arrays;
    }

    /// <summary>
    /// A model as nodes one can inspect (renderer.md §4.6): a <c>MeshInstance3D</c> per mesh, named after it, with its
    /// diffuse textures, and a node per bone at its rest pose. For previews and tools; the renderer draws in batches. The
    /// preview material (Godot's standard material, alpha cut at one half) is the remake's own, not the original's look.
    /// </summary>
    public static Node3D Instantiate(ModelAsset model, Func<string, Texture2D?> texture)
    {
        var root = new Node3D { Name = string.IsNullOrEmpty(model.Data.Name) ? "Model" : model.Data.Name };
        foreach (var m in model.Data.Meshes)
        {
            if (!model.Meshes.TryGetValue(m.Name, out var mesh)) continue;
            var mi = new MeshInstance3D { Name = Safe(m.Name), Mesh = mesh };
            int surface = 0;
            foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0))
            {
                var path = p.Material?.Texture(SadkTextureUsage.DiffuseColor)?.Path;
                var mat = new StandardMaterial3D { AlphaScissorThreshold = 0.5f };
                if (path is not null && texture(path) is { } tex)
                {
                    mat.AlbedoTexture = tex;
                    mat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                }
                mi.SetSurfaceOverrideMaterial(surface++, mat);
            }
            root.AddChild(mi);
        }
        foreach (var s in model.Data.Skeletons)
        {
            var sk = new Node3D { Name = Safe("Skeleton " + s.Name) };
            var world = s.RestWorld();
            for (int i = 0; i < s.Bones.Count; i++)
            {
                var w = world[i];
                sk.AddChild(new Node3D
                {
                    Name = Safe(s.Bones[i].Name),
                    Transform = new Transform3D(new Basis(new Vector3(w.M11, w.M12, w.M13), new Vector3(w.M21, w.M22, w.M23), new Vector3(w.M31, w.M32, w.M33)),
                                                new Vector3(w.M41, w.M42, w.M43)),
                });
            }
            root.AddChild(sk);
        }
        return root;
    }

    static string Safe(string name) => string.IsNullOrEmpty(name) ? "_" : name.Replace(':', '_').Replace('/', '_').Replace('@', '_').Replace('.', '_').Replace('%', '_').Replace('"', '_');
}
