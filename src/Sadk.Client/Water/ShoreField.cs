using Godot;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering;

/// <summary>
/// The refined water's distance to the shore (docs/remake/renderer.md §25; the remake's own, the original has no foam): over
/// the map's extent in Godot's x and z, <see cref="TexelsPerCell"/> texels per cell step, the distance in world units from
/// each water texel to the nearest land texel (land: the drawn surface at or above the water level,
/// <see cref="MapGeometry.HeightAt"/>), divided by <see cref="MaxDistance"/> and clamped to 1, as R8. Baked on the CPU once
/// per map, so the GPU only samples it; a height change computes only the window it can reach. The distance is exact
/// (the squared Euclidean distance transform of Felzenszwalb and Huttenlocher, separable over rows and columns).
/// </summary>
public sealed class ShoreField
{
    /// <summary>
    /// Texels per cell step: fine enough that the foam band shows no staircase of the cell grid.
    /// </summary>
    public const int TexelsPerCell = 4;

    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// The distance that maps to 1 (beyond it everything is open water), in world units.
    /// </summary>
    public float MaxDistance { get; }

    /// <summary>
    /// The texels, row by row from the extent's smallest z, one byte each.
    /// </summary>
    public byte[] Bytes { get; }

    readonly float x0, z0, texel;

    ShoreField(MapGeometry g, float maxDistance)
    {
        var (ex0, ex1, ez0, ez1) = g.Extent;
        texel = g.StepX / TexelsPerCell;
        x0 = ex0;
        z0 = ez0;
        Width = Math.Max(1, (int)MathF.Ceiling((ex1 - ex0) / texel));
        Height = Math.Max(1, (int)MathF.Ceiling((ez1 - ez0) / texel));
        MaxDistance = maxDistance;
        Bytes = new byte[Width * Height];
    }

    /// <summary>
    /// The whole field of a map; <paramref name="maxDistance"/> in world units.
    /// </summary>
    public static ShoreField Build(MapGeometry g, float maxDistance)
    {
        var f = new ShoreField(g, maxDistance);
        f.Compute(g, 0, 0, f.Width - 1, f.Height - 1, 0);
        return f;
    }

    /// <summary>
    /// The field again where heights changed inside a Godot x, z rectangle: the texels within the reach of
    /// <see cref="MaxDistance"/> are recomputed from a window that reaches that far beyond them, so they stay exact. Returns
    /// the window (inclusive texels; the changed texels lie in it), null when the rectangle misses the field.
    /// </summary>
    public (int X0, int Y0, int X1, int Y1)? Update(MapGeometry g, float rx0, float rz0, float rx1, float rz1)
    {
        int reach = (int)MathF.Ceiling(MaxDistance / texel) + 1;
        int tx0 = Math.Max(0, (int)MathF.Floor((rx0 - x0) / texel) - reach), tx1 = Math.Min(Width - 1, (int)MathF.Ceiling((rx1 - x0) / texel) + reach);
        int tz0 = Math.Max(0, (int)MathF.Floor((rz0 - z0) / texel) - reach), tz1 = Math.Min(Height - 1, (int)MathF.Ceiling((rz1 - z0) / texel) + reach);
        if (tx0 > tx1 || tz0 > tz1) return null;
        Compute(g, tx0, tz0, tx1, tz1, reach);
        return (tx0, tz0, tx1, tz1);
    }

    /// <summary>
    /// The shader's lookup: u = x · a + b, v = z · c + d in Godot's axes, sampling texel centres.
    /// </summary>
    public Vector4 Mapping => new(1f / (Width * texel), -x0 / (Width * texel), 1f / (Height * texel), -z0 / (Height * texel));

    // the window tx0..tx1, tz0..tz1 with its land mask, its distance transform, and the texels at least `margin` inside the
    // window's sides that are not the map's sides written (the rest of the window only lends its land)
    void Compute(MapGeometry g, int tx0, int tz0, int tx1, int tz1, int margin)
    {
        int w = tx1 - tx0 + 1, h = tz1 - tz0 + 1;
        const float Far = 1e20f;
        var d = new float[w * h];
        float water = g.WaterY;
        Parallel.For(0, h, ParallelWork.Options, j =>
        {
            float z = z0 + (tz0 + j + 0.5f) * texel;
            for (int i = 0; i < w; i++)
                d[j * w + i] = g.HeightAt(x0 + (tx0 + i + 0.5f) * texel, z) >= water ? 0 : Far;
        });
        // rows, then columns (squared distances in texels)
        Parallel.For(0, h, ParallelWork.Options, j =>
        {
            var line = new float[w];
            Array.Copy(d, j * w, line, 0, w);
            var o = Transform(line);
            Array.Copy(o, 0, d, j * w, w);
        });
        Parallel.For(0, w, ParallelWork.Options, i =>
        {
            var line = new float[h];
            for (int j = 0; j < h; j++) line[j] = d[j * w + i];
            var o = Transform(line);
            for (int j = 0; j < h; j++) d[j * w + i] = o[j];
        });
        int ix0 = tx0 == 0 ? 0 : margin, ix1 = tx1 == Width - 1 ? w - 1 : w - 1 - margin;
        int iz0 = tz0 == 0 ? 0 : margin, iz1 = tz1 == Height - 1 ? h - 1 : h - 1 - margin;
        for (int j = iz0; j <= iz1; j++)
            for (int i = ix0; i <= ix1; i++)
            {
                float dist = MathF.Sqrt(d[j * w + i]) * texel;
                Bytes[(tz0 + j) * Width + tx0 + i] = (byte)Math.Clamp((int)MathF.Round(dist / MaxDistance * 255), 0, 255);
            }
    }

    /// <summary>
    /// The 1D squared distance transform of a sampled function (the lower envelope of parabolas): for every q the least
    /// <c>(q - p)² + f[p]</c>; a value of 1e20 or more is "no sample" (an all-empty line stays empty).
    /// </summary>
    public static float[] Transform(float[] f)
    {
        int n = f.Length;
        var o = new float[n];
        var v = new int[n];
        var z = new float[n + 1];
        int k = -1;
        for (int q = 0; q < n; q++)
        {
            if (f[q] >= 1e20f) continue;
            if (k < 0) { k = 0; v[0] = q; z[0] = float.NegativeInfinity; z[1] = float.PositiveInfinity; continue; }
            float s;
            while (true)
            {
                int p = v[k];
                s = ((f[q] + q * (float)q) - (f[p] + p * (float)p)) / (2f * (q - p));
                if (s > z[k] || k == 0) break;
                k--;
            }
            if (s <= z[k]) { v[k] = q; z[k + 1] = float.PositiveInfinity; continue; }
            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = float.PositiveInfinity;
        }
        if (k < 0)
        {
            Array.Fill(o, 1e20f);
            return o;
        }
        int r = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[r + 1] < q) r++;
            float dq = q - v[r];
            o[q] = dq * dq + f[v[r]];
        }
        return o;
    }
}
