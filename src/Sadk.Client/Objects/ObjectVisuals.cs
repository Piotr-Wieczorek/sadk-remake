using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Formats.Settings;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// A landscape element resolved for drawing (a visual descriptor, docs/remake/renderer.md §5): the element of
/// <c>map_objects.xml</c>, its render kind, the shader map entry of its <c>.fx</c>, and a mesh of the rendering server with
/// one surface per drawn material, each with the element's material (shader per render state, texture, light and clip
/// switches). Elements that the original blends and that cast shadows get a second, cutout mesh for a shadow-only
/// batch while "Blended foliage" is on.
/// </summary>
public sealed class ObjectVisual
{
    internal readonly List<Material> Materials = new();

    public required LandscapeElement Element { get; init; }
    public required string Kind { get; init; }
    public required FxEntry Fx { get; init; }

    /// <summary>
    /// The render state of the visible batches.
    /// </summary>
    public required ObjectPass Pass { get; init; }

    /// <summary>
    /// The mesh the batches draw (a rendering server resource owned by this visual).
    /// </summary>
    public required Rid Mesh { get; init; }

    /// <summary>
    /// The cutout mesh of the shadow-only batches, or an empty Rid.
    /// </summary>
    public Rid ShadowMesh { get; init; }

    /// <summary>
    /// The mesh's bounds in model space.
    /// </summary>
    [ModApi]
    public required Aabb Bounds { get; init; }

    /// <summary>
    /// Whether the visible batches cast shadows: the element's <c>shadowCast</c>, never for additive elements, and not for
    /// blended ones (their shadow-only copy casts).
    /// </summary>
    public required bool CastsShadow { get; init; }

    /// <summary>
    /// Drawn blended, so its batches are ordered back to front.
    /// </summary>
    public bool Blended => Pass == ObjectPass.Blend;

    /// <summary>
    /// The detail level of the minimap's overview picture: <c>RenderWaterPass</c> S 00688f70 calls
    /// <c>MapObjLayer::RenderEntries</c> S 0068d360 with detail level 0.
    /// </summary>
    public const int OverviewDetail = 0;

    /// <summary>
    /// Whether the minimap's overview picture draws the element (<c>MapObjLayer::RenderEntries</c> S 0068d360 at
    /// <see cref="OverviewDetail"/>): not <c>transparent</c>, and its <c>priority</c> not above the detail level. A visual has
    /// a mesh, the filter's third condition. [TODO] S 0068d360: the device flag (<c>+0xa8 → +0x20</c>) that lets every
    /// priority through is not read; who sets it is not known.
    /// </summary>
    public bool InOverview => DrawnInOverview(Element);

    /// <summary>
    /// <see cref="InOverview"/> for an element with a mesh.
    /// </summary>
    public static bool DrawnInOverview(LandscapeElement e) => !e.Transparent && e.Priority <= OverviewDetail;

    /// <summary>
    /// Whether the element can be drawn as a far picture (renderer.md §12 "Impostors", <see cref="ObjectImpostors"/>): its
    /// shader map entry says its shaders bake one (<see cref="FxEntry.Impostor"/>) and it is drawn opaque or as a cutout from
    /// one mesh. An element cut at the water (<c>transparent</c>) bakes its model height for the cut.
    /// </summary>
    public bool CanBeImpostor => Fx.Impostor && Pass is ObjectPass.Opaque or ObjectPass.Cutout && !ShadowMesh.IsValid
                                 && !Element.MeshExtended;

    internal void Free()
    {
        RenderingServer.FreeRid(Mesh);
        if (ShadowMesh.IsValid) RenderingServer.FreeRid(ShadowMesh);
        Materials.Clear();
    }
}

