using System.Runtime.InteropServices;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Formats.Images;
using Sadk.Formats.Settings;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// A skeleton baked for the GPU (docs/remake/renderer.md §9): the CPU bake (<see cref="BakedSkeleton"/>) and its two
/// textures, the animation texture (RGBA32F, three texels per bone per frame) and the clip table (one texel per clip).
/// </summary>
public sealed class CharacterSkeleton
{
    public required string Path { get; init; }
    public required BakedSkeleton Baked { get; init; }
    public required ImageTexture Animation { get; init; }
    public required ImageTexture ClipTable { get; init; }

    /// <summary>
    /// The texture's size in bytes.
    /// </summary>
    public long Bytes => (long)Baked.Width * Baked.Height * 16;
}

/// <summary>
/// One look of characters (a visual's drawn part, renderer.md §9): the meshes of its levels of detail bound to one
/// skeleton, the materials on their surfaces, the model scale and the bounds that hold every pose. Characters of several
/// types share a look when they share meshes and textures (the Bavarian carrier, Garibald and the tree merchant), so they
/// share batches; what differs between them (palette, owner colour, clip) is instance data.
/// </summary>
public sealed class CharacterLook
{
    internal readonly List<Material> Materials = new();
    internal ArrayMesh[]? Refined;
    internal int[]? RefinedTriangles;

    public required string Key { get; init; }

    /// <summary>
    /// The render kind (from the shader map entry: <c>character.settler</c>, ...).
    /// </summary>
    public required string Kind { get; init; }

    public required CharacterSkeleton Skeleton { get; init; }

    /// <summary>
    /// The model scale of the descriptor (<c>&lt;Characters scale&gt;</c>, an animal's <c>scale</c>, ...): the converted
    /// meshes, skeletons and animations are at scale 1, and a skinned model scales uniformly, so the scale goes into the
    /// instance transform.
    /// </summary>
    public required float Scale { get; init; }

    /// <summary>
    /// The original's levels (<c>mesh</c>, <c>mesh1</c> ..; animation-models.md §3.14), bound to the skeleton.
    /// </summary>
    public required CharacterMeshData[] Levels { get; init; }

    /// <summary>
    /// Their rendering meshes, with the look's materials.
    /// </summary>
    public required ArrayMesh[] Meshes { get; init; }

    /// <summary>
    /// The eye distances at which the next level shows (<c>lod0Range</c> .. <c>lod2Range</c>), or null: the first level
    /// always.
    /// </summary>
    public float[]? LodRanges { get; init; }

    /// <summary>
    /// The bounds of every pose in model space, unscaled.
    /// </summary>
    public required Aabb Bounds { get; init; }

    /// <summary>
    /// Whether the look's shader takes a palette (settlers).
    /// </summary>
    public bool Palettes { get; init; }

    /// <summary>
    /// The levels drawn: the original's, or (refined) the original's first and in place of each further one Godot's
    /// level of the first with the nearest triangle count (<see cref="CharacterLibrary.Refine"/>).
    /// </summary>
    public ArrayMesh[] MeshesFor(bool refined) => refined && Refined is { } r ? r : Meshes;

    /// <summary>
    /// The triangles of each level drawn.
    /// </summary>
    public int[] TrianglesFor(bool refined) => refined && RefinedTriangles is { } r ? r : Levels.Select(l => l.Triangles).ToArray();
}

/// <summary>
/// What a character type resolves to (a visual descriptor, renderer.md §5): its look, its animation set and slot names,
/// the colour map of its palettes (settlers), and the bone goods hang on.
/// </summary>
public sealed class CharacterVisual
{
    public required string Family { get; init; }

    /// <summary>
    /// The family's class that made it (<see cref="CharacterFamilies"/>), set by <see cref="CharacterLibrary.Get"/>.
    /// </summary>
    public CharacterClass? Class { get; internal set; }
    public required string Type { get; init; }
    public required CharacterLook Look { get; init; }
    public required AnimationList Animations { get; init; }
    public required IReadOnlyList<string> Slots { get; init; }

