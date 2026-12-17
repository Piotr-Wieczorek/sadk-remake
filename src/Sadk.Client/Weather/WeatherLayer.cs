using Godot;
using Sadk.Engine.Assets;
using Sadk.Presentation.Audio;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Weather;

/// <summary>
/// core.game's weather layer (docs/remake/renderer.md §11.3, map-editor.md §3.3; the remake's own: the original keeps a slot for an
/// environment particle layer, <c>CEnviromentMgr +0x120</c>, and never fills it, <c>CEnviromentMgr::Update</c> S 00683d50,
/// rendering.md §3.13): the weather the map's environment blended at the camera's focus (<see cref="IMapEnvironment.Extras"/>:
/// each kind's strength and the wind, the map's spells included) drawn as particles around the camera and heard as its kind's
/// sound. Each kind of the weather table (<see cref="WeatherKinds"/>) that is there is one <see cref="MultiMeshInstance3D"/> of
/// quads whose places the kind's shader computes from the instance's number, the layer's clock, the wind and the box around the
/// camera, so the CPU sets a handful of values a frame and nothing else; how many quads it draws follows the strength
/// (<see cref="MultiMesh.VisibleInstanceCount"/>). Every renderer draws it the same way (no particle system, no compute).
/// <para>
/// The player's say (<see cref="CoreGameSettings.Weather"/>): <c>Full</c> the table's counts, <c>Low</c> a quarter, <c>Off</c>
/// nothing and no sound (the map editor, <see cref="IMapEnvironment.ShowAll"/>, shows a quarter then).
/// </para>
/// </summary>
public sealed class WeatherLayer : IMapLayer
{
    /// <summary>
    /// The share of the particles the cheap setting draws.
    /// </summary>
    public const float LowShare = 0.25f;

    // below this strength a kind is gone (no particles, no sound)
    const float Gone = 0.005f;

    // the parameters set every frame: a string passed as a StringName makes a new native name with a finalizer per call
    static readonly StringName CentreName = "centre", BoxName = "box", WindName = "wind", ScaleName = "scale", TimeName = "time",
        StrengthName = "strength";

    MapRenderer? renderer;
    IMapEnvironment? environment;
    Node3D? root;
    WeatherKinds kinds = new();
    readonly Dictionary<string, Drawn> drawn = new(StringComparer.Ordinal);
    readonly List<string> report = new();
    readonly HashSet<string> unknown = new(StringComparer.Ordinal);
    double time;

    sealed class Drawn
    {
        public required WeatherKind Kind;
        public MultiMeshInstance3D? Node;
        public ShaderMaterial? Material;
        public int Capacity;
        public int Sound = -1;
        public int Loop;
        public float Strength;
    }

    public string Name => "weather";

    /// <summary>
    /// The kinds drawn in the last frame with their strength (after the setting's share).
    /// </summary>
    public IReadOnlyDictionary<string, float> Shown => drawn.Where(d => d.Value.Strength > Gone).ToDictionary(d => d.Key, d => d.Value.Strength);

    /// <summary>
    /// The weather table the layer draws from.
    /// </summary>
    public WeatherKinds Kinds => kinds;

    public void Show(MapRenderer r, MapData map)
    {
        renderer = r;
        report.Clear();
        unknown.Clear();
        kinds = WeatherKinds.Read(r.Context.Document(WeatherKinds.TablePath), report);
        environment = r.Services.Get<IMapEnvironment>();
        if (environment is null) report.Add("weather: no map environment (IMapEnvironment) is served: no weather drawn");
        root = new Node3D { Name = "Weather" };
        r.AddChild(root);
    }

    public void Clear()
    {
        foreach (var d in drawn.Values) StopSound(d);
        drawn.Clear();
        root?.QueueFree();
        root = null;
        renderer = null;
        environment = null;
    }

    public void Frame(double delta)
    {
        if (renderer is not { } r || root is null) return;
        time += delta;
        var env = environment;
        var setting = CoreGameSettings.Weather;
        if (setting == MapWeather.Off && env?.ShowAll == true) setting = MapWeather.Low;
        float share = setting switch { MapWeather.Full => 1, MapWeather.Low => LowShare, _ => 0 };
        var mix = env?.Extras.Weather;
        foreach (var d in drawn.Values) d.Strength = 0;
        if (mix is not null && share > 0)
            foreach (var (id, strength) in mix.Kinds)
            {
                if (strength <= Gone) continue;
                if (kinds.Get(id) is not { } kind)
                {
                    if (unknown.Add(id)) report.Add($"weather: the map names the kind {id}, which {WeatherKinds.TablePath} does not have: not drawn");
                    continue;
                }
                if (!drawn.TryGetValue(id, out var d)) drawn[id] = d = new Drawn { Kind = kind };
                d.Strength = Math.Clamp(strength, 0, 1);
            }
        var wind = mix?.Wind ?? Vector2.Zero;
        float zoom = Math.Max(1, r.EyeDistance / Math.Max(1, r.ReferenceEyeDistance));
        var eye = r.Camera.IsInsideTree() ? r.Camera.GlobalPosition : r.Camera.Position;
        foreach (var d in drawn.Values)
        {
            Draw(r, d, share, wind, zoom, eye);
            Sound(d, setting == MapWeather.Off ? 0 : d.Strength);
        }
    }