/// <summary>
/// Resolves landscape elements to <see cref="ObjectVisual"/>s (renderer.md §5.3), once per element: the model through
/// the asset cache, its diffuse textures, the element's shader through the shader map. A miss (no element, no model,
/// no shader map entry, a material without a texture) is reported once and the element is not drawn; nothing is
/// invented in its place.
/// </summary>
public sealed class ObjectVisuals
{
    readonly RenderContext rc;
    readonly GameSettings settings;
    readonly ShaderMap shaders;
    readonly MapObjectVisuals objectVisuals;
    readonly bool blendedFoliage;
    ReflectionMode reflections;
    // the materials of entries that reflect or have variants, so a change of the reflection mode swaps their shaders
    readonly List<(ShaderMaterial Material, FxEntry Fx, ObjectPass Pass)> reflective = new();
    readonly Dictionary<string, ObjectVisual?> byElement = new(StringComparer.Ordinal);
    // the shader files some built visual's material uses
    readonly HashSet<string> usedShaders = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    // the clusters of the meshType="extended" elements, by element
    readonly Dictionary<string, (SadkMesh, ArrayMesh, int, SadkPrimitive)?> extended = new(StringComparer.Ordinal);

    /// <summary>
    /// Problems, each once.
    /// </summary>
    public List<string> Log { get; } = new();

    public IEnumerable<ObjectVisual> Resolved => byElement.Values.OfType<ObjectVisual>();

    /// <param name="rc">the render context</param>
    /// <param name="settings">the original's settings (map_objects.xml)</param>
    /// <param name="shaders">the shader map</param>
    /// <param name="objectVisuals">core.game's <c>visuals/map-objects.xml</c> (render kinds by element type)</param>
    /// <param name="blendedFoliage">draw what the original blends blended (renderer.md §12) instead of as cutouts</param>
    /// <param name="reflections">the reflection mode, which picks a reflecting entry's shaders</param>
    public ObjectVisuals(RenderContext rc, GameSettings settings, ShaderMap shaders, MapObjectVisuals objectVisuals, bool blendedFoliage,
        ReflectionMode reflections = ReflectionMode.Planar)
    {
        this.rc = rc;
        this.settings = settings;
        this.shaders = shaders;
        this.objectVisuals = objectVisuals;
        this.blendedFoliage = blendedFoliage;
        this.reflections = reflections;
        foreach (var p in shaders.Problems) Report(p);
    }

    /// <summary>
    /// Swaps the shaders of the reflecting entries' materials for a reflection mode; nothing is rebuilt.
    /// </summary>
    public void ApplyReflections(ReflectionMode mode)
    {
        if (mode == reflections) return;
        reflections = mode;
        foreach (var (mat, fx, pass) in reflective)
            if (ShaderPath(fx, pass) is { } path && LoadShader(path) is { } shader && mat.Shader != shader) mat.Shader = shader;
    }

    /// <summary>
    /// An entry's shader for a render state in the current reflection mode; a reflecting entry without a variant for the
    /// mode is reported and drawn with its own shader, without reflection.
    /// </summary>
    string? ShaderPath(FxEntry fx, ObjectPass pass)
    {
        var path = fx.ShaderFor(pass, reflections, out bool fellBack);
        if (fellBack && fx.Mirror) Report($"shader map entry {fx.Id}: no {reflections} variant: drawn without reflection");
        return path;
    }

    Shader? LoadShader(string path)
    {
        try { return rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException x) { Report($"{path}: {x.Message}"); return null; }
    }

    /// <summary>
    /// The visual of a landscape element, or null when it cannot be drawn (reported).
    /// </summary>
    public ObjectVisual? Get(string element)
    {
        if (byElement.TryGetValue(element, out var v)) return v;
        v = Build(element);
        byElement[element] = v;
        return v;
    }

    // an element's shader map entry: a remake shader path in its shader attribute (renderer.md §5.2), else the .fx through
    // the shader map
    FxEntry? FxOf(LandscapeElement e) =>
        e.Shader.EndsWith(".gdshader", StringComparison.OrdinalIgnoreCase)
            ? new FxEntry(e.Shader, e.Shader, null, ShaderMap.PlainKind, false, false,
                Enum.GetValues<ObjectPass>().ToDictionary(p => p, _ => e.Shader))
            : shaders.Find(e.Shader, e.Type);

    /// <summary>
    /// How many elements <see cref="BuildUnused"/> builds at most for one shader file that none of them turned out to use
    /// (an element's render state depends on its textures, known only once it is built).
    /// </summary>
    public const int UnusedTries = 3;