    /// <summary>
    /// The colour map of the type's random palettes (<c>slotMap</c>), or null for a look without palettes.
    /// </summary>
    public string? SlotMap { get; init; }

    /// <summary>
    /// The attach bone (<c>link</c>), or null.
    /// </summary>
    public string? Link { get; init; }

    /// <summary>
    /// The clip index of an animation name in the look's skeleton, or -1.
    /// </summary>
    public int ClipOf(string name) =>
        Animations.Find(name) is { } a ? Look.Skeleton.Baked.ClipOf(a.File) : -1;
}

/// <summary>
/// The characters' resources of one render context (renderer.md §6, §9), made once and kept: the character documents,
/// each skeleton baked with every clip that plays on it, the looks (meshes bound to their skeleton, materials), the
/// settlers' colours and their palette atlas. Visuals are resolved per family through <see cref="CharacterFamilies"/>;
/// core.game registers the original's four (<see cref="RegisterOriginalFamilies"/>). A miss is logged once, and nothing is
/// drawn for it.
/// </summary>
public sealed class CharacterLibrary
{
    /// <summary>
    /// The settlers' palette generator: one per process, seeded once and advanced by every settler created since the
    /// start, as the original's function-local static (S 0088d7c8; animation-models.md §3.15 part 4).
    /// </summary>
    static readonly PaletteGenerator Generator = new();

    readonly Dictionary<(string, string), CharacterVisual?> visuals = new();
    readonly Dictionary<string, CharacterSkeleton?> skeletons = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, CharacterLook?> looks = new(StringComparer.Ordinal);
    readonly Dictionary<string, Shader?> shaders = new(StringComparer.Ordinal);
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    readonly ShaderMap shaderMap;
    SettlerColours? colours;
    bool coloursLoaded;

    public RenderContext Context { get; }

    /// <summary>
    /// The clips' global speed, <see cref="Sadk.Formats.Settings.GameSettings.AnimationSpeed"/> of the context
    /// (<c>g_AnimTimeScale</c> S 00884a6c).
    /// </summary>
    public float GlobalSpeed { get; }
    public CharacterSettings Settings { get; }

    /// <summary>
    /// The settlers' palettes.
    /// </summary>
    public PaletteAtlas Atlas { get; }

    /// <summary>
    /// The player colour table in the world, by colour index (<see cref="PlayerPalette"/>: <c>g_PlayerColors</c> as
    /// <c>scripts/menu.cfg</c> sets it, then core.game's colours).
    /// </summary>
    public float[][] PlayerColours { get; }

    /// <summary>
    /// Problems, each once.
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// The skeletons baked so far.
    /// </summary>
    public IEnumerable<CharacterSkeleton> Skeletons => skeletons.Values.OfType<CharacterSkeleton>();

    /// <summary>
    /// The looks made so far.
    /// </summary>
    public IEnumerable<CharacterLook> Looks => looks.Values.OfType<CharacterLook>();

    /// <summary>
    /// The library of a render context, made on first use.
    /// </summary>
    public static CharacterLibrary Of(RenderContext rc) => rc.Shared(() => new CharacterLibrary(rc));

    CharacterLibrary(RenderContext rc)
    {
        Context = rc;
        Settings = CharacterSettings.Load(rc.Document);
        GlobalSpeed = rc.GameSettings().AnimationSpeed;
        foreach (var m in Settings.Missing) Report($"{m}: missing");
        foreach (var p in Settings.Problems) Report(p);
        shaderMap = ShaderMap.Of(rc);
        Atlas = new PaletteAtlas();
        if (rc.Vfs.Find("game/scripts/menu.cfg") is null) Report("game/scripts/menu.cfg: missing; the player colours keep the program image's values");
        PlayerColours = PlayerPalette.Of(rc).World.Select(c => new[] { c.R, c.G, c.B }).ToArray();
    }

