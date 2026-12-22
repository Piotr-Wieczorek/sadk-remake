using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// One LOD part of a building type (rendering.md §3.9 "LOD meshes"): one mesh of its file (the one named <c>House</c>,
/// else the first), bound rigidly to the type's skeleton (every vertex follows its first bone with weight 1, as
/// <c>house_shader.fx</c> reads <c>BLENDINDICES.x</c> only), with the house material and its cut variant per surface.
/// </summary>
public sealed class BuildingPart
{
    public required string File { get; init; }
    public required string MeshName { get; init; }
    public required ArrayMesh Mesh { get; init; }

    /// <summary>
    /// The binding to the type's skeleton, or null for a mesh without bones (drawn unskinned).
    /// </summary>
    public Skin? Skin { get; init; }

    /// <summary>
    /// Per surface: the material of the whole building and of the building cut by a plane (both sides drawn).
    /// </summary>
    public required Material[] Whole { get; init; }

    /// <inheritdoc cref="Whole"/>
    public required Material[] Cut { get; init; }

    /// <summary>
    /// The mesh's bounds in model space.
    /// </summary>
    public required Aabb Bounds { get; init; }

    readonly Dictionary<float, Material[]> wholeBySlot = new();

    /// <summary>
    /// <see cref="Whole"/> with the colour-map offset of a variation slot: copies made once per offset and shared by every
    /// building in that slot (the house shader's <c>color_map_offset</c> is a material uniform, renderer.md §7.4).
    /// </summary>
    public Material[] WholeWith(float colourOffset)
    {
        if (wholeBySlot.TryGetValue(colourOffset, out var set)) return set;
        set = Whole.Select(m => WithOffset(m, colourOffset)).ToArray();
        wholeBySlot[colourOffset] = set;
        return set;
    }

    // a copy of a house material with the offset (a material of another shader stays shared)
    static Material WithOffset(Material m, float colourOffset)
    {
        if (m is not ShaderMaterial shared) return m;
        var copy = (ShaderMaterial)shared.Duplicate();
        copy.SetShaderParameter("color_map_offset", colourOffset);
        return copy;
    }
}

/// <summary>
/// A building type resolved for drawing (a visual descriptor, docs/remake/renderer.md §5, §13): its <c>buildings.xml</c>
/// entry, skeleton, LOD parts, construction frame, ground decal, clips, fire points and flag bone. Built once per type and
/// shared by every building of it; a building's own values (colour slot, frame stage) pick shared copies of its materials
/// (<see cref="BuildingPart.WholeWith"/>, <see cref="FrameAt"/>), a cut building draws with copies of its own while the cut
/// lasts (<see cref="BuildingParts"/>): no instance uniforms, of which Godot reserves 16 slots of a global buffer per instance
/// (renderer.md §7.4).
/// </summary>
public sealed class BuildingVisual
{
    public required BuildingDescriptor Descriptor { get; init; }

    /// <summary>
    /// The type's skeleton (from its <c>mesh</c> file, loaded as the type's animated model), or null.
    /// </summary>
    public SadkSkeleton? Skeleton { get; init; }

    /// <summary>
    /// LOD part 0 (the <c>mesh</c> file) and the <c>…LOD0</c> part where it exists.
    /// </summary>
    public required IReadOnlyList<BuildingPart> Parts { get; init; }

    /// <summary>
    /// The frame meshes <c>"0" .. "N − 1"</c> merged in that order, the subset index in <c>CUSTOM0.x</c>; null without a
    /// frame.
    /// </summary>
    public ArrayMesh? Frame { get; init; }

    /// <summary>
    /// The frame's subset count (<c>BuildingDesc +0xa4</c>).
    /// </summary>
    public int StageCount { get; init; }

    readonly Dictionary<int, Material?> frameStages = new();

    /// <summary>
    /// The frame's material showing its first <paramref name="stage"/> subsets: a copy of the frame's material per stage,
    /// shared by every frame of the type at that stage; null without a frame.
    /// </summary>
    public Material? FrameAt(int stage)
    {
        if (frameStages.TryGetValue(stage, out var m)) return m;
        m = null;
        if (Frame is { } f && f.GetSurfaceCount() > 0 && f.SurfaceGetMaterial(0) is ShaderMaterial shared)
        {
            var copy = (ShaderMaterial)shared.Duplicate();
            copy.SetShaderParameter("stage", (float)stage);
            m = copy;
        }
        frameStages[stage] = m;
        return m;
    }

