using Godot;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The environment's values at one point: the map's default and its local spheres blended (<c>MapEnvData::Update</c>
/// S 006ae700 [known]). Colours are the original's, in gamma space.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct EnvValues(Vector3 Background, Vector3 Ambient, Vector3 LightColor, float ShadowIntensity,
    float FogStart, float FogEnd);

/// <summary>
/// A match map's environment arithmetic (docs/remake/renderer.md §11): the blend of the map's environment and its spheres
/// at a ground point. The engine applies the result (<see cref="EnvironmentRig"/>, <see cref="EnvironmentMath"/>).
/// </summary>
public static class MapEnvironment
{
    /// <summary>
    /// The environment at a point in the original's axes (x, z = Godot's x, −z), <c>MapEnvData::Update</c> S 006ae700 [known]:
    /// for each sphere (centre <c>+0x34</c>, <c>+0x38</c>: the original's world x, z) the squared 2D distance <c>dsq</c> (a float)
    /// is compared with the squared radii: below <c>inner²</c> the weight is 1; above <c>outer²</c> it is 0 and the sphere does
    /// not count; otherwise <c>1 − (√dsq − inner) / (outer − inner)</c>, and the sphere counts even when that is 0 (at
    /// <c>outer²</c>). With any sphere counted, every weight is multiplied by <c>(float)(1 / count)</c>; sphere 0 is assigned
    /// (<c>w0 × sphere0</c>), the others are added (<c>EnvData::AddWeighted</c> S 006ae170), the weights summed as floats, and the
    /// map's default is added with <c>1 − sum</c> only when <c>1 &gt; sum</c>. With none counted the default applies alone. A value
    /// the data does not have counts as zero (no fog when the fog's end is 0).
    /// <para>
    /// [original-bug] S 006ae700: where <c>outer == inner</c> and <c>dsq == inner²</c> exactly, the original divides 0 by 0 and
    /// lights that frame with NaN; the remake gives the weight 1, so a zone with equal radii has a hard edge (presentation only).
    /// </para>
    /// <para>
    /// The remake's additions (docs/remake/map-editor.md §3.3, renderer.md §11.2): a <b>partial zone</b> names only some values
    /// (<see cref="EnvData.Sets"/>), and each group of values (background, ambient, sunlight, shadow intensity, fog) is blended
    /// over the zones that name it alone, by the rule above (a group no counted zone names is the map's); a zone with the
    /// <b>smooth</b> blend (<see cref="EnvBlend.Smooth"/>) turns its linear weight <c>w</c> into <c>w²(3 − 2w)</c>. Zones that
    /// name every value and blend linearly give the original's arithmetic, float for float.
    /// </para>
    /// </summary>
    public static EnvValues Blend(EnvData env, float x, float z)
    {
        int n = env.Spheres.Count;
        // every frame: on the stack, on the heap only for more zones than any map has
        Span<float> weights = n <= StackZones ? stackalloc float[n] : new float[n];
        Span<bool> counted = n <= StackZones ? stackalloc bool[n] : new bool[n];
        int count = Weights(env, x, z, weights, counted);
        Span<float> b = stackalloc float[ValueCount], v = stackalloc float[ValueCount], group = stackalloc float[ValueCount];
        Raw(env, b);
        if (count == 0) return From(b);
        foreach (var (field, at, length) in Groups)
        {
            int groupCount = 0;
            for (int k = 0; k < n; k++)
                if (counted[k] && Names(env.Spheres[k], field)) groupCount++;
            if (groupCount == 0) continue;
            float inv = (float)(1.0 / groupCount);
            var g = group[..length];
            g.Clear();
            float sum = 0;
            bool first = true;
            for (int k = 0; k < n; k++)
            {
                if (!Names(env.Spheres[k], field)) continue;
                float w = inv * weights[k];
                Raw(env.Spheres[k].Env, v);
                for (int i = 0; i < length; i++) g[i] = first ? w * v[at + i] : (float)((double)v[at + i] * w + g[i]);
                first = false;
                sum = w + sum;
            }
            if (1 > sum)
            {
                float w = 1 - sum;
                for (int i = 0; i < length; i++) g[i] = (float)((double)b[at + i] * w + g[i]);
            }
            g.CopyTo(b[at..]);
        }
        return From(b);
    }

    /// <summary>
    /// Each zone's weight at a point in the original's axes before the share (<see cref="Blend"/>'s first pass,
    /// <c>MapEnvData::Update</c> S 006ae700, with the smooth curve of a smooth zone): <paramref name="weights"/>[k] and whether the
    /// zone counts (<paramref name="counted"/>[k]), both as long as the zones; returns how many count. What blends with the
    /// zones beside the original's values (the remake's additions, <see cref="MapExtras"/>) shares by the same weights.
    /// </summary>
    public static int Weights(EnvData env, float x, float z, Span<float> weights, Span<bool> counted)
    {
        int n = env.Spheres.Count;
        int count = 0;
        for (int k = 0; k < n; k++)
        {
            var sp = env.Spheres[k];
            float dx = sp.CentreX - x, dz = sp.CentreZ - z;
            float outer2 = sp.Outer * sp.Outer;
            float dsq = (float)((double)dz * dz + (double)dx * dx);
            float inner2 = sp.Inner * sp.Inner;
            if (inner2 > dsq)
            {
                weights[k] = 1;
                counted[k] = true;
                count++;
            }
            else if (outer2 < dsq)
            {
                weights[k] = 0;
                counted[k] = false;
            }
            else
            {
                float d = (float)Math.Sqrt(dsq);
                double span = (double)sp.Outer - sp.Inner;
                float w = span == 0 ? 1f : (float)(1.0 - ((double)d - sp.Inner) / span);
                if (sp.Blend == EnvBlend.Smooth) w = w * w * (3 - 2 * w);
                weights[k] = w;
                counted[k] = true;
                count++;
            }
        }
        return count;
    }