    /// <summary>
    /// The visual of a family's type, or null (reported once).
    /// </summary>
    public CharacterVisual? Get(string family, string type)
    {
        if (visuals.TryGetValue((family, type), out var v)) return v;
        if (CharacterFamilies.ClassOf(family) is not { } cls) { Report($"character family {family}: no class registered (core.game.characterFamilies): not drawn"); v = null; }
        else if ((v = cls.Resolve(this, type)) is not null) v.Class = cls;
        visuals[(family, type)] = v;
        return v;
    }

    /// <summary>
    /// The settlers' colours (<c>color_slots.xml</c>), loaded on first use; null when the documents are missing.
    /// </summary>
    public SettlerColours? Colours
    {
        get
        {
            if (coloursLoaded) return colours;
            coloursLoaded = true;
            var config = Context.Document("game/character/settler_config.xml");
            var slots = Context.Document("game/character/color_slots.xml");
            if (config is null || slots is null) { Report("settler colours: settler_config.xml or color_slots.xml missing: no palettes"); return null; }
            colours = SettlerColours.Load(config, slots, RampTable);
            foreach (var l in colours.Log) Report(l);
            return colours;
        }
    }

    /// <summary>
    /// A new random palette of a colour map (256 ARGB colours, row = slot, column = shade), drawn by the process's
    /// generator; null without colours.
    /// </summary>
    public uint[]? NewPalette(string slotMap) => Colours is { } c ? Generator.Build(c, slotMap) : null;

    /// <summary>
    /// <see cref="NewPalette(string)"/> into <paramref name="palette"/> (256 colours), which the caller keeps for every
    /// settler it adds; false without colours.
    /// </summary>
    public bool NewPalette(string slotMap, uint[] palette)
    {
        if (Colours is not { } c) return false;
        Generator.Build(c, slotMap, palette);
        return true;
    }

    // a ramp table through the file system: the converted picture's pixels as ARGB, row 0 the top row
    TgaImage? RampTable(string reference, List<string> log)
    {
        // three ramps name "data\character\..." without the [data] prefix; Find reads them below [data] (OriginalReference)
        if (Context.Find(reference, AssetKinds.Texture) is null) { log.Add($"ramp table {reference}: not found"); return null; }
        if (Context.Texture(reference) is not Texture2D t || t.GetImage() is not { } img) { log.Add($"ramp table {reference}: does not load"); return null; }
        img = (Image)img.Duplicate();
        if (img.IsCompressed()) img.Decompress();
        img.Convert(Image.Format.Rgba8);
        var bytes = img.GetData();
        int w = img.GetWidth(), h = img.GetHeight();
        var argb = new uint[w * h];
        for (int i = 0; i < argb.Length; i++)
            argb[i] = (uint)bytes[i * 4 + 3] << 24 | (uint)bytes[i * 4] << 16 | (uint)bytes[i * 4 + 1] << 8 | bytes[i * 4 + 2];
        return new TgaImage { Width = w, Height = h, Argb = argb };
    }

