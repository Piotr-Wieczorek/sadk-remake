using System.Runtime.CompilerServices;
using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// An inclusive rectangle of texels (<see cref="I0"/> ≤ <see cref="I1"/>, <see cref="J0"/> ≤ <see cref="J1"/>; empty
/// otherwise).
/// </summary>
public readonly record struct TexelRect(int I0, int J0, int I1, int J1)
{
    public static TexelRect Empty => new(0, 0, -1, -1);

    public bool IsEmpty => I0 > I1 || J0 > J1;

    public int Count => IsEmpty ? 0 : (I1 - I0 + 1) * (J1 - J0 + 1);

    public TexelRect Union(TexelRect o) =>
        IsEmpty ? o : o.IsEmpty ? this : new(Math.Min(I0, o.I0), Math.Min(J0, o.J0), Math.Max(I1, o.I1), Math.Max(J1, o.J1));

    public TexelRect Grow(int n) => IsEmpty ? this : new(I0 - n, J0 - n, I1 + n, J1 + n);

    public TexelRect Clamp(int width, int height) =>
        IsEmpty ? this : new(Math.Max(0, I0), Math.Max(0, J0), Math.Min(width - 1, I1), Math.Min(height - 1, J1));

    public bool Overlaps(TexelRect o) => !IsEmpty && !o.IsEmpty && I0 <= o.I1 && o.I0 <= I1 && J0 <= o.J1 && o.J0 <= J1;
}

/// <summary>
/// What a map object occludes of the ground around it (<see cref="GroundOcclusion"/>): a sphere of <see cref="Radius"/>
/// whose centre stands <see cref="Centre"/> above the ground at the Godot point (<see cref="X"/>, <see cref="Z"/>). The
/// height is relative to the ground, so an object that only follows a height change keeps its occluder.
/// </summary>
public readonly record struct Occluder(float X, float Z, float Radius, float Centre)
{
    /// <summary>
    /// The least height (world units) an object needs to occlude anything: lower ones (grass, flowers, plots) add none.
    /// </summary>
    public const float MinHeight = 0.75f;

    /// <summary>
    /// How much of its share of the sky an occluder takes (the remake's own, chosen by eye): a sphere over an object's box
    /// overstates a tapering tree, a crown lets sky through, and the darkening multiplies where objects stand together.
    /// </summary>
    public const float Opacity = 0.35f;

    /// <summary>
    /// The occluder of an object's world box standing on the ground at <paramref name="groundY"/>: the sphere over the
    /// box's middle with the radius of a circle of the box's footprint area (at most three quarters of its height above
    /// the ground, so a low, wide object is no dome reaching into the ground), its centre at half that height; null for an
    /// object lower than <see cref="MinHeight"/>. <paramref name="grown"/> (0..1) scales the height, for a building that
    /// is still rising.
    /// </summary>
    public static Occluder? Of(Aabb box, float groundY, float grown = 1)
    {
        float height = (box.End.Y - groundY) * Math.Clamp(grown, 0, 1);
        if (height < MinHeight) return null;
        float radius = MathF.Min(MathF.Sqrt(box.Size.X * box.Size.Z) / 2, height * 0.75f);
        if (radius <= 0.1f) return null;
        var mid = box.GetCenter();
        return new Occluder(mid.X, mid.Z, radius, height / 2);
    }

    /// <summary>
    /// Whether two occluders darken the ground alike to the eye: their places within <see cref="NearPlace"/> and their radius
    /// and height within <see cref="NearShare"/> of the larger. An object only set on the ground again keeps its occluder, and a
    /// growing tree or a sinking building composes its texels again in steps, not every tick (the layer keeps the occluder
    /// composed until the change passes the step).
    /// </summary>
    public bool Near(Occluder o) =>
        MathF.Abs(X - o.X) < NearPlace && MathF.Abs(Z - o.Z) < NearPlace
        && MathF.Abs(Radius - o.Radius) <= NearShare * MathF.Max(Radius, o.Radius) + 1e-3f
        && MathF.Abs(Centre - o.Centre) <= NearShare * MathF.Max(Centre, o.Centre) + 1e-3f;

    /// <summary>
    /// How far an occluder may move and still darken the ground alike (world units).
    /// </summary>
    public const float NearPlace = 0.05f;

    /// <summary>
    /// How much an occluder's radius or height may change and still darken the ground alike (a share of the larger).
    /// </summary>
    public const float NearShare = 0.08f;

    /// <summary>
    /// How far from its axis the occluder darkens the ground (world units): where the sphere's share of the sky falls
    /// under 2 % (<c>c r² / d³ = 0.02</c>), at least its radius. <see cref="Occlusion"/> fades to zero there.
    /// </summary>
    public float Reach => MathF.Max(Radius, MathF.Cbrt(50 * Centre * Radius * Radius));

    /// <summary>
    /// The share of the sky (cosine-weighted) the sphere takes from a ground point at the horizontal distance
    /// <paramref name="distance"/> from its axis: <c>c r² / d³</c> with <c>d</c> the distance to the centre (the solid angle
    /// <c>π r² / d²</c> times the cosine <c>c / d</c> over the hemisphere's <c>π</c>), 1 inside the sphere, faded out
    /// smoothly toward <see cref="Reach"/>, times <see cref="Opacity"/>.
    /// </summary>
    public float Occlusion(float distance)
    {
        float reach = Reach;
        if (distance >= reach) return 0;
        float d2 = distance * distance + Centre * Centre;
        float o = d2 <= Radius * Radius ? 1 : MathF.Min(1, Centre * Radius * Radius / (d2 * MathF.Sqrt(d2)));
        float f = 1 - distance * distance / (reach * reach);
        return o * f * f * Opacity;
    }
}