    /// <summary>
    /// The frame's material of every stage made now (<see cref="FrameAt"/>), so a site reaching a stage first mid-match does
    /// not copy the material then (<see cref="BuildingLayer.Prepare"/>).
    /// </summary>
    internal void PrepareFrames()
    {
        for (int stage = 0; stage <= StageCount; stage++) FrameAt(stage);
    }

    /// <summary>
    /// The ground decal: the <c>GROUND</c> mesh as triangles in model space (positions, texture coordinates and normals, three
    /// per triangle), its texture and material, or null; laid on the terrain per building (<see cref="HouseDecalSet{TKey}"/>).
    /// A mesh without normals has (0, 1, 0), as <c>TriangleList::AddMeshTransformed</c> S 0076e530 takes
    /// <c>g_DefaultMeshNormal</c> (S 00882864).
    /// </summary>
    public HouseDecalMesh? Decal { get; init; }

    /// <summary>
    /// The model's height for the construction cut: <c>maxY − minY</c> of the last LOD part loaded (every part writes
    /// the same bounds field, rendering.md §3.9).
    /// </summary>
    public float ModelHeight { get; init; }

    /// <summary>
    /// Everything the type draws, in model space at rest: the notifier's box.
    /// </summary>
    public Aabb Bounds { get; init; }

    /// <summary>
    /// The picking mesh of LOD part 0 (<c>BuildingDesc +0x60</c>, the whole mesh the part is read from, every primitive), or
    /// null; the building's own ray test (<c>Building::Render</c> S 006aae60, vtable slot 9) tests it.
    /// </summary>
    public BuildingPickMesh? Pick { get; init; }

    /// <summary>
    /// The picking mesh of the merged construction frame (<c>BuildingDesc +0xac</c>), or null without a frame.
    /// </summary>
    public BuildingPickMesh? FramePick { get; init; }

    /// <summary>
    /// The frame's triangles drawn up to each stage (<c>BuildingDesc +0xa8</c>, <see cref="StageCount"/> + 1 entries: entry
    /// <c>k</c> the triangles of the frame meshes <c>"0" .. k − 1</c>, entry 0 = 0); empty without a frame.
    /// </summary>
    public IReadOnlyList<int> FrameTriangles { get; init; } = Array.Empty<int>();

    /// <summary>
    /// The door's clips (slot 0) and the work slot's (slot 1), each slot's in a library of its own, keyed by the clip's name
    /// (<see cref="BuildingClip"/>: <c>DoorOpen</c> and <c>DoorClose</c> on the door, <c>Working</c> and a mod's own clips on
    /// the work slot); null where the type has none.
    /// </summary>
    public AnimationLibrary? DoorClips { get; init; }

    /// <inheritdoc cref="DoorClips"/>
    public AnimationLibrary? WorkClips { get; init; }

    /// <summary>
    /// The fire points' bones in order: <c>FIRE_03</c>, <c>FIRE_06</c>, ... (<see cref="BuildingRules.FireBoneNames"/>, S 006ac510).
    /// </summary>
    public IReadOnlyList<string> FireBones { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The bone <c>MILFLAG</c> (<c>BuildingDesc +0xbc</c>) when the skeleton has it.
    /// </summary>
    public string? FlagBone { get; init; }

    /// <summary>
    /// For a remains type: part 0 drawn as the frame pass draws ruins (no light map, no colour map, no alpha test,
    /// unskinned), with the frame material per surface.
    /// </summary>
    public bool Ruin { get; init; }
}

/// <summary>
/// Resolves building types to <see cref="BuildingVisual"/>s (renderer.md §5.3), once per descriptor: models through the
/// asset cache, their textures, the shaders <c>visuals/buildings.xml</c> names. A miss (no descriptor, no model, a
/// surface without a texture) is reported once and left out; the layer draws a type without a descriptor with the
/// document's default (<see cref="BuildingLooks.DefaultBuilding"/>).
/// </summary>
public sealed class BuildingVisuals
{
    /// <summary>
    /// The name of a part's mesh in its file (S 006d4060); without it the file's first mesh.
    /// </summary>
    public const string HouseMesh = "House";

    /// <summary>
    /// The ground decal's mesh in the type's <c>mesh</c> file (rendering.md §3.9).
    /// </summary>
    public const string GroundMesh = DecalMeshes.GroundMesh;

