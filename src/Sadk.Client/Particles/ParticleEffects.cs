using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Effects;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One effect ready to start: its definition, its name as the folder spells it, the setup at full detail and what every
/// emitter of it shares (the draw pass's quad with its material). The process material is each emitter's own (its start
/// time).
/// </summary>
public sealed class ParticleEffect
{
    public required string Name { get; init; }
    public required PfxFile Definition { get; init; }
    public required EmitterSetup Setup { get; init; }

    /// <summary>
    /// The quad every particle is drawn with, carrying the pass's material (shared by the effect's emitters).
    /// </summary>
    public required QuadMesh Quad { get; init; }
}

/// <summary>
/// The effects of the loaded mod set (<c>EffectScriptMgr</c>, sadk-resurrected docs/sim/particles.md §3.2): the name table
/// of every effect file in the folder <c>visuals/particles.xml</c> names (<c>ScanEffectNames</c> S 00686af0: by base name,
/// looked up without regard to case, <c>FindEffectIndex</c> S 00685f00), each loaded once through the asset cache
/// (<c>.pfx.json</c> from the conversion or a mod's <c>.pfx</c>), and the draw material of its pass. The original loads the
/// file again for every start; the parsed definition is shared here, which changes nothing. A name that is missing or
/// does not load is reported once and starts nothing.
/// </summary>
public sealed class ParticleEffects
{
    readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ParticleEffect?> loaded = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Shader?> shaders = new(StringComparer.Ordinal);
    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    readonly RenderContext rc;
    readonly Texture2D? atlas, sphereNormal;

    public ParticleLooks Looks { get; }

    /// <summary>
    /// The effect movies (<see cref="EffectMovies.File"/>).
    /// </summary>
    public EffectMovies Movies { get; }

    /// <summary>
    /// What could not be loaded, each once.
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// The effect names the folder holds.
    /// </summary>
    public IEnumerable<string> Names => files.Keys.Order(StringComparer.OrdinalIgnoreCase);

    public ParticleEffects(RenderContext rc)
    {
        this.rc = rc;
        Looks = ParticleLooks.Parse(rc.Document("visuals/particles.xml"));
        Log.AddRange(Looks.Problems);
        Movies = EffectMovies.Parse(rc.Document(EffectMovies.File));
        var folder = LogicalPath.Key(Looks.EffectFolder);
        if (folder.Length > 0)
            foreach (var e in rc.Vfs.Enumerate(AssetKinds.Effect))
                if (LogicalPath.Key(LogicalPath.Directory(e.Path)) == folder)
                    files.TryAdd(LogicalPath.FileName(LogicalPath.WithoutExtension(e.Path)), e.Path);
        if (files.Count == 0) Report($"no effect file in {Looks.EffectFolder}: no particle effect is drawn");
        atlas = rc.Texture(Looks.Atlas);
        sphereNormal = string.IsNullOrEmpty(Looks.SphereNormal) ? null : rc.Texture(Looks.SphereNormal);
    }

    /// <summary>
    /// The process shader, or null (reported).
    /// </summary>
    public Shader? ProcessShader => Shader(Looks.ProcessShader);

    /// <summary>
    /// An effect by name, or null (reported once) when the folder has no such file or it does not load.
    /// </summary>
    public ParticleEffect? Get(string name)
    {
        if (loaded.TryGetValue(name, out var fx)) return fx;
        loaded[name] = fx = Load(name);
        return fx;
    }

    ParticleEffect? Load(string name)
    {
        if (!files.TryGetValue(name, out var path)) { Report($"effect {name}: no such file in {Looks.EffectFolder}"); return null; }
        PfxFile def;
        try { def = rc.Assets.Load<PfxFile>(path, AssetKinds.Effect); }
        catch (AssetLoadException e) { Report($"effect {name}: {e.Message}"); return null; }
        var setup = EmitterSetup.For(def);
        if (setup.Pool == 0) { Report($"effect {name}: no particles"); return null; }
        if (atlas is null) { Report($"effect {name}: the atlas {Looks.Atlas} is missing"); return null; }
        if (Looks.PassShader(setup.Pass) is not { } shaderPath || Shader(shaderPath) is not { } shader)
        {
            Report($"effect {name}: pass {setup.Pass} has no shader in visuals/particles.xml");
            return null;
        }
        // the particles come after the whole map and the build overlay (RenderPostFxAndOverlay S 00680a00, DrawOrder)
        var m = new ShaderMaterial { Shader = shader, ResourceName = name, RenderPriority = DrawOrder.Particles };
        m.SetShaderParameter("atlas", atlas);
        m.SetShaderParameter("atlas_raw", atlas);
        m.SetShaderParameter("sphere_normal", sphereNormal ?? atlas);
        m.SetShaderParameter("tex_min", new Vector2(def.TexMin.X, def.TexMin.Y));
        m.SetShaderParameter("tex_max", new Vector2(def.TexMax.X, def.TexMax.Y));
        m.SetShaderParameter("num_frames", Math.Max(1, def.NumFrames));
        m.SetShaderParameter("animated", setup.Animated);
        m.SetShaderParameter("billboard", setup.Billboard);
        m.SetShaderParameter("half_texel", setup.HalfTexel);
        // the volume pass's box (VOLUME_MIN, VOLUME_EX, RenderAll S 004dfdc0): the setup's, its bottom above the emitter's
        // height, which the process shader hands each particle (pass_volume.gdshader)
        m.SetShaderParameter("volume_bounds_min_y", setup.BoundsMin.Y);
        m.SetShaderParameter("volume_ex_y", MathF.Max(setup.BoundsMax.Y - setup.BoundsMin.Y, 0.001f));
        var quad = new QuadMesh { Size = Vector2.One, Material = m };
        string spelled = LogicalPath.FileName(LogicalPath.WithoutExtension(path));
        return new ParticleEffect { Name = spelled, Definition = def, Setup = setup, Quad = quad };
    }

    Shader? Shader(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (shaders.TryGetValue(path, out var s)) return s;
        try { s = rc.Assets.Load<Shader>(path, AssetKinds.Shader); }
        catch (AssetLoadException e) { Report($"shader {path}: {e.Message}"); s = null; }
        shaders[path] = s;
        return s;
    }

    void Report(string line)
    {
        if (reported.Add(line)) Log.Add(line);
    }
}