    /// <summary>
    /// Builds, for every shader file the settings' elements can be drawn with and no built visual uses, an element that is
    /// drawn with it, and returns those visuals: the looks a world does not show yet but a match can bring (a crop, a
    /// planted tree, a mod's object), for <see cref="Sadk.Presentation.Rendering.PipelineWarmup"/>. The elements are tried in
    /// name order; which render states an element takes follows from its blend mode and its entry, and for the plain ones
    /// from its textures' alpha, so up to <see cref="UnusedTries"/> are built for a file that stays unused. An element that
    /// cannot be drawn is skipped without a report (the map does not show it).
    /// </summary>
    public List<ObjectVisual> BuildUnused()
    {
        var built = new List<ObjectVisual>();
        var tries = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var wanted = new List<string>();
        foreach (var (name, e) in settings.Elements.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (byElement.ContainsKey(name) || FxOf(e) is not { } fx) continue;
            wanted.Clear();
            foreach (var pass in PassesOf(e, fx))
                if (fx.ShaderFor(pass, reflections, out _) is { } path && !usedShaders.Contains(path) && !wanted.Contains(path)
                    && tries.GetValueOrDefault(path) < UnusedTries)
                    wanted.Add(path);
            if (wanted.Count == 0) continue;
            foreach (var path in wanted) tries[path] = tries.GetValueOrDefault(path) + 1;
            int before = usedShaders.Count, reports = Log.Count;
            var v = Get(name);
            // what the map does not show is not its problem
            if (Log.Count > reports) Log.RemoveRange(reports, Log.Count - reports);
            if (v is not null && usedShaders.Count > before) built.Add(v);
        }
        return built;
    }

    // the render states an element's surfaces can take (Build's PassFor): additive, the original's blending (blended or cut
    // out by the setting), or by each texture's alpha
    IEnumerable<ObjectPass> PassesOf(LandscapeElement e, FxEntry fx)
    {
        if (e.BlendMode == 2) return [ObjectPass.Add];
        if (e.BlendMode == 1 || fx.PassBlend) return blendedFoliage ? [ObjectPass.Blend, ObjectPass.Cutout] : [ObjectPass.Cutout];
        return [ObjectPass.Opaque, ObjectPass.Cutout];
    }

    ObjectVisual? Build(string name)
    {
        if (!settings.Elements.TryGetValue(name, out var e)) { Report($"{name}: no <LandscapeElement>"); return null; }
        var fx = FxOf(e);
        if (fx is null) { Report($"{name}: shader {e.Shader} is not in shaders/fx-map.xml"); return null; }
        var kind = objectVisuals.KindOfType(e.Type) ?? fx.Kind;

        if (rc.Find(e.Mesh, AssetKinds.Model) is not { } entry) { Report($"{name}: model {e.Mesh} not found"); return null; }
        ModelAsset model;
        try
        {
            if (rc.Assets.Load<object>(entry.Path, AssetKinds.Model) is not ModelAsset m) { Report($"{name}: {entry.Path} is not a model"); return null; }
            model = m;
        }
        catch (AssetLoadException x) { Report($"{name}: {entry.Path}: {x.Message}"); return null; }

        // blend mode 1 and the shaders whose own passes blend: drawn as cutouts unless the original's blending is asked for
        bool originalBlends = e.BlendMode == 1 || fx.PassBlend;
        bool casts = e.BlendMode != 2 && e.ShadowCast;
        ObjectPass PassFor(bool alpha) =>
            e.BlendMode == 2 ? ObjectPass.Add
            : originalBlends ? (blendedFoliage ? ObjectPass.Blend : ObjectPass.Cutout)
            : alpha ? ObjectPass.Cutout : ObjectPass.Opaque;

        // The original bakes the model's scale into its vertices and transforms the normals with the inverse
        // transpose, so they are 1 / s long; a converted KEX model keeps its unit scale (light_original.gdshaderinc).
        float normalScale = model.Data.Source?.UnitScale ?? 1f;

        var visual = BuildMesh(name, e, fx, model, normalScale, alpha => PassFor(alpha), out var materials, out var bounds, out var mainPass);
        if (visual is not { } mesh) return null;
        Rid shadowMesh = default;
        var shadowMaterials = new List<Material>();
        if (casts && mainPass == ObjectPass.Blend)
            shadowMesh = BuildMesh(name, e, fx, model, normalScale, _ => ObjectPass.Cutout, out shadowMaterials, out _, out _) ?? default;
        var v = new ObjectVisual
        {
            Element = e, Kind = kind, Fx = fx, Pass = mainPass, Mesh = mesh, ShadowMesh = shadowMesh, Bounds = bounds,
            CastsShadow = casts && mainPass != ObjectPass.Blend,
        };
        v.Materials.AddRange(materials);
        v.Materials.AddRange(shadowMaterials);
        return v;
    }