    /// <summary>
    /// The military flag's bone (<c>BuildingDesc +0xbc</c>).
    /// </summary>
    public const string FlagBoneName = "MILFLAG";

    readonly RenderContext rc;
    readonly BuildingDescriptors descriptors;
    readonly BuildingLooks looks;
    readonly Dictionary<string, BuildingVisual?> byName = new(StringComparer.Ordinal), ruins = new(StringComparer.Ordinal);
    readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    readonly Dictionary<string, Shader?> shaders = new(StringComparer.Ordinal);
    readonly Dictionary<int, ArrayMesh?> flagMeshes = new();
    readonly Dictionary<(int, float), Material?> flagMaterials = new();
    readonly Dictionary<(int, float, Color), Material?> flagColours = new();
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    readonly HashSet<float> unitScales = new();

    /// <summary>
    /// Problems, each once.
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// The colour map (<c>&lt;Buildings colorMap&gt;</c>), or null when it does not load.
    /// </summary>
    public Texture2D? ColorMap { get; }

    /// <summary>
    /// The clips' speed: <c>graphics.xml &lt;Animations globalSpeed&gt;</c> (<c>g_AnimTimeScale</c> S 00884a6c, 1.0 without
    /// it).
    /// </summary>
    public float AnimationSpeed { get; }

    public IEnumerable<BuildingVisual> Resolved => byName.Values.Concat(ruins.Values).OfType<BuildingVisual>();

    /// <summary>
    /// The unit scales of the model files read (their normals' length, rendering.md §3; light_original.gdshaderinc).
    /// </summary>
    public IReadOnlyCollection<float> UnitScales => unitScales;

    public BuildingVisuals(RenderContext rc, BuildingDescriptors descriptors, BuildingLooks looks, float animationSpeed)
    {
        this.rc = rc;
        this.descriptors = descriptors;
        this.looks = looks;
        AnimationSpeed = animationSpeed;
        foreach (var p in descriptors.Problems) Report(p);
        foreach (var p in looks.Problems) Report(p);
        ColorMap = rc.Texture(descriptors.ColorMap);
        if (ColorMap is null) Report($"colour map {descriptors.ColorMap} does not load: no colour variation");
    }

    /// <summary>
    /// <c>visuals/buildings.xml</c> as the visuals read it.
    /// </summary>
    public BuildingLooks Looks => looks;

    /// <summary>
    /// <c>buildings.xml</c> has a descriptor of the name.
    /// </summary>
    public bool Describes(string name) => descriptors.Find(name) is not null;

    /// <summary>
    /// A building type's visual by its <c>buildings.xml</c> name, or null when it cannot be drawn (reported).
    /// </summary>
    public BuildingVisual? Get(string name)
    {
        if (byName.TryGetValue(name, out var v)) return v;
        v = Build(name, ruin: false);
        byName[name] = v;
        return v;
    }

    /// <summary>
    /// A remains type's visual by its <c>buildings.xml</c> name, drawn as a ruin.
    /// </summary>
    public BuildingVisual? GetRuin(string name)
    {
        if (ruins.TryGetValue(name, out var v)) return v;
        v = Build(name, ruin: true);
        ruins[name] = v;
        return v;
    }

    /// <summary>
    /// The military flag mesh of an index (<see cref="BuildingRules.FlagMesh"/>), or null.
    /// </summary>
    public ArrayMesh? FlagMesh(int index, out float unitScale)
    {
        unitScale = 1;
        if (index < 0 || index >= looks.FlagMeshes.Count) { Report($"military flag mesh {index} is not in visuals/buildings.xml"); return null; }
        if (!flagMeshes.TryGetValue(index, out var mesh))
        {
            mesh = null;
            if (LoadModel(looks.FlagMeshes[index], "military flag") is { } model && model.Meshes.FirstOrDefault() is { } m)
            {
                mesh = StaticMesh(m, null);
                if (mesh is not null) mesh.SetMeta("unit_scale", model.Source?.UnitScale ?? 1f);
            }
            flagMeshes[index] = mesh;
        }
        if (mesh is not null) unitScale = (float)mesh.GetMeta("unit_scale", 1f);
        return mesh;
    }

    /// <summary>
    /// Every military flag mesh of <c>visuals/buildings.xml</c> read now (<see cref="FlagMesh"/>), so a type's first flag
    /// mid-match does not read its file then (<see cref="BuildingLayer.Prepare"/>).
    /// </summary>
    public void PrepareFlags()
    {
        for (int i = 0; i < looks.FlagMeshes.Count; i++) FlagMesh(i, out _);
    }

