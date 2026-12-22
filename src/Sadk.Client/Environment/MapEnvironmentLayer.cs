using Godot;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;
using GlobalType = Godot.RenderingServer.GlobalShaderParameterType;

namespace Core.Game.Rendering;

/// <summary>
/// The environment of a shown map (docs/remake/renderer.md §11): the map's light direction and skydome, and every frame
/// its environment and spheres blended at the original's environment point (S 0068ce50), handed to the engine's environment
/// (<see cref="WorldRenderer.Environment"/>, which applies light, fog, sky, sun and mirror).
/// <para>
/// Without an environment (the map has none and <c>local_enviroment.xml</c> gives no complete default) the map is drawn
/// unlit (<see cref="WorldLight.Unlit"/>), reported, never with values of the original's data.
/// </para>
/// <para>
/// The remake's additions (docs/remake/map-editor.md §3.3, renderer.md §11.3): the map's day on the match's clock
/// (<see cref="Clock"/>, <see cref="DayTime"/>: the hour's values in place of the map's own, the zones blended over them), the
/// sky's colour overhead, the exposure and the sun's disc blended at the same point (<see cref="MapExtras"/>,
/// <see cref="EnvironmentRig.SetExtras"/>), the weather there (<see cref="Extras"/>, which the weather layer draws and plays) with
/// the spells of the match's <see cref="WeatherPlan"/>, and the water's colour over the whole map (<see cref="MapExtras.WaterTint"/>,
/// globals <see cref="Globals"/>).
/// </para>
/// <para>
/// It serves <see cref="IMapEnvironment"/>, through which the other layers, the match and the map editor reach it: none of
/// them names this class, so a mod's layer under its name (<see cref="MapLayers.Environment"/>) or a wrap of the service
/// takes its place for all of them.
/// </para>
/// </summary>
public sealed class MapEnvironmentLayer : IMapLayer, IMapEnvironment
{
    /// <summary>
    /// The water's colour over the map (shaders/water/tint.gdshaderinc), declared by core.game: the baked texture, its mapping in
    /// the original's axes, and whether there is one.
    /// </summary>
    public const string WaterTintGlobal = "sadk_water_tint", WaterTintMapGlobal = "sadk_water_tint_map", WaterTintOnGlobal = "sadk_water_tint_on";

    /// <summary>
    /// The water colour's globals with their values before a map sets them (renderer.md §11.3), declared by core.game when it
    /// loads (<see cref="RenderGlobals.Registry"/>).
    /// </summary>
    public static IReadOnlyList<RenderGlobals.Global> Globals => new RenderGlobals.Global[]
    {
        new(WaterTintGlobal, GlobalType.Sampler2D, default(Variant)),
        new(WaterTintMapGlobal, GlobalType.Vec4, new Vector4(0, 0, 0, 0)),
        new(WaterTintOnGlobal, GlobalType.Bool, false),
    };

    MapRenderer? renderer;
    MapData? map;
    readonly List<string> report = new();
    WeatherPlan? plan;
    ulong weatherSeed;
    // what the frame applied last: the light's direction, the sky dome, and what the water's colour was baked from
    (float Heading, float Elevation)? appliedDirection;
    int appliedSkydome = int.MinValue;
    string? tintBakedFrom;
    ImageTexture? tint;

    public string Name => "environment";

    /// <summary>
    /// Serves the shown map's environment to the other layers and the match (<see cref="IMapEnvironment"/>).
    /// </summary>
    public void ProvideServices(RenderServices services) => services.Provide<IMapEnvironment>(this);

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
    /// The match's clock in seconds (its tick and the frame's share of the next, times the tick's length; a match sets it,
    /// <c>MatchEnvironment</c>), which the day and the weather follow; null: <see cref="Preview"/>.
    /// </summary>
    public Func<double>? Clock { get; set; }

    /// <summary>
    /// The second of a match shown while no <see cref="Clock"/> runs (the map editor's preview of the day and the weather); 0 by
    /// default.
    /// </summary>
    public double Preview { get; set; }

    /// <summary>
    /// An hour shown instead of the clock's while no <see cref="Clock"/> runs (the map editor's chosen hour of the day), or null.
    /// </summary>
    public float? HourShown { get; set; }

    /// <summary>
    /// Whether the map's day runs: the player's option (<see cref="CoreGameSettings.DayRuns"/>; off keeps the map's own values, the
    /// day) unless <see cref="ShowAll"/>.
    /// </summary>
    public bool DayShown => ShowAll || CoreGameSettings.DayRuns;

    /// <summary>
    /// Shows the map's day and weather whatever the player's options say (the map editor, whose maker sees what the map makes).
    /// </summary>
    public bool ShowAll { get; set; }

    /// <summary>
    /// The seconds of the match's clock in the last frame.
    /// </summary>
    public double Seconds { get; private set; }