    /// <summary>
    /// A skeleton baked with clips, once per skeleton file: <paramref name="clipFiles"/> are every animation file that plays
    /// on it (all families' lists that name this skeleton; a later call for the same skeleton gets the first bake). Null when
    /// the file or its skeleton is missing.
    /// </summary>
    public CharacterSkeleton? Skeleton(string reference, IEnumerable<string> clipFiles)
    {
        if (skeletons.TryGetValue(reference, out var known)) return known;
        CharacterSkeleton? result = null;
        if (LoadModel(reference) is { } model)
        {
            if (model.Data.Skeletons.Count != 1)
                Report($"{reference}: {model.Data.Skeletons.Count} skeletons (the original takes a file with exactly one, S 0076b4a0)");
            else
            {
                var baked = new BakedSkeleton(model.Data.Skeletons[0]);
                foreach (var file in clipFiles)
                {
                    if (LoadModel(file) is not { } anim) continue;
                    baked.Add(file, anim.Data.Animations);
                }
                foreach (var l in baked.Log) Report($"{reference}: {l}");
                var data = baked.TextureData();
                var image = Image.CreateFromData(baked.Width, baked.Height, false, Image.Format.Rgbaf, MemoryMarshal.AsBytes(data.AsSpan()).ToArray());
                var clips = baked.ClipTableData();
                var table = Image.CreateFromData(Math.Max(1, baked.Clips.Count), 1, false, Image.Format.Rgbaf, MemoryMarshal.AsBytes(clips.AsSpan()).ToArray());
                result = new CharacterSkeleton
                {
                    Path = reference, Baked = baked, Animation = ImageTexture.CreateFromImage(image), ClipTable = ImageTexture.CreateFromImage(table),
                };
            }
        }
        skeletons[reference] = result;
        return result;
    }

    /// <summary>
    /// A look, once per key: the meshes (one per level) bound to the skeleton, one material per surface made by
    /// <paramref name="material"/> (handed the shader of the shader map entry <paramref name="fx"/>, the surface's diffuse
    /// texture reference and the surface's index, the original's subset index), and the bounds of every pose.
    /// <paramref name="merge"/> draws every material of a mesh as one surface. Null when no level can be drawn.
    /// </summary>
    public CharacterLook? Look(string key, CharacterSkeleton skeleton, IReadOnlyList<string> meshes, float scale, string fx,
        ObjectPass pass, bool merge, float[]? lodRanges, bool palettes, Func<Shader, string?, int, ShaderMaterial?> material)
    {
        if (looks.TryGetValue(key, out var known)) return known;
        CharacterLook? look = null;
        var entry = shaderMap.Find(fx, null);
        Shader? shader = entry?.ShaderFor(pass) is { } sp ? LoadShader(sp) : null;
        if (entry is null) Report($"{key}: shader {fx} is not in shaders/fx-map.xml: not drawn");
        else if (shader is null) Report($"{key}: shader map entry {fx} has no {pass} shader: not drawn");
        else
        {
            var levels = new List<CharacterMeshData>();
            foreach (var m in meshes)
            {
                if (LoadModel(m) is not { } model) break;
                // settler meshes use the first mesh of their file (S 00694480), as the others' loaders do (§3.2)
                var first = model.Data.Meshes.FirstOrDefault(x => x.VertexCount > 0);
                if (first is null) { Report($"{m}: no mesh"); break; }
                var bound = CharacterMeshData.Bind(first, skeleton.Baked, merge);
                if (bound.Unbound.Count > 0) Report($"{m}: bones the skeleton lacks, drawn on the root: {string.Join(", ", bound.Unbound.Take(6))}");
                levels.Add(bound);
            }
            var cache = new Dictionary<(string, int), ShaderMaterial?>();
            ShaderMaterial? Material(string? texture, int surface)
            {
                if (cache.TryGetValue((texture ?? "", surface), out var made)) return made;
                made = material(shader, texture, surface);
                if (made is not null)
                {
                    made.SetShaderParameter("anim_tex", skeleton.Animation);
                    made.SetShaderParameter("clip_tex", skeleton.ClipTable);
                    made.SetShaderParameter("anim_bones", skeleton.Baked.BoneCount);
                    made.SetShaderParameter("anim_frames_per_row", skeleton.Baked.FramesPerRow);
                }
                cache[(texture ?? "", surface)] = made;
                return made;
            }
            var arrayMeshes = levels.Select(l => Build(l, Material)).ToList();
            int drawn = arrayMeshes.TakeWhile(a => a is not null).Count();
            if (drawn == 0) Report($"{key}: nothing of {string.Join(", ", meshes)} can be drawn");
            else
            {
                var (bmin, bmax) = skeleton.Baked.BoneBounds;
                float reach = levels.Take(drawn).Max(l => l.Reach(skeleton.Baked.Skeleton));
                var min = new Vector3(bmin.X, bmin.Y, bmin.Z) - Vector3.One * reach;
                var max = new Vector3(bmax.X, bmax.Y, bmax.Z) + Vector3.One * reach;
                look = new CharacterLook
                {
                    Key = key, Kind = entry!.Kind, Skeleton = skeleton, Scale = scale, Levels = levels.Take(drawn).ToArray(),
                    Meshes = arrayMeshes.Take(drawn).Select(a => a!).ToArray(), LodRanges = lodRanges, Bounds = new Aabb(min, max - min),
                    Palettes = palettes,
                };
                look.Materials.AddRange(cache.Values.OfType<ShaderMaterial>());
            }
        }
        looks[key] = look;
        return look;
    }