    /// <summary>
    /// One rendering-server mesh with the model's drawn surfaces (every mesh of the file, as the original draws a map
    /// object's model whole), each with its material for the element. Null when no surface can be drawn.
    /// </summary>
    Rid? BuildMesh(string name, LandscapeElement e, FxEntry fx, ModelAsset model, float normalScale, Func<bool, ObjectPass> passFor,
        out List<Material> materials, out Aabb bounds, out ObjectPass mainPass)
    {
        materials = new List<Material>();
        bounds = new Aabb();
        mainPass = ObjectPass.Opaque;
        Rid mesh = default;
        int surfaces = 0;
        bool first = true;
        foreach (var (m, arrayMesh, s, p) in Surfaces(name, e, model))
        {
            var path = p.Material!.Texture(SadkTextureUsage.DiffuseColor)?.Path;
            if (path is null) { Report($"{name}: {m.Name}: material {p.Material.Name} has no diffuse texture: not drawn"); continue; }
            if (rc.Texture(path) is not { } tex) { Report($"{name}: {m.Name}: texture {path} missing: not drawn"); continue; }
            var pass = passFor(HasAlpha(tex));
            var shaderPath = ShaderPath(fx, pass);
            if (shaderPath is null) { Report($"{name}: shader map entry {fx.Id} has no shader"); continue; }
            Shader shader;
            try { shader = rc.Assets.Load<Shader>(shaderPath, AssetKinds.Shader); }
            catch (AssetLoadException x) { Report($"{name}: {shaderPath}: {x.Message}"); continue; }
            usedShaders.Add(shaderPath);
            var mat = new ShaderMaterial { Shader = shader };
            if (fx.Mirror || fx.Reflections is { } rv && rv.Modes.Any()) reflective.Add((mat, fx, pass));
            mat.SetShaderParameter("albedo_tex", tex);
            mat.SetShaderParameter("normal_scale", normalScale);
            mat.SetShaderParameter("receive_shadow", e.ShadowReceive);
            mat.SetShaderParameter("clip_water", e.Transparent);
            materials.Add(mat);
            if (!mesh.IsValid) mesh = RenderingServer.MeshCreate();
            // from the CPU's arrays, not read back from the GPU (ModelAsset.AddSurfaceTo)
            if (clusterArrays.TryGetValue(arrayMesh, out var cluster)) MeshSurfaces.Add(mesh, RenderingServer.PrimitiveType.Triangles, cluster);
            else model.AddSurfaceTo(mesh, m.Name, s);
            RenderingServer.MeshSurfaceSetMaterial(mesh, surfaces++, mat.GetRid());
            // the stronger state wins for the batch's flags: a blended surface makes the batch blended
            if (pass > mainPass) mainPass = pass;
            var box = arrayMesh.GetAabb();
            bounds = first ? box : bounds.Merge(box);
            first = false;
        }
        if (!mesh.IsValid) { Report($"{name}: nothing of {e.Mesh} can be drawn"); return null; }
        return mesh;
    }