/// <summary>
/// The ground's ambient occlusion baked on the CPU (docs/remake/renderer.md §25 item 1; the remake's own, the original has
/// none): over the map's extent in Godot's x and z, <see cref="TexelsPerStep"/> texels per fine vertex step, two bytes per
/// texel (RG8): R the share of the sky a ground point sees with the map objects that occlude it (the ground and the streets
/// read it; a ground decal shows over it, renderer.md §13.1), G the share without them (the map objects read it at their foot, so no object darkens
/// itself). 255 is open sky.
/// <para>
/// The terrain's part is horizon-based (HBAO) on a grid of half the resolution (one height per fine vertex step, every
/// second texel): the drawn surface's heights (<see cref="MapGeometry.HeightAt"/>) are sampled there once, smoothed (the
/// ripple between the vertex rows hides no sky), and from every point <see cref="Directions"/> directions are walked out to
/// <see cref="Radius"/>, reading the heights bilinearly; the highest elevation seen in each direction raises the occlusion
/// above the tangent plane's elevation there, weighted by <c>1 − (r / R)²</c>. A plane, sloped or not, stays open;
/// valleys, creases and the foot of a slope are darker. The texels between are interpolated. The objects' part is
/// analytic: each <see cref="Occluder"/> is a sphere whose share of the sky is taken from the texels around it, multiplied
/// over every occluder.
/// </para>
/// <para>
/// Nothing here touches Godot's servers, so it runs on any thread. A height change samples the changed area again
/// (<see cref="SampleHeights"/>, on the main thread, where the surface is current) and computes the terrain's part of
/// every texel that reads it (<see cref="Reached"/>, <see cref="ComputeTerrain"/>); an object that appears or vanishes
/// composes only the texels within its <see cref="Occluder.Reach"/> (<see cref="Compose"/>). The texels outside a
/// computed window keep their values, so a window equals a whole bake there (tested).
/// </para>
/// </summary>
public sealed class GroundOcclusion
{
    /// <summary>
    /// Texels per fine vertex step (1.5 units in the shipped <c>graphics.xml</c>): 0.75 units, fine enough for an object's
    /// foot; the terrain's own occlusion is walked at every second texel.
    /// </summary>
    public const int TexelsPerStep = 2;