    void Draw(MapRenderer r, Drawn d, float share, Vector2 wind, float zoom, Vector3 eye)
    {
        int count = (int)MathF.Round(d.Kind.Count * share * d.Strength);
        if (count <= 0)
        {
            if (d.Node is not null) d.Node.Visible = false;
            return;
        }
        if (d.Node is null || d.Capacity < count)
        {
            if (Build(r, d, Math.Max(count, (int)MathF.Round(d.Kind.Count * share))) is false) return;
        }
        var node = d.Node!;
        node.Visible = true;
        node.Multimesh.VisibleInstanceCount = Math.Min(count, d.Capacity);
        var box = new Vector3(d.Kind.Box.X * zoom, d.Kind.Box.Y * zoom, d.Kind.Box.X * zoom);
        var centre = r.Focus + (eye - r.Focus) * d.Kind.Lift;
        var m = d.Material!;
        m.SetShaderParameter(CentreName, centre);
        m.SetShaderParameter(BoxName, box);
        m.SetShaderParameter(WindName, wind);
        m.SetShaderParameter(ScaleName, MathF.Sqrt(zoom));
        m.SetShaderParameter(TimeName, (float)(time % 3600.0));
        m.SetShaderParameter(StrengthName, d.Strength);
    }

    bool Build(MapRenderer r, Drawn d, int capacity)
    {
        Shader shader;
        try { shader = r.Context.Assets.Load<Shader>(d.Kind.Shader, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            if (unknown.Add(d.Kind.Id + "/shader")) report.Add($"weather: kind {d.Kind.Id}: {e.Message}");
            return false;
        }
        d.Node?.QueueFree();
        var material = new ShaderMaterial { Shader = shader };
        foreach (var (name, value) in d.Kind.Values) material.SetShaderParameter(name, value);
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new QuadMesh { Size = new Vector2(2, 2), Material = material },
            InstanceCount = capacity,
        };
        // the places come from the shader; the transforms stay the identity
        for (int i = 0; i < capacity; i++) mesh.SetInstanceTransform(i, Transform3D.Identity);
        var node = new MultiMeshInstance3D
        {
            Name = $"Weather_{d.Kind.Id}", Multimesh = mesh, Layers = RenderLayers.Particles,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // the shader moves every quad around the camera: never culled by the quads' own box
            CustomAabb = new Aabb(new Vector3(-1e6f, -1e6f, -1e6f), new Vector3(2e6f, 2e6f, 2e6f)),
        };
        root!.AddChild(node);
        d.Node = node;
        d.Material = material;
        d.Capacity = capacity;
        return true;
    }

    void Sound(Drawn d, float strength)
    {
        var audio = AudioService.Current?.System;
        if (audio is null || d.Kind.Sound.Length == 0) return;
        if (d.Sound == -1)
        {
            d.Sound = audio.IdOfSound(d.Kind.Sound);
            if (d.Sound == -1 && unknown.Add(d.Kind.Id + "/sound")) report.Add($"weather: kind {d.Kind.Id}: no sound {d.Kind.Sound}");
        }
        if (d.Sound == -1) return;
        if (strength <= Gone)
        {
            StopSound(d);
            return;
        }
        if (d.Loop != 0 && !audio.Loops.IsPlaying(d.Loop)) d.Loop = 0;
        if (d.Loop == 0) d.Loop = audio.Loops.Start(d.Sound, strength);
        else audio.Loops.SetShare(d.Loop, strength);
    }

    static void StopSound(Drawn d)
    {
        if (d.Loop == 0) return;
        AudioService.Current?.System.Loops.Stop(d.Loop);
        d.Loop = 0;
    }

    public void Report(List<string> lines)
    {
        lines.AddRange(report);
        var shown = Shown;
        if (shown.Count > 0)
            lines.Add($"weather: {string.Join(", ", shown.Select(k => $"{k.Key} {k.Value:0.00} ({drawn[k.Key].Node?.Multimesh.VisibleInstanceCount ?? 0} particles"
                                                                 + $"{(drawn[k.Key].Loop != 0 ? ", sound" : "")})"))}");
    }
}
