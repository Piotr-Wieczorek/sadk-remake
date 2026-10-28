using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// An item type resolved for drawing (renderer.md §5, §14): its mesh as a rendering-server resource with the item material,
/// and the bounds the original computes on loading it (<c>ItemTypeDesc +0x44</c>, S 0069dbe0), whose size places the
/// stacks at flags and on building sites.
/// </summary>
public sealed class ItemVisual
{
    internal readonly List<Material> Materials = new();

    public required ItemType Type { get; init; }

    /// <summary>
    /// The mesh the batches draw (owned by this visual).
    /// </summary>
    public required Rid Mesh { get; init; }

    /// <summary>
    /// The mesh's bounds in model space.
    /// </summary>
    public required Aabb Bounds { get; init; }

    internal void Free()
    {
        RenderingServer.FreeRid(Mesh);
        Materials.Clear();
    }
}

/// <summary>
/// Resolves item types to <see cref="ItemVisual"/>s once each (world-objects-rendering.md §3.1 step 2): the mesh through the
/// asset cache; the texture is the <c>DiffuseColor</c> of the mesh's first subset, bound for the whole mesh as the original
/// binds the type's one texture (<c>ItemRenderer</c>, S 0069dbe0, S 006cf210); the shader is the shader map's entry of
/// <c>item_shader.fx</c>, its cutout state (<c>ATEST127</c>). A miss is reported once and nothing is drawn for it.
/// </summary>
public sealed class ItemVisuals
{
    /// <summary>
    /// The original's effect of every item (<c>ItemRenderer::Render</c> S 006cf8a0).
    /// </summary>
    public const string Fx = "item_shader.fx";

    readonly RenderContext rc;
    readonly ShaderMap shaders;
    readonly Dictionary<int, ItemVisual?> byType = new();
    readonly HashSet<string> reported = new(StringComparer.Ordinal);

    /// <summary>
    /// Problems, each once.
    /// </summary>
    public List<string> Log { get; } = new();

    public IEnumerable<ItemVisual> Resolved => byType.Values.OfType<ItemVisual>();

    public ItemVisuals(RenderContext rc, ShaderMap shaders)
    {
        this.rc = rc;
        this.shaders = shaders;
    }

    /// <summary>
    /// The visual of an item type, or null when it cannot be drawn (reported).
    /// </summary>
    public ItemVisual? Get(ItemType type)
    {
        if (byType.TryGetValue(type.Index, out var v)) return v;
        v = Build(type, null);
        byType[type.Index] = v;
        return v;
    }

    /// <summary>
    /// The visual of a model that is no item type, drawn with the item shader like one: a mesh by an original reference
    /// (found by its stem, so the code's <c>.GR2</c> names find the converted model) with <paramref name="texture"/> in place
    /// of the model's own (<c>MeshRenderer::SetInstanceTexture</c>); the water street's paddle (<c>WaterStreet::InitBoatResources</c>
    /// S 006d2050: <c>GO_Paddle01.GR2</c> with <c>GO_Warez02.dds</c>). Kept under a type index below every item type's.
    /// </summary>
    public ItemVisual? Model(string mesh, string? texture)
    {
        if (!models.TryGetValue((mesh, texture), out var type))
            models[(mesh, texture)] = type = new ItemType(-1 - models.Count, System.IO.Path.GetFileNameWithoutExtension(mesh.Replace('\\', '/')), mesh);
        if (byType.TryGetValue(type.Index, out var v)) return v;
        v = Build(type, texture);
        byType[type.Index] = v;
        return v;
    }

    readonly Dictionary<(string Mesh, string? Texture), ItemType> models = new();

    ItemVisual? Build(ItemType type, string? textureOverride)
    {
        string what = $"item {type.Name}";
        if (shaders.Find(Fx, null) is not { } fx) { Report($"{what}: {Fx} is not in shaders/fx-map.xml"); return null; }
        if (fx.ShaderFor(ObjectPass.Cutout) is not { } shaderPath) { Report($"{what}: the shader map's {Fx} has no shader"); return null; }
        Shader shader;
        try { shader = rc.Assets.Load<Shader>(shaderPath, AssetKinds.Shader); }
        catch (AssetLoadException x) { Report($"{what}: {shaderPath}: {x.Message}"); return null; }
        if (rc.Find(type.Mesh, AssetKinds.Model) is not { } entry) { Report($"{what}: model {type.Mesh} not found"); return null; }
        ModelAsset model;
        try
        {
            if (rc.Assets.Load<object>(entry.Path, AssetKinds.Model) is not ModelAsset m) { Report($"{what}: {entry.Path} is not a model"); return null; }
            model = m;
        }
        catch (AssetLoadException x) { Report($"{what}: {entry.Path}: {x.Message}"); return null; }

        // the type's one texture: the DiffuseColor of subset 0
        var texturePath = textureOverride ?? model.Data.Meshes.SelectMany(m => m.Primitives).Select(p => p.Material?.Texture(SadkTextureUsage.DiffuseColor)?.Path)
            .FirstOrDefault(p => p is not null);
        if (texturePath is null) { Report($"{what}: {type.Mesh} has no diffuse texture: not drawn"); return null; }
        if (rc.Texture(texturePath) is not { } texture) { Report($"{what}: texture {texturePath} missing: not drawn"); return null; }
        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter("albedo_tex", texture);
        mat.SetShaderParameter("normal_scale", model.Data.Source?.UnitScale ?? 1f);
        mat.SetShaderParameter("receive_shadow", true);
        Rid mesh = default;
        var bounds = new Aabb();
        int surfaces = 0;
        foreach (var m in model.Data.Meshes)
        {
            if (!model.Meshes.TryGetValue(m.Name, out var arrayMesh)) continue;
            int surface = 0;
            foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0))
            {
                int s = surface++;
                if (p.Material is null) continue;                          // helper meshes, never drawn
                if (!mesh.IsValid) mesh = RenderingServer.MeshCreate();
                RenderingServer.MeshAddSurface(mesh, RenderingServer.MeshGetSurface(arrayMesh.GetRid(), s));
                RenderingServer.MeshSurfaceSetMaterial(mesh, surfaces, mat.GetRid());
                bounds = surfaces == 0 ? arrayMesh.GetAabb() : bounds.Merge(arrayMesh.GetAabb());
                surfaces++;
            }
        }
        if (!mesh.IsValid) { Report($"{what}: nothing of {type.Mesh} can be drawn"); return null; }
        var v = new ItemVisual { Type = type, Mesh = mesh, Bounds = bounds };
        v.Materials.Add(mat);
        return v;
    }

    /// <summary>
    /// Adds a line to the log, once.
    /// </summary>
    public void Report(string line)
    {
        if (reported.Add(line)) Log.Add(line);
    }

    /// <summary>
    /// Frees every visual's rendering-server resources.
    /// </summary>
    public void Free()
    {
        foreach (var v in Resolved) v.Free();
        byType.Clear();
    }
}