    /// <summary>
    /// The directions walked from each point.
    /// </summary>
    public const int Directions = 16;

    /// <summary>
    /// The heights read per direction, closer together near the point (quadratic spacing).
    /// </summary>
    public const int Steps = 12;

    /// <summary>
    /// How far the terrain occludes, in world units: a terrain block (4 cells), about a valley's half width.
    /// </summary>
    public const float DefaultRadius = 24;

    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// A texel's side in world units.
    /// </summary>
    public float Texel { get; }

    public float Radius { get; }

    /// <summary>
    /// The texels, row by row from the extent's smallest z, two bytes each (R with the objects, G the terrain alone).
    /// </summary>
    public byte[] Texels { get; }

    readonly float x0, z0;
    readonly Func<float, float, float> heightAt;
    // the terrain's grid (every second texel, at the even texels' centres): the drawn surface's heights, the same smoothed
    // for the walk, and the visibility walked there
    readonly int cw, ch;
    readonly float[] heights, smooth, walked;
    // the terrain's visibility per texel (0..1), interpolated from the walked grid
    readonly float[] terrain;
    // the walk: direction vectors, step distances in the grid's points, and the falloff weight of each step
    readonly (float X, float Z)[] directions = new (float, float)[Directions];
    readonly float[] stepPoints = new float[Steps], stepWeights = new float[Steps];

    /// <param name="x0">the extent's least Godot x</param>
    /// <param name="z0">the extent's least Godot z</param>
    /// <param name="x1">the extent's largest Godot x</param>
    /// <param name="z1">the extent's largest Godot z</param>
    /// <param name="texel">a texel's side in world units</param>
    /// <param name="heightAt">the ground's height at a Godot (x, z)</param>
    /// <param name="radius">how far the terrain occludes, in world units</param>
    public GroundOcclusion(float x0, float z0, float x1, float z1, float texel, Func<float, float, float> heightAt, float radius = DefaultRadius)
    {
        this.x0 = x0;
        this.z0 = z0;
        this.heightAt = heightAt;
        Texel = texel;
        Radius = radius;
        Width = Math.Max(4, (int)MathF.Ceiling((x1 - x0) / texel));
        Height = Math.Max(4, (int)MathF.Ceiling((z1 - z0) / texel));
        cw = (Width + 1) / 2;
        ch = (Height + 1) / 2;
        heights = new float[cw * ch];
        smooth = new float[cw * ch];
        walked = new float[cw * ch];
        Array.Fill(walked, 1f);
        terrain = new float[Width * Height];
        Array.Fill(terrain, 1f);
        Texels = new byte[Width * Height * 2];
        Array.Fill(Texels, (byte)255);
        for (int d = 0; d < Directions; d++)
        {
            // half a step turned, so no direction runs exactly along the grid's rows
            float a = (d + 0.5f) * MathF.Tau / Directions;
            directions[d] = (MathF.Cos(a), MathF.Sin(a));
        }
        float point = 2 * texel;
        for (int k = 0; k < Steps; k++)
        {
            float t = k / (float)(Steps - 1);
            float r = point + (radius - point) * t * t;
            stepPoints[k] = r / point;
            stepWeights[k] = 1 - r * r / (radius * radius);
        }
    }

    /// <summary>
    /// The occlusion of a map's drawn surface, its heights not sampled yet (<see cref="Bake"/>).
    /// </summary>
    public static GroundOcclusion For(MapGeometry g, float radius = DefaultRadius)
    {
        var (ex0, ex1, ez0, ez1) = g.Extent;
        return new GroundOcclusion(ex0, ez0, ex1, ez1, g.StepX / TexelsPerStep, g.HeightAt, radius);
    }

    /// <summary>
    /// The whole map: every height sampled, the terrain's occlusion computed and the objects composed in.
    /// </summary>
    public void Bake(IReadOnlyList<Occluder> occluders)
    {
        var all = All;
        SetHeights(all, SampleHeights(all, parallel: true));
        ComputeTerrain(all);
        Compose(all, occluders);
    }

