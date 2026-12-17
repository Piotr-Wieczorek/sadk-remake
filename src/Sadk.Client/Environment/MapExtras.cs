using Godot;
using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The weather at a point: each kind's strength (0..1, the kinds of the weather table) and the wind (world units per second, in
/// Godot's axes x, z).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class WeatherMix
{
    /// <summary>
    /// The strength of each kind that is there.
    /// </summary>
    public Dictionary<string, float> Kinds { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The wind, in Godot's x and z.
    /// </summary>
    public Vector2 Wind;

    /// <summary>
    /// Adds a weather with a share: its strength times the share to its kind, its wind times the share to the wind.
    /// </summary>
    public void Add(EnvWeather w, float share)
    {
        if (share <= 0) return;
        if (!w.IsClear) Kinds[w.Kind] = Kinds.GetValueOrDefault(w.Kind) + w.Strength * share;
        Wind += WindOf(w) * share;
    }

    /// <summary>
    /// The wind of a weather in Godot's x, z: toward its heading (the light's convention, 0 along the original's +z, which is
    /// Godot's −z) at its speed.
    /// </summary>
    public static Vector2 WindOf(EnvWeather w)
    {
        float h = Mathf.DegToRad(w.WindHeading);
        return new Vector2(MathF.Sin(h), -MathF.Cos(h)) * w.WindSpeed;
    }
}

/// <summary>
/// The water's colour over a map (<see cref="MapExtras.WaterTint"/>): <paramref name="Rgba"/> row by row from the original's lowest
/// x and z, red, green, blue premultiplied by the strength and the strength in alpha (0..255), and the mapping from the original's
/// x, z to the texture's u, v.
/// </summary>
public sealed record WaterTintBake(byte[] Rgba, int Width, int Height, Vector4 Mapping)
{
    /// <summary>
    /// The texel at a point in the original's axes (red, green, blue, strength; 0..255), nearest.
    /// </summary>
    public (byte R, byte G, byte B, byte A) At(float x, float z)
    {
        int tx = Math.Clamp((int)((x * Mapping.X + Mapping.Y) * Width), 0, Width - 1);
        int ty = Math.Clamp((int)((z * Mapping.Z + Mapping.W) * Height), 0, Height - 1);
        int o = (ty * Width + tx) * 4;
        return (Rgba[o], Rgba[o + 1], Rgba[o + 2], Rgba[o + 3]);
    }

    /// <summary>
    /// The texture's picture.
    /// </summary>
    public Image ToImage() => Image.CreateFromData(Width, Height, false, Image.Format.Rgba8, Rgba);
}

/// <summary>
/// The remake's additions of an environment blended at a point (docs/remake/map-editor.md §3.3, renderer.md §11.3): the sky's
/// colour overhead with how much of it is named (<see cref="Zenith"/>, its weight 0..1 in <c>W</c>), the exposure, the sun's
/// disc, and the weather.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct ExtraValues(Vector4 Zenith, float Exposure, float Sun, WeatherMix Weather);

/// <summary>
/// The remake's additions to the environment (docs/remake/map-editor.md §3.3, renderer.md §11.3), blended over the zones by the
/// original's rule for its own values (<see cref="MapEnvironment.Weights"/>; per value the zones that name it share
/// <c>(float)(1 ÷ count)</c> of their weights, the map keeps the rest): at the camera's focus for the sky, the exposure and the
/// weather, at every place of the map for the water's colour (<see cref="WaterTint"/>), so a marsh's water is green where the marsh
/// is, wherever the camera looks.
/// </summary>
public static class MapExtras
{
    /// <summary>
    /// The additions at a point in the original's axes; <paramref name="mapWeather"/> is the map's weather at this moment (a spell
    /// over its standing weather, <see cref="WeatherPlan"/>) and stands in for the map's own.
    /// </summary>
    public static ExtraValues At(EnvData env, float x, float z, Action<WeatherMix> mapWeather)
    {
        int n = env.Spheres.Count;
        // every frame: on the stack, on the heap only for more zones than any map has
        Span<float> weights = n <= MapEnvironment.StackZones ? stackalloc float[n] : new float[n];
        Span<bool> counted = n <= MapEnvironment.StackZones ? stackalloc bool[n] : new bool[n];
        Span<float> zones = n <= MapEnvironment.StackZones ? stackalloc float[n] : new float[n];
        MapEnvironment.Weights(env, x, z, weights, counted);
        var own = env.Extras;

        float mine = Shares(env, weights, counted, e => e.Zenith is not null, zones);
        Vector3 zenith = Vector3.Zero;
        float named = 0;
        for (int k = 0; k < n; k++)
            if (zones[k] > 0 && env.Spheres[k].Env.Extras.Zenith is { } c)
            {
                zenith += Rgb(c) * zones[k];
                named += zones[k];
            }
        if (own.Zenith is { } m)
        {
            zenith += Rgb(m) * mine;
            named += mine;
        }
        var zenithOut = named > 0 ? new Vector4(zenith.X / named, zenith.Y / named, zenith.Z / named, Math.Clamp(named, 0, 1)) : Vector4.Zero;

        float exposure = Blend(env, weights, counted, e => e.Exposure is not null, e => e.Exposure, 1, zones);
        float sun = Blend(env, weights, counted, e => e.Sun is not null, e => e.Sun, 0, zones);

        var weather = new WeatherMix();
        mine = Shares(env, weights, counted, e => e.Weather is not null, zones);
        for (int k = 0; k < n; k++)
            if (zones[k] > 0 && env.Spheres[k].Env.Extras.Weather is { } w) weather.Add(w, zones[k]);
        if (mine == 1) mapWeather(weather);      // no zone names a weather here: the map's as it is
        else if (mine > 0)
        {
            var share = new WeatherMix();
            mapWeather(share);
            foreach (var (kind, s) in share.Kinds) weather.Kinds[kind] = weather.Kinds.GetValueOrDefault(kind) + s * mine;
            weather.Wind += share.Wind * mine;
        }
        return new ExtraValues(zenithOut, exposure, sun, weather);
    }

    /// <summary>
    /// The map's weather at a minute of the match's clock: its standing weather, and a spell of the plan over it as far as the
    /// spell has faded in.
    /// </summary>
    public static void MapWeather(WeatherMix into, EnvData env, WeatherPlan? plan, double minutes)
    {
        var standing = env.Extras.Weather ?? EnvWeather.Clear;
        if (plan?.SpellAt(minutes, out float fade) is { } spell)
        {
            into.Add(standing, 1 - fade);
            into.Add(spell, fade);
        }
        else into.Add(standing, 1);
    }

    // a value of the additions blended: the zones that name it share their weights, the map's own (or the value nobody names)
    // takes the rest
    static float Blend(EnvData env, ReadOnlySpan<float> weights, ReadOnlySpan<bool> counted, Func<EnvExtras, bool> names,
        Func<EnvExtras, float?> value, float unnamed, Span<float> zones)
    {
        float mine = Shares(env, weights, counted, names, zones);
        float v = (value(env.Extras) ?? unnamed) * mine;
        for (int k = 0; k < zones.Length; k++)
            if (zones[k] > 0) v += value(env.Spheres[k].Env.Extras)!.Value * zones[k];
        return v;
    }

    /// <summary>
    /// The shares of the zones that count and name a value (each its weight times <c>(float)(1 ÷ count)</c> of those zones) into
    /// <paramref name="shares"/>, as long as the zones, and the map's (<c>1 − their sum</c>, at least 0) returned, the
    /// original's rule (<c>MapEnvData::Update</c> S 006ae700).
    /// </summary>
    public static float Shares(EnvData env, ReadOnlySpan<float> weights, ReadOnlySpan<bool> counted, Func<EnvExtras, bool> names, Span<float> shares)
    {
        int n = env.Spheres.Count;
        shares.Clear();
        int count = 0;
        for (int k = 0; k < n; k++)
            if (counted[k] && names(env.Spheres[k].Env.Extras)) count++;
        if (count == 0) return 1;
        float inv = (float)(1.0 / count), sum = 0;
        for (int k = 0; k < n; k++)
            if (counted[k] && names(env.Spheres[k].Env.Extras))
            {
                shares[k] = inv * weights[k];
                sum += shares[k];
            }
        return Math.Max(0, 1 - sum);
    }

    static Vector3 Rgb(float[] c) => new(c.Length > 0 ? c[0] : 0, c.Length > 1 ? c[1] : 0, c.Length > 2 ? c[2] : 0);

    /// <summary>
    /// Whether the environment names a water colour anywhere (the map or a zone).
    /// </summary>
    public static bool HasWater(EnvData env) => env.Extras.Water is not null || env.Spheres.Any(s => s.Env.Extras.Water is not null);

    /// <summary>
    /// The water's colour over the map (renderer.md §11.3), baked on the CPU for the water's shaders (<c>water/tint.gdshaderinc</c>):
    /// a texel every second vertex step (at most 512 along a side) at the place's blend of the map's and the zones' water colours,
    /// premultiplied (red, green, blue times the strength) with the strength in alpha; the texture's mapping in the original's axes
    /// (<c>u = x · m.x + m.y</c>, <c>v = z · m.z + m.w</c>). Null when nothing names a water colour.
    /// </summary>
    public static WaterTintBake? WaterTint(EnvData env, MapGeometry g)
    {
        if (!HasWater(env)) return null;
        // the map's extent in the original's axes (Godot's z negated)
        var (x0, x1, gz0, gz1) = g.Extent;
        float z0 = -gz1, z1 = -gz0;
        int w = Math.Clamp((g.Map.VertexWidth + 1) / 2, 2, 512), h = Math.Clamp((g.Map.VertexHeight + 1) / 2, 2, 512);
        var bytes = new byte[w * h * 4];
        int n = env.Spheres.Count;
        var weights = new float[n];
        var counted = new bool[n];
        var zones = new float[n];
        for (int ty = 0; ty < h; ty++)
            for (int tx = 0; tx < w; tx++)
            {
                float x = x0 + (tx + 0.5f) / w * (x1 - x0), z = z0 + (ty + 0.5f) / h * (z1 - z0);
                MapEnvironment.Weights(env, x, z, weights, counted);
                float mine = Shares(env, weights, counted, e => e.Water is not null, zones);
                Vector3 rgb = Vector3.Zero;
                float a = 0;
                for (int k = 0; k < n; k++)
                    if (zones[k] > 0 && env.Spheres[k].Env.Extras.Water is { } zw)
                    {
                        rgb += new Vector3(zw.Red, zw.Green, zw.Blue) * zw.Strength * zones[k];
                        a += zw.Strength * zones[k];
                    }
                if (env.Extras.Water is { } mw)
                {
                    rgb += new Vector3(mw.Red, mw.Green, mw.Blue) * mw.Strength * mine;
                    a += mw.Strength * mine;
                }
                int o = (ty * w + tx) * 4;
                bytes[o] = Byte(rgb.X);
                bytes[o + 1] = Byte(rgb.Y);
                bytes[o + 2] = Byte(rgb.Z);
                bytes[o + 3] = Byte(a);
            }
        // u = (x − x0) / (x1 − x0), v = (z − z0) / (z1 − z0)
        float sx = x1 > x0 ? 1 / (x1 - x0) : 0, sz = z1 > z0 ? 1 / (z1 - z0) : 0;
        return new WaterTintBake(bytes, w, h, new Vector4(sx, -x0 * sx, sz, -z0 * sz));
    }

    static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