    /// <summary>
    /// Makes the refined levels of a look (renderer.md §9): Godot's levels of the first level
    /// (<c>ImporterMesh.GenerateLods</c>, which index the first level's own vertices, so the skin and the animation texture
    /// serve them unchanged), and in place of each further original level the one with the nearest triangle count. Once per
    /// look; a look with one level keeps it.
    /// </summary>
    public void Refine(CharacterLook look)
    {
        if (look.Refined is not null) return;
        var first = look.Levels[0];
        if (look.Levels.Length == 1)
        {
            look.Refined = look.Meshes;
            look.RefinedTriangles = new[] { first.Triangles };
            return;
        }
        // Godot's simplifier on the first level, with bones and weights for its regularised mode of skinned meshes
        var source = new ArrayMesh();
        foreach (var s in first.Surfaces)
        {
            var arrays = StandardArrays(first);
            arrays[(int)Mesh.ArrayType.Index] = s.Indices;
            MeshSurfaces.Add(source, Mesh.PrimitiveType.Triangles, arrays);
        }
        var im = ImporterMesh.FromMesh(source);
        // Godot's import default for the normal merge angle (60°); the split angle has no effect in 4.7 (godot-capabilities.md §11)
        im.GenerateLods(60, 0, new Godot.Collections.Array());
        int deepest = Enumerable.Range(0, im.GetSurfaceCount()).Select(im.GetSurfaceLodCount).DefaultIfEmpty(0).Max();
        var candidates = new List<(int Triangles, CharacterMeshData Data)>();
        for (int lod = 0; lod < deepest; lod++)
        {
            var surfaces = new List<CharacterSurface>();
            for (int s = 0; s < im.GetSurfaceCount(); s++)
            {
                int count = im.GetSurfaceLodCount(s);
                var indices = count > 0 ? im.GetSurfaceLodIndices(s, Math.Min(lod, count - 1)) : first.Surfaces[s].Indices;
                surfaces.Add(new CharacterSurface(indices, first.Surfaces[s].Texture));
            }
            var data = first.WithSurfaces(surfaces, $"{first.Name} (Godot level {lod + 1})");
            candidates.Add((data.Triangles, data));
        }
        var meshes = new List<ArrayMesh> { look.Meshes[0] };
        var triangles = new List<int> { first.Triangles };
        var materials = Enumerable.Range(0, look.Meshes[0].GetSurfaceCount()).Select(s => look.Meshes[0].SurfaceGetMaterial(s)).ToArray();
        for (int i = 1; i < look.Levels.Length; i++)
        {
            if (candidates.Count == 0) { meshes.Add(look.Meshes[i]); triangles.Add(look.Levels[i].Triangles); continue; }
            int want = look.Levels[i].Triangles;
            var best = candidates.MinBy(c => Math.Abs(c.Triangles - want));
            meshes.Add(Build(best.Data, (_, s) => materials[Math.Min(s, materials.Length - 1)] as ShaderMaterial)!);
            triangles.Add(best.Triangles);
        }
        look.Refined = meshes.ToArray();
        look.RefinedTriangles = triangles.ToArray();
    }