    // the groups of values the blend weighs together: where they lie among the 12 floats, how many
    static readonly (EnvFields Field, int At, int Length)[] Groups =
    [
        (EnvFields.Background, 0, 3), (EnvFields.Ambient, 3, 3), (EnvFields.LightColor, 6, 3), (EnvFields.Shadow, 9, 1), (EnvFields.Fog, 10, 2),
    ];

    static bool Names(EnvSphere s, EnvFields field) => (s.Env.Sets & field) != 0;

    /// <summary>
    /// The map's own values, without its zones: what a picture of the whole map shows (the minimap, the map editor's preview).
    /// </summary>
    public static EnvValues Own(EnvData env)
    {
        Span<float> r = stackalloc float[ValueCount];
        Raw(env, r);
        return From(r);
    }

    /// <summary>
    /// Up to this many zones a blend's scratch lies on the stack.
    /// </summary>
    internal static int StackZones => 64;

    // the floats Groups shares out
    const int ValueCount = 12;

    static void Raw(EnvData v, Span<float> r)
    {
        r.Clear();
        Put(r, 0, v.Background);
        Put(r, 3, v.Ambient);
        Put(r, 6, v.LightColor);
        r[9] = v.ShadowIntensity;
        if (v.Fog is { Length: >= 2 } fog)
        {
            r[10] = fog[0];
            r[11] = fog[1];
        }
    }

    static void Put(Span<float> r, int at, float[]? c)
    {
        if (c is { Length: >= 3 }) { r[at] = c[0]; r[at + 1] = c[1]; r[at + 2] = c[2]; }
    }

    static EnvValues From(ReadOnlySpan<float> b) => new(new Vector3(b[0], b[1], b[2]), new Vector3(b[3], b[4], b[5]), new Vector3(b[6], b[7], b[8]),
        b[9], b[10], b[11]);

    /// <summary>
    /// The farthest the original's match camera stands from the ground it looks at: zoom step 4 of 0.3 · 70 units each
    /// (<c>nGame::Camera</c>'s constructor S 007876e0: <c>+0x1c</c>, <c>+0x2c</c>; <see cref="Camera.CameraRules"/>).
    /// </summary>
    const float OriginalEyeDistance = 84f;

    /// <summary>
    /// The point the environment is blended at, <c>Camera_GetGroundFocusPoint</c> S 0068ce50 [known], in the original's axes:
    /// the screen centre's ray (<paramref name="origin"/> the camera, <paramref name="direction"/> normalised;
    /// <c>Camera_BuildScreenCenterRay</c> S 0068cdc0) hits the ground (<see cref="GroundRay.HitApprox"/>); when it misses or the
    /// hit lies farther than 1000 the point 1000 along the ray is taken. With <c>d</c> the horizontal distance from the camera
    /// to that point, the result is <c>(60·hit + d·camera) / (60 + d)</c> in x and z, rounded to floats as the original stores
    /// them. A level ray (<c>direction.y</c> 0, which the original's camera never casts but a mod's first-person camera does)
    /// cuts the plane at no finite point, and its NaN would light the frame with NaN: the remake takes it as a miss.
    /// <para>
    /// The rule keeps the point within 60 units of the camera, which fits the original's camera, never farther than
    /// <see cref="OriginalEyeDistance"/> from the ground it looks at. Higher up (the remake's unlocked zoom, the map editor) it
    /// would stay under the camera, far from what the screen shows, so there the pull toward the camera fades with the square of
    /// the height and the 1000 grow with it: a zone takes effect as the screen's centre reaches it (the maintainer's tester,
    /// 2026-12-12; the remake's own). Up to the original's height the arithmetic is the original's, float for float.
    /// </para>
    /// </summary>
    public static (float X, float Z) FocusPoint(MapGeometry g, Vector3 origin, Vector3 direction)
    {
        var hit = Vector3.Zero;
        float t = GroundRay.HitApprox(g, origin, direction, ref hit);
        bool finite = float.IsFinite(t) && float.IsFinite(hit.X + hit.Z);
        float above = finite && t >= 0 ? (origin.Y - hit.Y) / OriginalEyeDistance : 0;
        if (above > 1 && t <= 1000 * above)
        {
            float far2 = new Vector2(origin.X - hit.X, origin.Z - hit.Z).Length();
            float pull = far2 / (60f + far2) / (above * above);
            return (hit.X + (origin.X - hit.X) * pull, hit.Z + (origin.Z - hit.Z) * pull);
        }
        if (t < 0 || t > 1000 || !finite)
        {
            var far = new Vector3(direction.X * 1000f, direction.Y * 1000f, direction.Z * 1000f);
            hit = new Vector3(origin.X + far.X, origin.Y + far.Y, origin.Z + far.Z);
        }
        float ox = (float)(hit.X * 60.0), oz = (float)(60.0 * hit.Z);
        float ddx = origin.X - hit.X, ddz = origin.Z - hit.Z;
        float d = (float)Math.Sqrt((float)((double)ddx * ddx + (double)ddz * ddz));
        float den = (float)(60.0 + d);
        float inv = (float)(1.0 / den);
        float sx = (float)((double)origin.X * d + ox);
        float sz = (float)(oz + (double)origin.Z * d);
        return ((float)((double)inv * sx), (float)((double)inv * sz));
    }
}