    /// <summary>
    /// Every texel.
    /// </summary>
    public TexelRect All => new(0, 0, Width - 1, Height - 1);

    /// <summary>
    /// The texels whose centres lie in a Godot x, z box, grown by one texel (for the bilinear filter), clamped to the map.
    /// </summary>
    public TexelRect TexelsOf(float bx0, float bz0, float bx1, float bz1) =>
        new TexelRect((int)MathF.Floor((bx0 - x0) / Texel) - 1, (int)MathF.Floor((bz0 - z0) / Texel) - 1,
            (int)MathF.Ceiling((bx1 - x0) / Texel) + 1, (int)MathF.Ceiling((bz1 - z0) / Texel) + 1).Clamp(Width, Height);

    /// <summary>
    /// The texels an occluder darkens.
    /// </summary>
    public TexelRect TexelsOf(Occluder o)
    {
        float reach = o.Reach;
        return TexelsOf(o.X - reach, o.Z - reach, o.X + reach, o.Z + reach);
    }

    /// <summary>
    /// The binomial filter the walk's heights are smoothed with, per axis (9 taps over the grid's points, σ ≈ 1.4 points ≈ 2
    /// units): the ground's ripple from one vertex row to the next (the rows 1.3 units apart) is no shape a sky is hidden
    /// by, and the walk would alias it into stripes.
    /// </summary>
    static readonly float[] SmoothTaps = { 1 / 256f, 8 / 256f, 28 / 256f, 56 / 256f, 70 / 256f, 56 / 256f, 28 / 256f, 8 / 256f, 1 / 256f };
    const int SmoothReach = 4;

    /// <summary>
    /// The texels whose terrain occlusion reads a height sampled for <paramref name="r"/>: within the smoothing,
    /// <see cref="Radius"/> and the interpolation of it.
    /// </summary>
    public TexelRect Reached(TexelRect r) => r.Grow(2 * SmoothReach + (int)MathF.Ceiling(Radius / Texel) + 6).Clamp(Width, Height);

    // the terrain grid's points under a rectangle of texels
    TexelRect Points(TexelRect r) => new TexelRect(r.I0 / 2, r.J0 / 2, r.I1 / 2, r.J1 / 2).Clamp(cw, ch);

    /// <summary>
    /// The drawn surface's heights at the terrain grid's points under the texels of <paramref name="r"/>, row by row (on the
    /// thread where the surface is current; <see cref="SetHeights"/> puts them in).
    /// </summary>
    public float[] SampleHeights(TexelRect r, bool parallel = false)
    {
        var p = Points(r.Clamp(Width, Height));
        if (p.IsEmpty) return Array.Empty<float>();
        int w = p.I1 - p.I0 + 1;
        var values = new float[p.Count];
        void Row(int j)
        {
            float z = z0 + (2 * (p.J0 + j) + 0.5f) * Texel;
            for (int i = 0; i < w; i++) values[j * w + i] = heightAt(x0 + (2 * (p.I0 + i) + 0.5f) * Texel, z);
        }
        if (parallel) Parallel.For(0, p.J1 - p.J0 + 1, ParallelWork.Options, Row);
        else for (int j = 0; j <= p.J1 - p.J0; j++) Row(j);
        return values;
    }

    /// <summary>
    /// Puts heights sampled by <see cref="SampleHeights"/> for <paramref name="r"/> in.
    /// </summary>
    public void SetHeights(TexelRect r, float[] values)
    {
        var p = Points(r.Clamp(Width, Height));
        if (p.IsEmpty) return;
        int w = p.I1 - p.I0 + 1;
        for (int j = p.J0; j <= p.J1; j++) Array.Copy(values, (j - p.J0) * w, heights, j * cw + p.I0, w);
    }

