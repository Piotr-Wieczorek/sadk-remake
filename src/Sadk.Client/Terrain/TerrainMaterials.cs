using Godot;
using Sadk.Engine.Assets;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The terrain's materials by map pattern id (renderer.md §10): per drawn pattern a solid material and, when it has a
/// transition mask, a blend one, made on the main thread from its type's entry (<see cref="TerrainTypes"/>) with the
/// pattern's values as uniforms (<c>diffuse_tex</c>, <c>normal_tex</c>, <c>has_normal</c>, <c>tex_scale</c>,
/// <c>nrm_scale</c>, <c>spec</c>, <c>mask_tex</c> on the blend pass, and the environment cube map where the type asks for it).
/// The workers that make the meshes read a copy (<see cref="ForWorkers"/>), replaced whole when a pattern new to the map adds
/// materials. A new reflection mode swaps the shaders of the types that have variants for it.
/// </summary>
internal sealed class TerrainMaterials
{
    readonly RenderContext rc;
    readonly MapData map;
    readonly TerrainTypes types;
    readonly Action<string> note;
    readonly Dictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> materials = new();
    // every material with its type and pass, so a change of the reflection mode swaps their shaders at once
    readonly List<(ShaderMaterial Material, TerrainType Type, string Pass)> shaded = new();
    volatile Dictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> forWorkers = new();
    ReflectionMode reflections;

    /// <param name="rc">the render context the textures and shaders load through</param>
    /// <param name="map">the shown map (its environment cube map and transition masks)</param>
    /// <param name="types">the pattern types' entries</param>
    /// <param name="reflections">the reflection mode the shaders are chosen for</param>
    /// <param name="note">receives each problem</param>
    public TerrainMaterials(RenderContext rc, MapData map, TerrainTypes types, ReflectionMode reflections, Action<string> note)
    {
        this.rc = rc;
        this.map = map;
        this.types = types;
        this.reflections = reflections;
        this.note = note;
    }

    /// <summary>
    /// The materials as the workers read them.
    /// </summary>
    public IReadOnlyDictionary<int, (ShaderMaterial Solid, ShaderMaterial? Blend)> ForWorkers => forWorkers;

    /// <summary>
    /// The materials of every drawn pattern of <paramref name="used"/> that has none yet, the blend layers ordered again and
    /// the workers' copy replaced; false when none was new.
    /// </summary>
    public bool Add(IReadOnlyDictionary<int, TerrainRecord> records, IEnumerable<int> used)
    {
        bool added = false;
        foreach (int id in used)
            if (records[id].Pattern is not null && !materials.ContainsKey(id))
            {
                Make(records[id], id);
                added = true;
            }
        if (!added) return false;
        OrderBlendLayers(records);
        forWorkers = new(materials);
        return true;
    }

    /// <summary>
    /// A new reflection mode swaps the shaders of the patterns whose types have variants for it (types.xml).
    /// </summary>
    public void SetReflections(ReflectionMode mode)
    {
        if (mode == reflections) return;
        reflections = mode;
        foreach (var (mat, type, pass) in shaded)
            if (ShaderOf(type, pass) is { } shader && mat.Shader != shader) mat.Shader = shader;
    }

    /// <summary>
    /// The blend layers' render priorities in record order (<c>RenderTransitionLayers</c> S 006bbeb0 draws the records in
    /// index order, rendering.md §3.3): the records the map uses, numbered in their order, so the priorities stay as dense as
    /// the map's patterns however many pattern properties there are; the offset centres Godot's priority range, the top stays
    /// below the build overlay and the particles (<see cref="DrawOrder"/>).
    /// </summary>
    void OrderBlendLayers(IReadOnlyDictionary<int, TerrainRecord> records)
    {
        int i = 0;
        foreach (var (id, mm) in materials.OrderBy(kv => records[kv.Key].Order))
        {
            if (mm.Blend is { } blend) blend.RenderPriority = Math.Clamp(i - 64, -128, DrawOrder.MapMax);
            i++;
        }
    }

    // a pattern's two materials; the blend one is null when the pattern has no transition mask, and its blend patches are
    // left out
    void Make(TerrainRecord r, int mapPatternId)
    {
        var def = r.Pattern!;
        var tex = r.TextureSource ?? def;
        var type = types.Get(def.Type)!;
        var diffuse = rc.Texture(tex.Texture);
        var normal = rc.Texture(tex.Normal);
        Cubemap? cube = null;
        if (type.EnvironmentCube)
        {
            cube = rc.Cubemap(map.Settings.EnvironmentCube);
            if (cube is null) note($"type {type.Name}: no environment cube map (graphics.xml <Enviroment><Cubemap>): drawn without it");
        }
        ShaderMaterial Pass(string pass)
        {
            var mat = new ShaderMaterial { Shader = ShaderOf(type, pass) };
            shaded.Add((mat, type, pass));
            mat.SetShaderParameter("diffuse_tex", OrNil(diffuse));
            mat.SetShaderParameter("normal_tex", OrNil(normal));
            mat.SetShaderParameter("has_normal", normal is not null);
            mat.SetShaderParameter("tex_scale", new Vector2(def.TexScale[0], def.TexScale[1]));
            mat.SetShaderParameter("nrm_scale", new Vector2(def.NrmScale[0], def.NrmScale[1]));
            mat.SetShaderParameter("spec", new Vector2(def.SpecularIntensity, def.SpecularPower));
            if (type.EnvironmentCube)
            {
                mat.SetShaderParameter("env_cube", OrNil(cube));
                mat.SetShaderParameter("has_env_cube", cube is not null);
            }
            return mat;
        }
        var solid = Pass("solid");
        // a solid pass whose shader reads the screen (a screen-space reflection) is drawn in Godot's transparent pass;
        // the lowest priority keeps it before every blend layer there, as the original draws the solid patches first
        solid.RenderPriority = (int)Material.RenderPriorityMin;
        var transitions = map.Settings.Transitions;
        var mask = def.Transition >= 0 && def.Transition < transitions.Count ? rc.Texture(transitions[def.Transition]) : null;
        ShaderMaterial? blend = null;
        if (mask is null) note($"pattern {def.Name}: no transition mask (index {def.Transition}): its blend patches are not drawn");
        else
        {
            blend = Pass("blend");
            blend.SetShaderParameter("mask_tex", mask);
        }
        materials[mapPatternId] = (solid, blend);
    }

    // the shader of a type's pass in the current reflection mode; a reflecting type without a variant for the mode is
    // reported and drawn with its own shader, without reflection
    Shader? ShaderOf(TerrainType type, string pass)
    {
        var path = type.ShaderFor(pass, reflections, out bool fellBack);
        if (fellBack && type.Mirror) note($"type {type.Name}: no {reflections} variant in {TerrainTypes.Path}: drawn without reflection");
        if (path is null) return null;
        try { return rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            note($"{path}: {e.Message}");
            return null;
        }
    }

    static Variant OrNil(GodotObject? o) => o is null ? default : Variant.From(o);
}
