using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The environment of a shown map (docs/remake/renderer.md §11): the map's light direction and skydome, and every frame
/// its environment and spheres blended at the original's environment point (S 0068ce50), handed to the engine's environment
/// (<see cref="WorldRenderer.Environment"/>, which applies light, fog, sky, sun and mirror).
/// <para>
/// Without an environment (the map has none and <c>local_enviroment.xml</c> gives no complete default) the map is drawn
/// unlit (<see cref="WorldLight.Unlit"/>), reported, never with values of the original's data.
/// </para>
/// </summary>
public sealed class MapEnvironmentLayer : IMapLayer
{
    MapRenderer? renderer;
    MapData? map;
    readonly List<string> report = new();

    public string Name => "environment";

    /// <summary>
    /// The values blended at the focus in the last frame.
    /// </summary>
    public EnvValues Current { get; private set; }

    /// <summary>
    /// Takes up a map: the sun's direction and the skydome.
    /// </summary>
    public void Show(MapRenderer r, MapData m)
    {
        renderer = r;
        map = m;
        report.Clear();
        if (m.Environment is { } env)
        {
            r.Environment.SetLightDirection(MapData.LightDirectionD3D(env));
            ShowSkydome(r, m, env.Skydome);
        }
        else
        {
            report.Add("environment: none, drawn unlit (white ambient, no sun light, no fog, black sky)");
            r.Environment.SetLight(WorldLight.Unlit);
            r.Environment.SetSky(null, 0);
        }
        Frame(0);
    }

    /// <summary>
    /// The skydome of the map's index in graphics.xml <c>&lt;Enviroment&gt;&lt;Skydome&gt;</c> (CEnviromentMgr::RenderSkydome
    /// S 00683e50): its texture and rotation.
    /// </summary>
    void ShowSkydome(MapRenderer r, MapData m, int index)
    {
        var domes = m.Settings.Skydomes;
        Texture2D? tex = null;
        float rotation = 0;
        if (index >= 0 && index < domes.Count)
        {
            tex = r.Context.Texture(domes[index].Texture);
            rotation = domes[index].Rotation;
            if (tex is null) report.Add($"sky: skydome {index} ({domes[index].Name}): texture {domes[index].Texture} not loaded");
        }
        else report.Add($"sky: graphics.xml has no skydome {index} ({domes.Count} skydomes): no cloud texture");
        r.Environment.SetSky(tex, rotation);
    }

    public void Clear()
    {
        renderer = null;
        map = null;
    }

    /// <summary>
    /// The frame's light and fog: the map's environment and spheres blended at the original's environment point
    /// (<see cref="BlendPoint"/>), with the original's shadow factor (<see cref="EnvironmentMath.ShadowFactor"/>).
    /// </summary>
    public void Frame(double delta)
    {
        if (renderer is null || map?.Environment is not { } env) return;
        var (x, z) = BlendPoint(renderer, map);
        var v = Current = MapEnvironment.Blend(env, x, z);
        renderer.Environment.SetLight(new WorldLight(v.LightColor, v.Ambient,
            EnvironmentMath.ShadowFactor(env.Elevation, v.ShadowIntensity, renderer.Settings.ShadowDarkness),
            v.Background, v.FogStart, v.FogEnd));
    }

    /// <summary>
    /// The point the spheres are measured from, in the original's x, z: <c>Scene::Update</c> S 006805e0 passes
    /// <c>Camera_GetGroundFocusPoint</c> S 0068ce50 (<see cref="MapEnvironment.FocusPoint"/>), the screen centre's ground hit
    /// pulled toward the camera, not the look-at point. Before the camera is in the tree (the first frame of a shown map) the
    /// look-at point stands in.
    /// </summary>
    static (float X, float Z) BlendPoint(MapRenderer r, MapData m)
    {
        var cam = r.Camera;
        if (!cam.IsInsideTree()) return (r.Focus.X, -r.Focus.Z);
        var centre = cam.GetViewport().GetVisibleRect().Size * 0.5f;
        var o = cam.ProjectRayOrigin(centre);
        var d = cam.ProjectRayNormal(centre);
        return MapEnvironment.FocusPoint(m.Geometry, new Vector3(o.X, o.Y, -o.Z), new Vector3(d.X, d.Y, -d.Z));
    }

    public void Report(List<string> lines) => lines.AddRange(report);
}