    /// <summary>
    /// The military flag material of a texture index, or null.
    /// </summary>
    public Material? FlagMaterial(int texture, float unitScale)
    {
        if (flagMaterials.TryGetValue((texture, unitScale), out var m)) return m;
        m = null;
        if (texture < 0 || texture >= looks.FlagTextures.Count) Report($"military flag texture {texture} is not in visuals/buildings.xml");
        else if (rc.Texture(looks.FlagTextures[texture]) is not { } tex) Report($"military flag texture {looks.FlagTextures[texture]} missing");
        else if (Shader(looks.FlagShader) is { } shader)
        {
            var mat = new ShaderMaterial { Shader = shader };
            mat.SetShaderParameter("flag_tex", tex);
            mat.SetShaderParameter("normal_scale", unitScale);
            m = mat;
        }
        flagMaterials[(texture, unitScale)] = m;
        return m;
    }

    /// <summary>
    /// <see cref="FlagMaterial(int, float)"/> with the cloth in an owner's colour: a copy per colour, shared by the flags of
    /// that colour (the shader's <c>flag_color</c> is a material uniform, renderer.md §7.4), or null.
    /// </summary>
    public Material? FlagMaterial(int texture, float unitScale, Color colour)
    {
        var key = (texture, unitScale, new Color(colour.R, colour.G, colour.B));
        if (flagColours.TryGetValue(key, out var m)) return m;
        if (FlagMaterial(texture, unitScale) is ShaderMaterial shared)
        {
            var copy = (ShaderMaterial)shared.Duplicate();
            copy.SetShaderParameter("flag_color", new Vector3(colour.R, colour.G, colour.B));
            m = copy;
        }
        flagColours[key] = m;
        return m;
    }

    BuildingVisual? Build(string name, bool ruin)
    {
        if (descriptors.Find(name) is not { } d) { Report($"{name}: no <Building> in buildings.xml: not drawn"); return null; }
        if (LoadModel(d.Mesh, name) is not { } model) return null;
        var skeleton = model.Skeletons.FirstOrDefault();

        // the LOD parts: part 0 the mesh file, then …LOD0, …LOD1 while they exist (.gr2 is read as .KEX)
        var files = new List<(string File, SadkModel Model)> { (d.Mesh, model) };
        foreach (var f in d.LodFiles(path => rc.Find(path, AssetKinds.Model) is not null))
            if (LoadModel(f, name) is { } lod) files.Add((f, lod));
        var parts = new List<BuildingPart>();
        BuildingPickMesh? pick = null;
        foreach (var (file, m) in files)
        {
            var mesh = m.FindMesh(HouseMesh) ?? m.Meshes.FirstOrDefault();
            if (mesh is null) { Report($"{name}: {file} has no mesh"); continue; }
            if (PartOf(name, file, mesh, skeleton, m.Source?.UnitScale ?? 1f, ruin) is { } part)
            {
                // the pick mesh of LOD part 0 (LoadResources S 006d4060: PickMesh::ctor of lodParts[0]'s mesh, no bone source)
                if (parts.Count == 0) pick = BuildingPickMesh.Of(mesh);
                parts.Add(part);
            }
            else if (parts.Count == 0) return null;
        }
        if (parts.Count == 0) return null;
        // every part writes the same bounds field: the last one loaded decides the model height
        var last = parts[^1].Bounds;
        var bounds = parts.Select(p => p.Bounds).Aggregate((a, b) => a.Merge(b));

        ArrayMesh? frame = null;
        int stages = 0;
        BuildingPickMesh? framePick = null;
        int[] frameTriangles = Array.Empty<int>();
        if (!ruin && d.Frame is { } frameFile && LoadModel(frameFile, name) is { } fm)
        {
            frame = FrameMesh(name, frameFile, fm, out stages, out framePick, out frameTriangles);
            if (frame is not null) bounds = bounds.Merge(frame.GetAabb());
        }

        HouseDecalMesh? decal = null;
        if (DecalMeshes.Read(model, GroundMesh) is { } g)
        {
            var path = g.Texture;
            if (path is null) Report($"{name}: its GROUND mesh has no texture: no ground decal");
            else if (rc.Texture(path) is not { } tex) Report($"{name}: decal texture {path} missing: no ground decal");
            else decal = new HouseDecalMesh(g.Positions, g.Uvs, g.Normals, tex);
        }

        var fire = skeleton is null ? new List<string>() : BuildingRules.FireBoneNames(n => skeleton.FindBone(n) >= 0).ToList();

        var door = ruin ? null : Clips(name, skeleton, d.Clips.Values.Where(c => c.Door));
        var work = ruin ? null : Clips(name, skeleton, d.Clips.Values.Where(c => !c.Door));
        // the two slots play at once; where both move a bone, the later player's pose wins (the original averages them)
        var shared = MovedBones(door).Intersect(MovedBones(work)).ToList();
        if (shared.Count > 0) Report($"{name}: the door and work clips both move {string.Join(", ", shared)}");
        return new BuildingVisual
        {
            Descriptor = d, Skeleton = skeleton, Parts = parts, Frame = frame, StageCount = stages,
            Decal = decal, ModelHeight = last.Size.Y, Bounds = bounds,
            Pick = pick, FramePick = frame is null ? null : framePick, FrameTriangles = frame is null ? Array.Empty<int>() : frameTriangles,
            DoorClips = door, WorkClips = work,
            FireBones = fire, FlagBone = skeleton?.FindBone(FlagBoneName) >= 0 ? FlagBoneName : null, Ruin = ruin,
        };
    }