    // Godot's standard arrays of a mesh (for the simplifier)
    static Godot.Collections.Array StandardArrays(CharacterMeshData m)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(m.Positions).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(m.Normals).ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = MemoryMarshal.Cast<System.Numerics.Vector2, Vector2>(m.Uv).ToArray();
        arrays[(int)Mesh.ArrayType.Bones] = m.Bones.Select(b => (int)b).ToArray();
        arrays[(int)Mesh.ArrayType.Weights] = m.Weights;
        return arrays;
    }

    /// <summary>
    /// The rendering mesh of a level: one surface per drawn part, vertex arrays as converted, <c>CUSTOM0</c> the skeleton
    /// bone indices and <c>CUSTOM1</c> the weights, both RGBA float (an RGBA8 channel next to a float one came out with the
    /// float channel's later components wrong on the Compatibility renderer, Godot 4.7.2), each surface with its material.
    /// Null when no surface gets a material.
    /// </summary>
    static ArrayMesh? Build(CharacterMeshData m, Func<string?, int, ShaderMaterial?> material)
    {
        var mesh = new ArrayMesh { ResourceName = m.Name };
        var flags = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift)
                    | (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift);
        var bones = m.Bones.Select(b => (float)b).ToArray();
        for (int i = 0; i < m.Surfaces.Count; i++)
        {
            var s = m.Surfaces[i];
            if (material(s.Texture, i) is not { } mat) continue;
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(m.Positions).ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(m.Normals).ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = MemoryMarshal.Cast<System.Numerics.Vector2, Vector2>(m.Uv).ToArray();
            arrays[(int)Mesh.ArrayType.Custom0] = bones;
            arrays[(int)Mesh.ArrayType.Custom1] = m.Weights;
            arrays[(int)Mesh.ArrayType.Index] = s.Indices;
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays, flags);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, mat);
        }
        return mesh.GetSurfaceCount() > 0 ? mesh : null;
    }

    /// <summary>
    /// A model by an original reference, through the asset cache; null (reported once) when missing or broken.
    /// </summary>
    public ModelAsset? LoadModel(string reference)
    {
        if (Context.Find(reference, AssetKinds.Model) is not { } entry) { Report($"{reference}: not found"); return null; }
        try
        {
            if (Context.Assets.Load<object>(entry.Path, AssetKinds.Model) is ModelAsset m) return m;
            Report($"{reference}: not a model");
        }
        catch (AssetLoadException x) { Report($"{reference}: {x.Message}"); }
        return null;
    }

    /// <summary>
    /// A shader of core.game's assets by its path, once; null (reported once) when it does not load (the ship frames').
    /// </summary>
    public Shader? LoadShaderFile(string path) => LoadShader(path);

    Shader? LoadShader(string path)
    {
        if (shaders.TryGetValue(path, out var s)) return s;
        try { s = Context.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException x) { Report($"{path}: {x.Message}"); s = null; }
        shaders[path] = s;
        return s;
    }

    /// <summary>
    /// Adds a line to the log, once.
    /// </summary>
    public void Report(string line)
    {
        if (reported.Add(line)) Log.Add(line);
    }

    // ── the original's families ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Registers the four families of the original's documents (core.game's client entry point does, when it loads). The <c>.fx</c> names are the original's per family (the character
    /// manager's <c>skin_color_mesh.fx</c>, S 006947d0; the donkey's, animals' and ships' effects, animation-models.md §3.15)
    /// and reach the remake's shaders through <c>shaders/fx-map.xml</c>.
    /// </summary>
    public static void RegisterOriginalFamilies(Sadk.Engine.Mods.Registrar to)
    {
        to.Register(CharacterFamilies.Registry, CharacterFamily.Settler, new CoreGameSettlerClass(), 100);
        to.Register(CharacterFamilies.Registry, CharacterFamily.Ox, new CoreGameOxClass(), 200);
        to.Register(CharacterFamilies.Registry, CharacterFamily.Animal, new CoreGameAnimalClass(), 300);
        to.Register(CharacterFamilies.Registry, CharacterFamily.Ship, new CoreGameShipClass(), 400);
    }

    internal CharacterVisual? ResolveSettler(string type)
    {
        // a name without a <Character> draws with definition 0, the first one stored (CCharacterMgr::CreateCharacter
        // S 00695490: FindCharacterDefIndex S 00692c60 gives -1, read as 0; animation-models.md §6.1): the Scots' and the
        // Egyptians' NPC professions, which settler_config.xml lists only for the Bavarians
        var def = Settings.Settler(type);
        if (def is null && Settings.Settlers.Count > 0)
        {
            def = Settings.Settlers[0];
            Report($"settler {type}: no <Character> of that name in settler_config.xml: drawn as definition 0 ({def.Name}), as the original");
        }
        if (def is null) { Report($"settler {type}: no <Character> in settler_config.xml: not drawn"); return null; }
        if (def.Model < 0 || def.Model >= Settings.Models.Count) { Report($"settler {type}: model {def.Model} is not in <Models>: not drawn"); return null; }
        if (Settings.Scale is not { } scale) { Report($"settler {type}: no <Characters scale>: not drawn"); return null; }
        var skeletonRef = Settings.Models[def.Model];
        if (Skeleton(skeletonRef, Settings.SettlerAnimations.Files) is not { } skeleton) return null;
        var atlas = Atlas;
        var look = Look($"settler|{string.Join("|", def.Meshes)}|{def.Color}", skeleton, def.Meshes, scale, "skin_color_mesh.fx", ObjectPass.Opaque,
            merge: true, Settings.LodRanges, palettes: true, (shader, _, _) =>
            {
                if (Context.Texture(def.Color) is not { } index) { Report($"settler {type}: colour-index texture {def.Color} missing: not drawn"); return null; }
                var m = new ShaderMaterial { Shader = shader };
                m.SetShaderParameter("index_tex", index);
                m.SetShaderParameter("palette_tex", atlas.Texture);
                return m;
            });
        return look is null ? null : new CharacterVisual
        {
            Family = CharacterFamily.Settler, Type = type, Look = look, Animations = Settings.SettlerAnimations,
            Slots = CharacterSettings.SettlerSlots, SlotMap = def.SlotMap, Link = def.Link,
        };
    }

    internal CharacterVisual? ResolveOx()
    {
        if (Settings.Donkey is not { } d) { Report("ox: no <Donkey> in settler_config.xml: not drawn"); return null; }
        if (d.Model is null || d.Meshes.Count == 0) { Report("ox: <Donkey> without model or mesh: not drawn"); return null; }
        if (Skeleton(d.Model, d.Animations.Files) is not { } skeleton) return null;
        var look = Look($"ox|{string.Join("|", d.Meshes)}", skeleton, d.Meshes, d.Scale, "donkey.fx", ObjectPass.Cutout, merge: false,
            Settings.LodRanges, palettes: false, Textured("ox"));
        return look is null ? null : new CharacterVisual
        {
            Family = CharacterFamily.Ox, Type = "", Look = look, Animations = d.Animations, Slots = CharacterSettings.SettlerSlots,
            Link = d.Link.Length > 0 ? d.Link : null,
        };
    }

    internal CharacterVisual? ResolveAnimal(string type)
    {
        if (Settings.Animals.Find(a => a.Name == type) is not { } a) { Report($"animal {type}: not in animals.xml: not drawn"); return null; }
        if (a.Model is null || a.Mesh is null) { Report($"animal {type}: no model or mesh: not drawn"); return null; }
        if (Skeleton(a.Model, AllAnimalClips(a.Model)) is not { } skeleton) return null;
        // the original's animals have one mesh and no levels of detail (AnimalMgr, animation-models.md §3.18)
        var look = Look($"animal|{a.Mesh}|{a.Scale}", skeleton, new[] { a.Mesh }, a.Scale, "animals.fx", ObjectPass.Cutout, merge: false,
            null, palettes: false, Textured($"animal {type}"));
        return look is null ? null : new CharacterVisual
        {
            Family = CharacterFamily.Animal, Type = type, Look = look, Animations = a.Animations, Slots = CharacterSettings.AnimalSlots,
        };
    }

    // every clip of every animal type on one skeleton file (bear and polar bear share their animations)
    IEnumerable<string> AllAnimalClips(string model) =>
        Settings.Animals.Where(x => string.Equals(x.Model, model, StringComparison.OrdinalIgnoreCase)).SelectMany(x => x.Animations.Files)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    internal CharacterVisual? ResolveShip(string tribe)
    {
        if (Settings.Ships.Find(s => s.Tribe == tribe) is not { } s) { Report($"ship {tribe}: no <Ship tribe> in ships.xml: not drawn"); return null; }
        if (s.Model is null || s.Mesh is null) { Report($"ship {tribe}: no model or mesh: not drawn"); return null; }
        var list = new AnimationList();
        // the ship's states (Ship::Update S 006a54c0): 0 idle, 1 move, 2 sink, by their attribute names
        foreach (var (name, file) in new[] { ("idle", s.Idle), ("move", s.Move), ("sink", s.Sink) })
            if (file is not null) list.Add(new CharacterAnimation(name, file, 0, Array.Empty<AnimationEvent>()));
        var set = list;
        if (Skeleton(s.Model, set.Files) is not { } skeleton) return null;
        // PLAYER_COLOR_WEIGHT is the index of the subset drawn (S2CG::Ship::OnMaterialChange S 006a49b0, called with it by
        // SkinnedMeshRenderer::RenderInstances S 0076e8a0): the hull (0) without, the sail (1) with the owner's colour
        var textured = Textured($"ship {tribe}");
        var look = Look($"ship|{s.Mesh}|{s.Scale}", skeleton, new[] { s.Mesh }, s.Scale, "ships.fx", ObjectPass.Cutout, merge: false,
            null, palettes: false, (shader, texture, surface) =>
            {
                var m = textured(shader, texture, surface);
                m?.SetShaderParameter("player_color_weight", (float)surface);
                return m;
            });
        if (look is null) return null;
        // the unfinished ship's clip plane runs over the hull mesh's box (S2CG::Ship::BeginRender S 006a4ae0, the descriptor's
        // AABB of the mesh as loaded, ShipMgr::LoadFromXml S 00698cb0): its bottom and height in model space
        var (min, max) = look.Levels[0].Bounds;
        foreach (var m in look.Materials.OfType<ShaderMaterial>())
        {
            m.SetShaderParameter("hull_bottom", min.Y);
            m.SetShaderParameter("hull_height", max.Y - min.Y);
        }
        return new CharacterVisual
        {
            Family = CharacterFamily.Ship, Type = tribe, Look = look, Animations = set, Slots = new[] { "idle", "move", "sink" },
        };
    }

    // a material per surface with its diffuse texture (animals, the ox, ships)
    Func<Shader, string?, int, ShaderMaterial?> Textured(string what) => (shader, texture, _) =>
    {
        if (texture is null) { Report($"{what}: a material without a diffuse texture: not drawn"); return null; }
        if (Context.Texture(texture) is not { } tex) { Report($"{what}: texture {texture} missing: not drawn"); return null; }
        var m = new ShaderMaterial { Shader = shader };
        m.SetShaderParameter("albedo_tex", tex);
        return m;
    };
}