    /// <summary>
    /// The terrain's occlusion of the texels of <paramref name="r"/> from the heights in place: the heights smoothed under
    /// <paramref name="r"/> (outside it they must be current), the walk from the grid's points under and next to it, and the
    /// texels interpolated between those points.
    /// </summary>
    public void ComputeTerrain(TexelRect r)
    {
        r = r.Clamp(Width, Height);
        if (r.IsEmpty) return;
        var p = Points(r);
        Smooth(p);
        var walk = p.Grow(1).Clamp(cw, ch);
        Parallel.For(walk.J0, walk.J1 + 1, ParallelWork.Options, j =>
        {
            for (int i = walk.I0; i <= walk.I1; i++) walked[j * cw + i] = Walk(i, j);
        });
        // texel (i, j) lies at point (i / 2, j / 2): between the points around it (clamped past the last)
        Parallel.For(r.J0, r.J1 + 1, ParallelWork.Options, j =>
        {
            int ja = j / 2, jb = Math.Min(ja + 1, ch - 1);
            float v = (j & 1) / 2f;
            for (int i = r.I0; i <= r.I1; i++)
            {
                int ia = i / 2, ib = Math.Min(ia + 1, cw - 1);
                float u = (i & 1) / 2f;
                float a = walked[ja * cw + ia] + (walked[ja * cw + ib] - walked[ja * cw + ia]) * u;
                float b = walked[jb * cw + ia] + (walked[jb * cw + ib] - walked[jb * cw + ia]) * u;
                terrain[j * Width + i] = a + (b - a) * v;
            }
        });
    }

    // the walk's heights over the points p: the binomial filter along x into a band, then along z (clamped at the sides)
    void Smooth(TexelRect p)
    {
        int j0 = Math.Max(0, p.J0 - SmoothReach), j1 = Math.Min(ch - 1, p.J1 + SmoothReach);
        int w = p.I1 - p.I0 + 1;
        var rows = new float[(j1 - j0 + 1) * w];
        Parallel.For(j0, j1 + 1, ParallelWork.Options, j =>
        {
            for (int i = p.I0; i <= p.I1; i++)
            {
                float sum = 0;
                for (int t = -SmoothReach; t <= SmoothReach; t++)
                    sum += SmoothTaps[t + SmoothReach] * heights[j * cw + Math.Clamp(i + t, 0, cw - 1)];
                rows[(j - j0) * w + i - p.I0] = sum;
            }
        });
        Parallel.For(p.J0, p.J1 + 1, ParallelWork.Options, j =>
        {
            for (int i = p.I0; i <= p.I1; i++)
            {
                float sum = 0;
                for (int t = -SmoothReach; t <= SmoothReach; t++)
                    sum += SmoothTaps[t + SmoothReach] * rows[(Math.Clamp(j + t, 0, ch - 1) - j0) * w + i - p.I0];
                smooth[j * cw + i] = sum;
            }
        });
    }

    // HBAO at one point of the grid: per direction the rise of the horizon above the tangent plane, weighted by distance
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    float Walk(int i, int j)
    {
        float point = 2 * Texel;
        float h0 = smooth[j * cw + i];
        // the surface's slope from the neighbouring points (one-sided at the map's sides)
        int il = Math.Max(0, i - 1), ir = Math.Min(cw - 1, i + 1), jd = Math.Max(0, j - 1), ju = Math.Min(ch - 1, j + 1);
        float gx = (smooth[j * cw + ir] - smooth[j * cw + il]) / (Math.Max(1, ir - il) * point);
        float gz = (smooth[ju * cw + i] - smooth[jd * cw + i]) / (Math.Max(1, ju - jd) * point);
        float occlusion = 0;
        for (int d = 0; d < Directions; d++)
        {
            var (dx, dz) = directions[d];
            float slope = gx * dx + gz * dz;
            float horizon = slope / MathF.Sqrt(1 + slope * slope);
            for (int k = 0; k < Steps; k++)
            {
                float s = stepPoints[k];
                float r = s * point;
                float dh = SmoothAt(i + dx * s, j + dz * s) - h0;
                float sin = dh / MathF.Sqrt(dh * dh + r * r);
                if (sin <= horizon) continue;
                occlusion += (sin - horizon) * stepWeights[k];
                horizon = sin;
            }
        }
        return Math.Clamp(1 - occlusion / Directions, 0, 1);
    }

