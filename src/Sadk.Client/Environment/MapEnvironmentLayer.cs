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
    /// Where the environment is blended instead of the camera's focus point, in the original's x, z, or null for the focus
    /// (the map editor's probe, docs/remake/map-editor.md §3.3: the environment at the cursor).
    /// </summary>
    public (float X, float Z)? Probe { get; set; }

    /// <summary>
    /// Draws the blended environment without its fog while true (the map editor's View, Fog switched off).
    /// </summary>
    public bool NoFog { get; set; }

    /// <summary>
    /// Takes up a map: the sun's direction and the skydome.
    /// </summary>
    public void Show(MapRenderer r, MapData m)
    {
        renderer = r;
        map = m;
        Refresh();
    }

    /// <summary>
    /// Takes up the shown map's environment again after it changed (<see cref="MapData.Environment"/> replaced, or its skydome or
    /// light's direction edited): the sun's direction, the skydome and the frame's light. The colours, shadow and fog are blended
    /// every frame anyway.
    /// </summary>
    public void Refresh()
    {
        if (renderer is not { } r || map is not { } m) return;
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
    /// (<see cref="BlendPoint"/>), with the original's shadow factor (<see cref="EnvironmentMath.ShadowFactor"/>); beside it the
    /// map's own without the spheres, for the pictures of the whole map (the maintainer's tester, 2026-12-12: the original's
    /// overview picture, <c>Scene::RenderOverviewTexture</c> S 00680d90, takes the sphere the camera is in over the whole map).
    /// </summary>
    public void Frame(double delta)
    {
        if (renderer is null || map?.Environment is not { } env) return;
        var (x, z) = Probe ?? BlendPoint(renderer, map);
        var v = Current = MapEnvironment.Blend(env, x, z);
        renderer.Environment.SetLight(Light(v), Light(MapEnvironment.Own(env)));

        WorldLight Light(EnvValues e) => new(e.LightColor, e.Ambient,
            EnvironmentMath.ShadowFactor(env.Elevation, e.ShadowIntensity, renderer.Settings.ShadowDarkness),
            e.Background, NoFog ? 0 : e.FogStart, NoFog ? 0 : e.FogEnd);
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