    SadkModel? LoadModel(string reference, string owner)
    {
        if (rc.Find(reference, AssetKinds.Model) is not { } entry) { Report($"{owner}: model {reference} not found"); return null; }
        try
        {
            if (rc.Assets.Load<object>(entry.Path, AssetKinds.Model) is ModelAsset m)
            {
                if (m.Data.Source is { } s) unitScales.Add(s.UnitScale);
                return m.Data;
            }
            Report($"{owner}: {entry.Path} is not a model");
        }
        catch (AssetLoadException x) { Report($"{owner}: {entry.Path}: {x.Message}"); }
        return null;
    }

    /// <summary>
    /// A LOD part: the mesh with its rigid binding and the materials of its surfaces.
    /// </summary>
    BuildingPart? PartOf(string name, string file, SadkMesh m, SadkSkeleton? skeleton, float unitScale, bool ruin)
    {
        if (m.VertexCount == 0) { Report($"{name}: {file}: mesh {m.Name} is empty"); return null; }
        var whole = new List<Material>();
        var cut = new List<Material>();
        var prims = new List<SadkPrimitive>();
        foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0))
        {
            if (p.Material is null) continue;
            var diffuse = p.Material.Texture(SadkTextureUsage.DiffuseColor)?.Path;
            if (diffuse is null || rc.Texture(diffuse) is not { } tex) { Report($"{name}: {file}: material {p.Material.Name} has no diffuse texture: not drawn"); continue; }
            if (ruin)
            {
                if (FrameMaterial(tex, unitScale) is not { } fmat) return null;
                whole.Add(fmat);
                cut.Add(fmat);
            }
            else
            {
                var lightPath = p.Material.Texture(SadkTextureUsage.SelfIllumination)?.Path;
                var light = lightPath is null ? null : rc.Texture(lightPath);
                if (light is null) Report($"{name}: {file}: material {p.Material.Name} has no light map: drawn without one");
                if (HouseMaterial(looks.HouseShader, tex, light, unitScale) is not { } w || HouseMaterial(looks.CutShader, tex, light, unitScale) is not { } c)
                    return null;
                whole.Add(w);
                cut.Add(c);
            }
            prims.Add(p);
        }
        if (prims.Count == 0) { Report($"{name}: nothing of {file} can be drawn"); return null; }