    // the smoothed heights read bilinearly at grid coordinates (points at whole numbers), clamped to the map
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    float SmoothAt(float fi, float fj)
    {
        fi = Math.Clamp(fi, 0, cw - 1);
        fj = Math.Clamp(fj, 0, ch - 1);
        int i = Math.Min((int)fi, cw - 2), j = Math.Min((int)fj, ch - 2);
        float u = fi - i, v = fj - j;
        int o = j * cw + i;
        float a = smooth[o] + (smooth[o + 1] - smooth[o]) * u;
        float b = smooth[o + cw] + (smooth[o + cw + 1] - smooth[o + cw]) * u;
        return a + (b - a) * v;
    }

    /// <summary>
    /// The texels of <paramref name="r"/> written from the terrain's occlusion in place and the occluders that reach them
    /// (the others are skipped): G the terrain's, R the terrain's times each occluder's share left open. With no occluders
    /// R equals G.
    /// </summary>
    public void Compose(TexelRect r, IReadOnlyList<Occluder> occluders)
    {
        r = r.Clamp(Width, Height);
        if (r.IsEmpty) return;
        var reaching = new List<(Occluder O, TexelRect Box)>();
        foreach (var o in occluders)
        {
            var box = TexelsOf(o);
            if (box.Overlaps(r)) reaching.Add((o, box));
        }
        // bands of rows in parallel, each with the occluders that reach it
        const int Band = 16;
        int bands = (r.J1 - r.J0) / Band + 1;
        Parallel.For(0, bands, ParallelWork.Options, b =>
        {
            int j0 = r.J0 + b * Band, j1 = Math.Min(r.J1, j0 + Band - 1);
            int w = r.I1 - r.I0 + 1;
            var open = new float[w * (j1 - j0 + 1)];
            Array.Fill(open, 1f);
            var band = new TexelRect(r.I0, j0, r.I1, j1);
            foreach (var (o, box) in reaching)
            {
                if (!box.Overlaps(band)) continue;
                int ia = Math.Max(box.I0, band.I0), ib = Math.Min(box.I1, band.I1);
                int ja = Math.Max(box.J0, band.J0), jb = Math.Min(box.J1, band.J1);
                for (int j = ja; j <= jb; j++)
                {
                    float dz = z0 + (j + 0.5f) * Texel - o.Z;
                    for (int i = ia; i <= ib; i++)
                    {
                        float dx = x0 + (i + 0.5f) * Texel - o.X;
                        float occ = o.Occlusion(MathF.Sqrt(dx * dx + dz * dz));
                        if (occ > 0) open[(j - j0) * w + i - r.I0] *= 1 - occ;
                    }
                }
            }
            for (int j = j0; j <= j1; j++)
                for (int i = r.I0; i <= r.I1; i++)
                {
                    float t = terrain[j * Width + i];
                    int o = (j * Width + i) * 2;
                    Texels[o] = ToByte(t * open[(j - j0) * w + i - r.I0]);
                    Texels[o + 1] = ToByte(t);
                }
        });
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255);

    /// <summary>
    /// The shader's lookup: u = x · a + b, v = z · c + d in Godot's axes (texel centres at half texels).
    /// </summary>
    public Vector4 Mapping => new(1f / (Width * Texel), -x0 / (Width * Texel), 1f / (Height * Texel), -z0 / (Height * Texel));

    /// <summary>
    /// The texels as an RG8 image with mipmaps (a copy: a later compose does not change it).
    /// </summary>
    public Image ToImage()
    {
        var image = Image.CreateFromData(Width, Height, false, Image.Format.Rg8, (byte[])Texels.Clone());
        image.GenerateMipmaps();
        return image;
    }
}