    // the drawn surfaces of a model: every primitive with triangles and a material (helper meshes without one the original
    // never draws), or for meshType="extended" the one surface of its cluster with the first subset's material
    // (InstanceMeshRenderer::LoadMesh S 006b9690 takes the texture of the merged mesh's first subset)
    IEnumerable<(SadkMesh Mesh, ArrayMesh Arrays, int Surface, SadkPrimitive Primitive)> Surfaces(string name, LandscapeElement e, ModelAsset model)
    {
        if (e.MeshExtended)
        {
            if (Extended(name, e, model) is { } cluster) yield return cluster;
            yield break;
        }
        foreach (var m in model.Data.Meshes)
        {
            if (!model.Meshes.TryGetValue(m.Name, out var arrayMesh)) continue;
            int surface = 0;
            foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0))
            {
                int s = surface++;
                if (p.Material is not null) yield return (m, arrayMesh, s, p);
            }
        }
    }

    // ExtendedMesh, once per element (the visible and the shadow mesh share it): the model's drawn subsets in file order
    // are the variants, one per primitive with its mesh's vertices (the shipped model has one primitive per mesh, so the
    // blocks are the original's equal subsets)
    // the arrays of each extended mesh, which the batch meshes take their surface from
    readonly Dictionary<ArrayMesh, Godot.Collections.Array> clusterArrays = new();

    (SadkMesh, ArrayMesh, int, SadkPrimitive)? Extended(string name, LandscapeElement e, ModelAsset model)
    {
        if (extended.TryGetValue(name, out var known)) return known;
        var variants = new List<ExtendedVariant>();
        (SadkMesh Mesh, SadkPrimitive Primitive)? firstSubset = null;
        foreach (var m in model.Data.Meshes)
            foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0 && p.Material is not null))
            {
                firstSubset ??= (m, p);
                variants.Add(new ExtendedVariant(
                    m.Positions.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray(), p.Indices.Select(i => (int)i).ToArray(),
                    m.Normals?.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray(),
                    m.Colors?.Select(c => new Color(c.X, c.Y, c.Z, c.W)).ToArray(),
                    m.TexCoords.Count > 0 ? m.TexCoords[0].Select(t => new Vector2(t.X, t.Y)).ToArray() : null,
                    m.TexCoords.Count > 1 ? m.TexCoords[1].Select(t => new Vector2(t.X, t.Y)).ToArray() : null));
            }
        (SadkMesh, ArrayMesh, int, SadkPrimitive)? result = null;
        if (firstSubset is { } f && ExtendedMesh.Build(variants) is { } c)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = c.Positions;
            if (c.Normals is not null) arrays[(int)Mesh.ArrayType.Normal] = c.Normals;
            if (c.Colors is not null) arrays[(int)Mesh.ArrayType.Color] = c.Colors;
            if (c.Uvs is not null) arrays[(int)Mesh.ArrayType.TexUV] = c.Uvs;
            if (c.Uvs2 is not null) arrays[(int)Mesh.ArrayType.TexUV2] = c.Uvs2;
            arrays[(int)Mesh.ArrayType.Index] = c.Indices;
            var cluster = new ArrayMesh { ResourceName = $"{name} (extended)" };
            MeshSurfaces.Add(cluster, Mesh.PrimitiveType.Triangles, arrays);
            clusterArrays[cluster] = arrays;
            result = (f.Mesh, cluster, 0, f.Primitive);
        }
        else Report($"{name}: {e.Mesh}: no subsets for its extended mesh: not drawn");
        extended[name] = result;
        return result;
    }

    /// <summary>
    /// Whether a texture's format has an alpha channel. One-bit DXT1 alpha is converted to BC3 (DXT5) by the converter
    /// (decision 7, 2026-10-15), so a DXT1 texture here has none.
    /// </summary>
    static bool HasAlpha(Texture2D tex) => tex is ImageTexture it && it.GetFormat() switch
    {
        Image.Format.Dxt3 or Image.Format.Dxt5 or Image.Format.Rgba8 or Image.Format.Rgba4444 or Image.Format.La8
            or Image.Format.BptcRgba or Image.Format.Etc2Rgba8 or Image.Format.Rgbaf or Image.Format.Rgbah => true,
        _ => false,
    };

    void Report(string line)
    {
        if (reported.Add(line)) Log.Add(line);
    }

    /// <summary>
    /// Frees every visual's rendering-server resources.
    /// </summary>
    public void Free()
    {
        foreach (var v in Resolved) v.Free();
        byElement.Clear();
        usedShaders.Clear();
        extended.Clear();
        foreach (var a in clusterArrays.Values) a.Dispose();
        clusterArrays.Clear();
        reflective.Clear();
    }
}