    /// <summary>
    /// The hour of the map's day in the last frame, or null when the map has no day (or it is not shown).
    /// </summary>
    public float? Hour { get; private set; }

    /// <summary>
    /// The remake's additions blended in the last frame: the sky, the exposure, the sun's disc and the weather at the focus.
    /// </summary>
    public ExtraValues Extras { get; private set; } = new(Vector4.Zero, 1, 0, new WeatherMix());

    /// <summary>
    /// The seed of the weather's random spells: the match's (<see cref="WeatherPlan.SeedOf"/>); until a match sets it, that of an
    /// offline match on the shown map, which the map editor's preview shows.
    /// </summary>
    public ulong WeatherSeed
    {
        get => weatherSeed;
        set
        {
            weatherSeed = value;
            plan = map?.Environment is { } env ? new WeatherPlan(env.Extras.Spells, value) : null;
        }
    }

    /// <summary>
    /// The weather's spells of the shown map with <see cref="WeatherSeed"/>.
    /// </summary>
    public WeatherPlan? Plan => plan;

    /// <summary>
    /// Takes up a map: the sun's direction and the skydome.
    /// </summary>
    public void Show(MapRenderer r, MapData m)
    {
        renderer = r;
        map = m;
        weatherSeed = WeatherPlan.SeedOf(Sadk.Engine.Simulation.SimRandom.DefaultSeed, 0, 0, m.Map.Info.Guid);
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
        appliedDirection = null;
        appliedSkydome = int.MinValue;
        ShowCelestials(r, m);
        if (m.Environment is { } env)
        {
            plan = new WeatherPlan(env.Extras.Spells, weatherSeed);
            BakeWaterTint(env, m.Geometry);
        }
        else
        {
            report.Add("environment: none, drawn unlit (white ambient, no sun light, no fog, black sky)");
            r.Environment.SetLight(WorldLight.Unlit);
            r.Environment.SetSky(null, 0);
            r.Environment.SetExtras(Vector4.Zero, 1, 0);
            plan = null;
            BakeWaterTint(null, m.Geometry);
        }
        Frame(0);
    }

    // the water's colour over the map, baked again only when what it is made of changed
    void BakeWaterTint(EnvData? env, MapGeometry g)
    {
        string key = env is null ? "" : WaterKey(env);
        if (key == tintBakedFrom) return;
        tintBakedFrom = key;
        if (env is not null && MapExtras.WaterTint(env, g) is { } bake)
        {
            var image = bake.ToImage();
            var mapping = bake.Mapping;
            if (tint is not null && tint.GetWidth() == image.GetWidth() && tint.GetHeight() == image.GetHeight()) tint.Update(image);
            else tint = ImageTexture.CreateFromImage(image);
            RenderGlobals.Set(WaterTintGlobal, tint);
            RenderGlobals.Set(WaterTintMapGlobal, mapping);
            RenderGlobals.Set(WaterTintOnGlobal, true);
        }
        else RenderGlobals.Set(WaterTintOnGlobal, false);
    }