        Skin? skin = null;
        bool skinned = !ruin && skeleton is not null && m.IsSkinned;
        if (skinned)
        {
            skin = new Skin();
            foreach (var bone in m.BoneNames)
            {
                int b = skeleton!.FindBone(bone);
                if (b < 0) { Report($"{name}: {file}: bone {bone} is not in the skeleton: bound to its first bone"); b = 0; }
                skin.AddBind(b, ToGodot(skeleton.Bones[b].InverseBind));
            }
        }
        var mesh = new ArrayMesh { ResourceName = $"{name}:{m.Name}" };
        var arrays = Arrays(m, skinned, frameStage: ruin ? 0 : null);
        var format = ruin ? CustomFormat(Mesh.ArrayCustomFormat.RFloat) : CustomFormat(Mesh.ArrayCustomFormat.RgFloat);
        foreach (var p in prims)
        {
            var a = (Godot.Collections.Array)arrays.Duplicate();
            a[(int)Mesh.ArrayType.Index] = p.Indices.Select(i => (int)i).ToArray();
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, a, format);
        }
        return new BuildingPart
        {
            File = file, MeshName = m.Name, Mesh = mesh, Skin = skin, Whole = whole.ToArray(), Cut = cut.ToArray(),
            Bounds = Bounds(m.Positions),
        };
    }

    /// <summary>
    /// The frame meshes <c>"0" .. "N − 1"</c> in that order as one surface, the subset index in <c>CUSTOM0.x</c>; the texture
    /// is subset 0's first texture entry (rendering.md §3.9 "Frame").
    /// </summary>
    ArrayMesh? FrameMesh(string name, string file, SadkModel model, out int stages, out BuildingPickMesh? pick, out int[] triangles)
    {
        stages = 0;
        pick = null;
        triangles = Array.Empty<int>();
        var numbered = new List<(int Index, SadkMesh Mesh)>();
        foreach (var m in model.Meshes)
        {
            if (int.TryParse(m.Name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int i)) numbered.Add((i, m));
            else Report($"{name}: frame {file}: mesh {m.Name} is not a stage number: left out");
        }
        numbered.Sort((a, b) => a.Index.CompareTo(b.Index));
        if (numbered.Count == 0) { Report($"{name}: frame {file} has no stage meshes"); return null; }
        for (int k = 0; k < numbered.Count; k++)
            if (numbered[k].Index != k) { Report($"{name}: frame {file}: stages are not 0 .. {numbered.Count - 1}: drawn in name order"); break; }
        var first = numbered[0].Mesh.Primitives.FirstOrDefault(p => p.Material is not null)?.Material;
        var path = first?.Textures.FirstOrDefault()?.Path;
        if (path is null || rc.Texture(path) is not { } tex) { Report($"{name}: frame {file}: texture of subset 0 missing: no frame"); return null; }
        if (FrameMaterial(tex, model.Source?.UnitScale ?? 1f) is not { } material) return null;

        var pos = new List<Vector3>();
        var nrm = new List<Vector3>();
        var uv = new List<Vector2>();
        var stage = new List<float>();
        var idx = new List<int>();
        // the running sum of the subsets' triangles (LoadResources S 006d4060: BuildingDesc +0xa8, entry 0 = 0)
        triangles = new int[numbered.Count + 1];
        for (int k = 0; k < numbered.Count; k++)
        {
            var m = numbered[k].Mesh;
            int start = pos.Count;
            triangles[k + 1] = triangles[k] + m.Primitives.Sum(p => p.Indices.Length) / 3;
            pos.AddRange(m.Positions.Select(V));
            nrm.AddRange(m.Normals?.Select(V) ?? Enumerable.Repeat(Vector3.Up, m.VertexCount));
            uv.AddRange(m.TexCoords.Count > 0 ? m.TexCoords[0].Select(t => new Vector2(t.X, t.Y)) : Enumerable.Repeat(Vector2.Zero, m.VertexCount));
            stage.AddRange(Enumerable.Repeat((float)k, m.VertexCount));
            foreach (var p in m.Primitives) idx.AddRange(p.Indices.Select(i => start + (int)i));
        }
        stages = numbered.Count;
        pick = new BuildingPickMesh { Positions = pos.ToArray(), Indices = idx.ToArray() };
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = nrm.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Custom0] = stage.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh { ResourceName = $"{name}:frame" };
        MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays, CustomFormat(Mesh.ArrayCustomFormat.RFloat));
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    /// <summary>
    /// A static mesh of every surface with a material (the military flags: two texture coordinate sets).
    /// </summary>
    static ArrayMesh? StaticMesh(SadkMesh m, Material? material)
    {
        if (m.VertexCount == 0) return null;
        var arrays = Arrays(m, skinned: false, frameStage: null);
        arrays[(int)Mesh.ArrayType.Custom0] = default;
        var mesh = new ArrayMesh { ResourceName = m.Name };
        foreach (var p in m.Primitives.Where(p => p.Indices.Length > 0 && p.Material is not null))
        {
            var a = (Godot.Collections.Array)arrays.Duplicate();
            a[(int)Mesh.ArrayType.Index] = p.Indices.Select(i => (int)i).ToArray();
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, a);
            if (material is not null) mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        return mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    /// <summary>
    /// A mesh's vertex arrays as the house shader reads them: positions, normals, the diffuse and light map coordinates
    /// (absent sets stay zero, as the original's cleared vertex buffer), <c>CUSTOM0</c> = the colour map coordinates (or
    /// a constant frame stage), and for a skinned mesh its first bone with weight 1.
    /// </summary>
    static Godot.Collections.Array Arrays(SadkMesh m, bool skinned, int? frameStage)
    {
        int n = m.VertexCount;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = m.Positions.Select(V).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = m.Normals?.Select(V).ToArray() ?? Enumerable.Repeat(Vector3.Up, n).ToArray();
        Vector2[] Set(int k) => m.TexCoords.Count > k ? m.TexCoords[k].Select(t => new Vector2(t.X, t.Y)).ToArray() : new Vector2[n];
        arrays[(int)Mesh.ArrayType.TexUV] = Set(0);
        arrays[(int)Mesh.ArrayType.TexUV2] = Set(1);
        if (frameStage is { } s) arrays[(int)Mesh.ArrayType.Custom0] = Enumerable.Repeat((float)s, n).ToArray();
        else arrays[(int)Mesh.ArrayType.Custom0] = Set(2).SelectMany(t => new[] { t.X, t.Y }).ToArray();
        if (skinned)
        {
            var bones = new int[n * 4];
            var weights = new float[n * 4];
            for (int v = 0; v < n; v++)
            {
                bones[4 * v] = m.Joints![4 * v];
                weights[4 * v] = 1;
            }
            arrays[(int)Mesh.ArrayType.Bones] = bones;
            arrays[(int)Mesh.ArrayType.Weights] = weights;
        }
        return arrays;
    }

    static Mesh.ArrayFormat CustomFormat(Mesh.ArrayCustomFormat f) =>
        (Mesh.ArrayFormat)((long)f << (int)Mesh.ArrayFormat.FormatCustom0Shift);

    Material? HouseMaterial(string shaderPath, Texture2D diffuse, Texture2D? light, float unitScale)
    {
        if (Shader(shaderPath) is not { } shader) return null;
        return Shared($"house|{shaderPath}|{diffuse.ResourcePath}|{diffuse.GetRid()}|{light?.GetRid()}|{unitScale}", () =>
        {
            var mat = new ShaderMaterial { Shader = shader };
            mat.SetShaderParameter("diffuse_tex", diffuse);
            if (light is not null) mat.SetShaderParameter("light_tex", light);
            mat.SetShaderParameter("has_light_map", light is not null);
            if (ColorMap is not null) mat.SetShaderParameter("color_map", ColorMap);
            mat.SetShaderParameter("has_color_map", ColorMap is not null);
            mat.SetShaderParameter("normal_scale", unitScale);
            return mat;
        });
    }

    Material? FrameMaterial(Texture2D tex, float unitScale)
    {
        if (Shader(looks.FrameShader) is not { } shader) return null;
        return Shared($"frame|{tex.GetRid()}|{unitScale}", () =>
        {
            var mat = new ShaderMaterial { Shader = shader };
            mat.SetShaderParameter("albedo_tex", tex);
            mat.SetShaderParameter("normal_scale", unitScale);
            return mat;
        });
    }

    Material Shared(string key, Func<Material> make)
    {
        if (!materials.TryGetValue(key, out var m)) materials[key] = m = make();
        return m;
    }

    Shader? Shader(string path)
    {
        if (path.Length == 0) return null;
        if (shaders.TryGetValue(path, out var s)) return s;
        try { s = rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException x) { Report($"{path}: {x.Message}"); s = null; }
        shaders[path] = s;
        return s;
    }

    /// <summary>
    /// The state clips of a slot as an animation library: each clip file's animation named like the type's skeleton,
    /// else its first (<c>CAnimatedObject::AddAnimation</c> S 0076b230), as position and rotation tracks on the
    /// skeleton's bones. Tracks of bones the skeleton lacks are left out (the original ignores them), and so are
    /// channels that stay at the bone's rest value, so the door and work clips of one building move disjoint bones
    /// and play together without blending (renderer.md §13).
    /// </summary>
    AnimationLibrary? Clips(string name, SadkSkeleton? skeleton, IEnumerable<BuildingClip> clips)
    {
        if (skeleton is null) return null;
        var lib = new AnimationLibrary();
        foreach (var clip in clips)
        {
            string key = clip.Name;
            if (LoadModel(clip.File, name) is not { } model) continue;
            var anim = model.Animations.FirstOrDefault(a => a.Name == skeleton.Name) ?? model.Animations.FirstOrDefault();
            if (anim is null) { Report($"{name}: {clip.File} holds no animation"); continue; }
            lib.AddAnimation(key, ToAnimation(anim, skeleton, BuildingNode.SkeletonName));
        }
        return lib.GetAnimationList().Count > 0 ? lib : null;
    }

    // the bones a library's clips move
    static IEnumerable<string> MovedBones(AnimationLibrary? lib)
    {
        if (lib is null) yield break;
        foreach (var name in lib.GetAnimationList())
        {
            var a = lib.GetAnimation(name);
            for (int t = 0; t < a.GetTrackCount(); t++) yield return a.TrackGetPath(t).GetConcatenatedSubNames();
        }
    }

    /// <summary>
    /// A clip as a Godot animation on a skeleton node: keys at <c>i · length / keyCount</c>, played once (the last key is
    /// held, as a clip played with <c>maxLoops</c> 1 holds it, animation-models.md §3.5), position linear and rotation
    /// spherical (§3.4).
    /// </summary>
    public static Animation ToAnimation(SadkAnimation a, SadkSkeleton skeleton, string skeletonPath)
    {
        var anim = new Animation { Length = a.Length > 0 ? a.Length : 1f, LoopMode = Animation.LoopModeEnum.None };
        double step = a.KeyCount > 0 ? anim.Length / a.KeyCount : 0;
        foreach (var t in a.Tracks)
        {
            int b = skeleton.FindBone(t.Bone);
            if (b < 0) continue;
            var rest = skeleton.Bones[b];
            var path = new NodePath($"{skeletonPath}:{t.Bone}");
            if (t.Translations is { } tr && tr.Any(p => System.Numerics.Vector3.DistanceSquared(p, rest.Translation) > 1e-8f))
            {
                int pt = anim.AddTrack(Animation.TrackType.Position3D);
                anim.TrackSetPath(pt, path);
                for (int i = 0; i < Math.Min(a.KeyCount, tr.Length); i++) anim.PositionTrackInsertKey(pt, i * step, V(tr[i]));
            }
            if (t.Rotations is { } rr && rr.Any(q => MathF.Abs(System.Numerics.Quaternion.Dot(q, rest.Rotation)) < 1 - 1e-6f))
            {
                int rt = anim.AddTrack(Animation.TrackType.Rotation3D);
                anim.TrackSetPath(rt, path);
                for (int i = 0; i < Math.Min(a.KeyCount, rr.Length); i++) anim.RotationTrackInsertKey(rt, i * step, Q(rr[i]));
            }
        }
        return anim;
    }

    /// <summary>
    /// A row-vector matrix (<c>v' = v · M</c>, the original's and <c>SadkModel</c>'s convention) as Godot's column-vector
    /// transform: its rows become the basis columns, its fourth row the origin.
    /// </summary>
    public static Transform3D ToGodot(System.Numerics.Matrix4x4 m) =>
        new(new Basis(new Vector3(m.M11, m.M12, m.M13), new Vector3(m.M21, m.M22, m.M23), new Vector3(m.M31, m.M32, m.M33)),
            new Vector3(m.M41, m.M42, m.M43));

    /// <summary>
    /// A quaternion as Godot's: the same rotation (a row-vector matrix of it is the column-vector matrix transposed).
    /// </summary>
    public static Quaternion Q(System.Numerics.Quaternion q)
    {
        var g = new Quaternion(q.X, q.Y, q.Z, q.W);
        return g.LengthSquared() > 0 ? g.Normalized() : Quaternion.Identity;
    }

    static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    static Aabb Bounds(System.Numerics.Vector3[] positions)
    {
        if (positions.Length == 0) return new Aabb();
        var min = positions[0];
        var max = positions[0];
        foreach (var p in positions)
        {
            min = System.Numerics.Vector3.Min(min, p);
            max = System.Numerics.Vector3.Max(max, p);
        }
        return new Aabb(V(min), V(max - min));
    }

    void Report(string line)
    {
        if (reported.Add(line)) Log.Add(line);
    }
}
