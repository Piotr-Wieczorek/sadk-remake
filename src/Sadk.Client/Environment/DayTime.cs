using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The light of an hour (<see cref="DayTime.At"/>): the map's environment with its own values replaced by the hour's (its zones
/// and additions are the map's), and the sun's heading and elevation in degrees before they are rounded into it.
/// </summary>
public readonly record struct HourLight(EnvData Env, float Heading, float Elevation);

/// <summary>
/// A map's day on the match's clock (docs/remake/map-editor.md §3.3, renderer.md §11.3; the remake's own: the original loads its
/// day-time keys and never runs them, <c>CEnviromentMgr::Update</c> S 00683d50 [known]): the hour at a time of the match, and the
/// environment of that hour from the map's hours (<see cref="EnvDay.Hours"/>), over which the zones blend as over the map's own
/// values.
/// </summary>
public static class DayTime
{
    /// <summary>
    /// The hour at <paramref name="seconds"/> of the match's clock: the fixed hour; or the start hour advanced by 24 hours every
    /// <see cref="EnvDay.Length"/> minutes (a length of 0 or less: the start hour).
    /// </summary>
    public static float HourAt(EnvDay day, double seconds)
    {
        if (day.Fixed is { } f) return EnvDay.Wrap(f);
        if (day.Length <= 0) return EnvDay.Wrap(day.Start);
        double hours = day.Start + Math.Max(0, seconds) / (day.Length * 60.0) * 24.0;
        return EnvDay.Wrap((float)(hours % 24.0));
    }

    /// <summary>
    /// The map's environment at an hour: without hours the map's own; with one, its values at every hour; with more, the two hours
    /// around it (the day wraps from the last to the first) blended linearly by the time between them: the colours, the shadow
    /// intensity, the fog and the sun's elevation; the heading the short way round; the sky dome is the earlier hour's. The result
    /// shares the map's zones and additions (read them, do not change them).
    /// </summary>
    public static HourLight At(EnvData env, EnvDay? day, float hour)
    {
        if (day is not { Hours.Count: > 0 } d) return new HourLight(env, env.Heading, env.Elevation);
        var hours = d.Hours;
        hour = EnvDay.Wrap(hour);
        int i = hours.Count - 1;
        for (int k = 0; k < hours.Count; k++)
            if (hours[k].Hour <= hour) i = k;
        var a = hours[i];
        var b = hours[(i + 1) % hours.Count];
        float span = b.Hour - a.Hour;
        if (span <= 0) span += 24;
        float elapsed = hour - a.Hour;
        if (elapsed < 0) elapsed += 24;
        float t = hours.Count == 1 ? 0 : Math.Clamp(elapsed / span, 0, 1);
        var av = a.Values;
        var bv = b.Values;
        float heading = av.Heading + ShortWay(av.Heading, bv.Heading) * t;
        float elevation = av.Elevation + (bv.Elevation - av.Elevation) * t;
        var e = new EnvData
        {
            Skydome = av.Skydome, Heading = (int)MathF.Round(heading), Elevation = (int)MathF.Round(elevation),
            Background = Lerp(av.Background, bv.Background, t, 3), Ambient = Lerp(av.Ambient, bv.Ambient, t, 3),
            LightColor = Lerp(av.LightColor, bv.LightColor, t, 3), ShadowIntensity = av.ShadowIntensity + (bv.ShadowIntensity - av.ShadowIntensity) * t,
            Fog = Lerp(av.Fog, bv.Fog, t, 2), Extras = env.Extras,
        };
        e.Spheres.AddRange(env.Spheres);
        return new HourLight(e, heading, elevation);
    }

    // the turn from one heading to another the short way, in degrees (−180..180)
    static float ShortWay(float from, float to)
    {
        float d = (to - from) % 360f;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return d;
    }

    static float[] Lerp(float[] a, float[] b, float t, int n)
    {
        var r = new float[n];
        for (int i = 0; i < n; i++)
        {
            float x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            r[i] = x + (y - x) * t;
        }
        return r;
    }
}