    // what the water's colour is made of: the map's and every zone's water with the zones' places, sizes and curves
    static string WaterKey(EnvData env)
    {
        if (!MapExtras.HasWater(env)) return "";
        var b = new System.Text.StringBuilder();
        b.Append(env.Extras.Water?.ToString() ?? "-");
        foreach (var s in env.Spheres)
            b.Append('|').Append(s.CentreX).Append(',').Append(s.CentreZ).Append(',').Append(s.Inner).Append(',').Append(s.Outer)
                .Append(',').Append(s.Blend).Append(',').Append(s.Env.Extras.Water?.ToString() ?? "-");
        return b.ToString();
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

    /// <summary>
    /// The sun's and the moon's pictures of graphics.xml <c>&lt;Enviroment&gt;&lt;Sun&gt;</c>, <c>&lt;Moon&gt;</c> on the sky's disc
    /// (<see cref="Sadk.Formats.Settings.GameSettings.Sun"/>): the moon's disc the sun's times their sizes' ratio.
    /// </summary>
    void ShowCelestials(MapRenderer r, MapData m)
    {
        Texture2D? Load((string Texture, float Size)? of, string what)
        {
            if (of is not { } o) return null;
            var tex = r.Context.Texture(o.Texture);
            if (tex is null) report.Add($"sky: the {what}'s texture {o.Texture} not loaded");
            return tex;
        }
        var settings = m.Settings;
        var sun = Load(settings.Sun, "sun");
        var moon = Load(settings.Moon, "moon");
        float scale = settings.Sun is { Size: > 0 } s && settings.Moon is { Size: > 0 } mo ? mo.Size / s.Size : 0;
        r.Environment.SetCelestials(sun, moon, scale);
    }

    public void Clear()
    {
        if (tintBakedFrom is { Length: > 0 }) RenderGlobals.Set(WaterTintOnGlobal, false);
        renderer?.Environment.SetExtras(Vector4.Zero, 1, 0);
        renderer = null;
        map = null;
        plan = null;
        tint = null;
        tintBakedFrom = null;
        Clock = null;
        Hour = null;
    }

    /// <summary>
    /// The frame's light and fog: the map's environment and spheres blended at the original's environment point
    /// (<see cref="BlendPoint"/>), with the original's shadow factor (<see cref="EnvironmentMath.ShadowFactor"/>); beside it the
    /// map's own without the spheres, for the pictures of the whole map (the maintainer's tester, 2026-12-12: the original's
    /// overview picture, <c>Scene::RenderOverviewTexture</c> S 00680d90, takes the sphere the camera is in over the whole map).
    /// <para>
    /// First the hour: with the map's day shown (<see cref="DayShown"/>) the hour's values stand in for the map's own
    /// (<see cref="DayTime.At"/>; the sun's direction and the sky dome follow them), then the blend as above, then the remake's
    /// additions at the same point (<see cref="MapExtras.At"/>), the map's weather being its spell at this minute of the plan.
    /// </para>
    /// </summary>
    // the extras at the blend point with the map's weather at the clock's minute. The weather is passed as a function made once
    // and fed from fields: a lambda over this frame's values made its closure at the start of Frame and a delegate, every frame
    ExtraValues ExtrasAt(EnvData shown, float x, float z, EnvData env, double seconds)
    {
        (weatherEnv, weatherPlan, weatherMinutes) = (env, plan, seconds / 60);
        return MapExtras.At(shown, x, z, mapWeather ??= MapWeather);
    }

    Action<WeatherMix>? mapWeather;
    EnvData? weatherEnv;
    WeatherPlan? weatherPlan;
    double weatherMinutes;

    void MapWeather(WeatherMix mix) => MapExtras.MapWeather(mix, weatherEnv!, weatherPlan, weatherMinutes);

    public void Frame(double delta)
    {
        if (renderer is null || map?.Environment is not { } env) return;
        double seconds = Seconds = Math.Max(0, Clock?.Invoke() ?? Preview);
        var day = DayShown ? env.Extras.Day : null;
        Hour = day is null ? null : Clock is null && HourShown is { } shownHour ? EnvDay.Wrap(shownHour) : DayTime.HourAt(day, seconds);
        var hour = Hour is { } h ? DayTime.At(env, day, h) : new HourLight(env, env.Heading, env.Elevation);
        var shown = hour.Env;
        if (appliedDirection != (hour.Heading, hour.Elevation))
        {
            appliedDirection = (hour.Heading, hour.Elevation);
            renderer.Environment.SetLightDirection(Hour is null ? MapData.LightDirectionD3D(env) : Direction(hour.Heading, hour.Elevation));
        }
        if (appliedSkydome != shown.Skydome)
        {
            appliedSkydome = shown.Skydome;
            ShowSkydome(renderer, map, shown.Skydome);
        }
        var (x, z) = Probe ?? BlendPoint(renderer, map);
        var v = Current = MapEnvironment.Blend(shown, x, z);
        renderer.Environment.SetLight(Light(v), Light(MapEnvironment.Own(shown)));
        Extras = ExtrasAt(shown, x, z, env, seconds);
        renderer.Environment.SetExtras(Extras.Zenith, Extras.Exposure, Extras.Sun);

        WorldLight Light(EnvValues e) => new(e.LightColor, e.Ambient,
            EnvironmentMath.ShadowFactor(shown.Elevation, e.ShadowIntensity, renderer.Settings.ShadowDarkness),
            e.Background, NoFog ? 0 : e.FogStart, NoFog ? 0 : e.FogEnd);
    }

    /// <summary>
    /// The direction the light travels for a heading and an elevation in degrees, as <see cref="MapData.LightDirectionD3D"/> takes
    /// them (<c>MapEnvData::ApplyToDevice</c> S 006ae3a0), for the hours' unrounded sun.
    /// </summary>
    public static Vector3 Direction(float heading, float elevation)
    {
        float hr = Mathf.DegToRad(heading), e = MathF.Abs(Mathf.DegToRad(elevation));
        return new Vector3(MathF.Cos(e) * MathF.Sin(hr), -MathF.Sin(e), MathF.Cos(e) * MathF.Cos(hr));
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

    public void Report(List<string> lines)
    {
        lines.AddRange(report);
        if (map?.Environment?.Extras is { IsEmpty: false } x)
            lines.Add($"environment: the remake's additions: day {(x.Day is null ? "none" : Hour is { } h ? $"at {h:0.00} h" : "not shown")}, "
                      + $"weather {string.Join(", ", Extras.Weather.Kinds.Select(k => $"{k.Key} {k.Value:0.00}"))}, water {(tintBakedFrom is { Length: > 0 } ? "coloured" : "the look's")}");
    }
}
