namespace Sadk.Formats.Images;

/// <summary>
/// A ground texture's relief as maps (docs/remake/renderer.md §25 item 3; map-editor.md §4.4): a height field integrated from a normal
/// map, normals derived from a height field, the depth map of parallax from a height field, and a height field taken from a picture
/// when neither map is given. The method is the trial's of renderer.md §25 item 3 (<c>tools/terrain-normals/rebuild_normals.py</c>):
/// <list type="bullet">
/// <item><description><b>Integrating</b> a normal map (Frankot-Chellappa, periodic, since a ground texture tiles): the slopes
/// <c>p = -x / z</c>, <c>q = -s · y / z</c> (z at least 0.2) are integrated in the frequency domain, for both senses <c>s</c> of
/// the green channel; the one whose height gives the map's normals back the better (the mean correlation of x and y) is
/// taken.</description></item>
/// <item><description><b>Normals</b> of a height field: central differences with wrap-around, <c>(-dx, -s · dy, 1)</c> made unit
/// length, times a strength.</description></item>
/// <item><description><b>Depth</b> for parallax: the height field high-passed (features larger than a sixteenth of the tile
/// left out, a Gaussian in the frequency domain) and spread over its 2nd to 98th percentile into 0 .. 1, 1 the top.</description></item>
/// <item><description><b>From a picture</b>: its luminance as the height (weaker: a picture holds colour, not shape), high-passed
/// the same way.</description></item>
/// </list>
/// The sides must be powers of two (the transform's). The arithmetic is double precision and sequential, so the same input gives
/// the same maps on the same machine; what is stored is the result, never computed again from it. A height field is
/// <c>float[height * width]</c>, row by row.
/// </summary>
public static class ReliefMaps
{
    /// <summary>
    /// The light low-pass against an 8-bit or 4-bit map's steps (the trial's <c>SIGMA</c>, in texels).
    /// </summary>
    public static double StepSmoothing { get; set; } = 0.6;

    /// <summary>
    /// The share of the tile above which features are left out of the depth (the trial's sixteenth).
    /// </summary>
    public static double DepthHighPass { get; set; } = 1.0 / 16;

    /// <summary>
    /// Whether a side is a power of two (and at least 1).
    /// </summary>
    public static bool IsPowerOfTwo(int n) => n > 0 && (n & (n - 1)) == 0;

    /// <summary>
    /// The height field of a normal map (x in red, y in green, z in blue or rebuilt from x and y when <paramref name="rebuildZ"/>),
    /// and the sense of its green channel (+1 or -1) that integrates the better.
    /// </summary>
    public static (float[] Height, int Green) HeightFromNormals(RgbaImage normal, bool rebuildZ = false)
    {
        int w = normal.Width, h = normal.Height;
        Require(w, h);
        var nx = new double[w * h];
        var ny = new double[w * h];
        var nz = new double[w * h];
        var px = normal.Pixels;
        for (int i = 0; i < w * h; i++)
        {
            double x = px[i * 4] / 255.0 * 2 - 1, y = px[i * 4 + 1] / 255.0 * 2 - 1;
            double z = rebuildZ ? Math.Sqrt(Math.Max(0, 1 - x * x - y * y)) : px[i * 4 + 2] / 255.0 * 2 - 1;
            nx[i] = x; ny[i] = y; nz[i] = z;
        }
        (double Score, int Green, Complex[] Spectrum)? best = null;
        foreach (int green in new[] { 1, -1 })
        {
            var spectrum = Integrate(nx, ny, nz, w, h, green);
            var height = Real(Inverse(Copy(spectrum), w, h));
            var (rx, ry) = Slopes(height, w, h, green, 1);
            double score = (Correlation(rx, nx) + Correlation(ry, ny)) / 2;
            if (best is null || score > best.Value.Score) best = (score, green, spectrum);
        }
        var smoothed = Real(Inverse(LowPass(best!.Value.Spectrum, w, h, StepSmoothing), w, h));
        return (ToFloat(smoothed), best.Value.Green);
    }

    /// <summary>
    /// The height field of a picture: its luminance (Rec. 601 weights) high-passed as the depth is, 0 .. 1.
    /// </summary>
    public static float[] HeightFromPicture(RgbaImage picture)
    {
        int w = picture.Width, h = picture.Height;
        Require(w, h);
        var lum = new double[w * h];
        var px = picture.Pixels;
        for (int i = 0; i < w * h; i++) lum[i] = (0.299 * px[i * 4] + 0.587 * px[i * 4 + 1] + 0.114 * px[i * 4 + 2]) / 255.0;
        return ToFloat(Spread(HighPass(lum, w, h)));
    }

    /// <summary>
    /// The height field of a depth map (its red, 1 the top).
    /// </summary>
    public static float[] HeightFromDepth(RgbaImage depth)
    {
        var o = new float[depth.Width * depth.Height];
        for (int i = 0; i < o.Length; i++) o[i] = depth.Pixels[i * 4] / 255f;
        return o;
    }

    /// <summary>
    /// The normal map of a height field: x, y and z in red, green and blue (each <c>n · 0.5 + 0.5</c>), alpha 255.
    /// </summary>
    /// <param name="height">the field, row by row</param>
    /// <param name="width">its width</param>
    /// <param name="heightCount">its height (rows)</param>
    /// <param name="strength">how strongly the height's slopes tilt the normals (texels of height per texel of run)</param>
    /// <param name="green">the sense of the green channel (+1 or -1), as <see cref="HeightFromNormals"/> found it</param>
    public static RgbaImage Normals(float[] height, int width, int heightCount, double strength, int green = 1)
    {
        var field = new double[height.Length];
        for (int i = 0; i < field.Length; i++) field[i] = height[i];
        var (dx, dy) = Slopes(field, width, heightCount, green, strength);
        var img = new RgbaImage(width, heightCount);
        for (int i = 0; i < field.Length; i++)
        {
            double x = dx[i], y = dy[i], z = 1;
            double l = Math.Sqrt(x * x + y * y + z * z);
            img.Pixels[i * 4] = Byte(x / l * 0.5 + 0.5);
            img.Pixels[i * 4 + 1] = Byte(y / l * 0.5 + 0.5);
            img.Pixels[i * 4 + 2] = Byte(z / l * 0.5 + 0.5);
            img.Pixels[i * 4 + 3] = 255;
        }
        return img;
    }

    /// <summary>
    /// The depth map of a height field for parallax: high-passed and spread over its 2nd to 98th percentile, 0 .. 1 in red (1 the
    /// top), green and blue the same, alpha 255.
    /// </summary>
    public static RgbaImage Depth(float[] height, int width, int heightCount)
    {
        Require(width, heightCount);
        var field = new double[height.Length];
        for (int i = 0; i < field.Length; i++) field[i] = height[i];
        var spread = Spread(HighPass(field, width, heightCount));
        var img = new RgbaImage(width, heightCount);
        for (int i = 0; i < spread.Length; i++)
        {
            byte v = Byte(spread[i]);
            img.Pixels[i * 4] = img.Pixels[i * 4 + 1] = img.Pixels[i * 4 + 2] = v;
            img.Pixels[i * 4 + 3] = 255;
        }
        return img;
    }

    /// <summary>
    /// The levels below a normal map, each from the one above by the box filter and made unit length again (a normal map's mips
    /// keep unit normals; the trial's <c>mips</c>).
    /// </summary>
    public static List<RgbaImage> NormalLevels(RgbaImage top)
    {
        var levels = new List<RgbaImage>();
        for (var cur = top; cur.Width > 1 || cur.Height > 1;)
        {
            var next = MipChain.Downsample(cur);
            var p = next.Pixels;
            for (int i = 0; i < next.Width * next.Height; i++)
            {
                double x = p[i * 4] / 255.0 * 2 - 1, y = p[i * 4 + 1] / 255.0 * 2 - 1, z = p[i * 4 + 2] / 255.0 * 2 - 1;
                double l = Math.Sqrt(x * x + y * y + z * z);
                if (l < 1e-6) continue;
                p[i * 4] = Byte(x / l * 0.5 + 0.5);
                p[i * 4 + 1] = Byte(y / l * 0.5 + 0.5);
                p[i * 4 + 2] = Byte(z / l * 0.5 + 0.5);
            }
            levels.Add(next);
            cur = next;
        }
        return levels;
    }

    static void Require(int w, int h)
    {
        if (!IsPowerOfTwo(w) || !IsPowerOfTwo(h)) throw new ArgumentException($"a relief map's sides must be powers of two, not {w} x {h}");
    }

    static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255, MidpointRounding.AwayFromZero), 0, 255);

    static float[] ToFloat(double[] v)
    {
        var o = new float[v.Length];
        for (int i = 0; i < v.Length; i++) o[i] = (float)v[i];
        return o;
    }

    // the slopes the field makes, as a normal's x and y before they are made unit length: (-dx, -green · dy) · strength
    static (double[] X, double[] Y) Slopes(double[] f, int w, int h, int green, double strength)
    {
        var x = new double[w * h];
        var y = new double[w * h];
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                int i = r * w + c;
                double dx = (f[r * w + (c + 1) % w] - f[r * w + (c + w - 1) % w]) / 2 * strength;
                double dy = (f[(r + 1) % h * w + c] - f[(r + h - 1) % h * w + c]) / 2 * strength;
                x[i] = -dx;
                y[i] = -green * dy;
            }
        return (x, y);
    }

    static double Correlation(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double da = a[i] - ma, db = b[i] - mb;
            ab += da * db; aa += da * da; bb += db * db;
        }
        return aa < 1e-12 || bb < 1e-12 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    // the field spread over its 2nd .. 98th percentile into 0 .. 1 (numpy's linear percentile)
    static double[] Spread(double[] f)
    {
        var sorted = (double[])f.Clone();
        Array.Sort(sorted);
        double Percentile(double p)
        {
            double at = p * (sorted.Length - 1);
            int i = (int)Math.Floor(at);
            return i + 1 < sorted.Length ? sorted[i] + (sorted[i + 1] - sorted[i]) * (at - i) : sorted[i];
        }
        double lo = Percentile(0.02), hi = Percentile(0.98);
        var o = new double[f.Length];
        double range = hi - lo;
        for (int i = 0; i < f.Length; i++) o[i] = range < 1e-12 ? 0.5 : Math.Clamp((f[i] - lo) / range, 0, 1);
        return o;
    }

    // the field less its features larger than DepthHighPass of the tile
    static double[] HighPass(double[] f, int w, int h)
    {
        var spectrum = Forward(FromReal(f), w, h);
        var low = Real(Inverse(LowPass(Copy(spectrum), w, h, Math.Max(w, h) * DepthHighPass), w, h));
        var o = new double[f.Length];
        for (int i = 0; i < f.Length; i++) o[i] = f[i] - low[i];
        return o;
    }

    // ── The transform ────────────────────────────────────────────────────────────────────────────────────────────────

    readonly record struct Complex(double Re, double Im)
    {
        public static Complex operator +(Complex a, Complex b) => new(a.Re + b.Re, a.Im + b.Im);
        public static Complex operator -(Complex a, Complex b) => new(a.Re - b.Re, a.Im - b.Im);
        public static Complex operator *(Complex a, Complex b) => new(a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re);
        public static Complex operator *(Complex a, double s) => new(a.Re * s, a.Im * s);
    }

    // the frequency of index k of n samples, in cycles per sample (numpy's fftfreq)
    static double Frequency(int k, int n) => (k < (n + 1) / 2 ? k : k - n) / (double)n;

    // the slopes' spectrum integrated: H = (-i u P - i v Q) / (u² + v²), H(0) = 0
    static Complex[] Integrate(double[] nx, double[] ny, double[] nz, int w, int h, int green)
    {
        var p = new double[w * h];
        var q = new double[w * h];
        for (int i = 0; i < p.Length; i++)
        {
            double z = Math.Max(nz[i], 0.2);
            p[i] = -nx[i] / z;
            q[i] = -green * ny[i] / z;
        }
        var P = Forward(FromReal(p), w, h);
        var Q = Forward(FromReal(q), w, h);
        var H = new Complex[w * h];
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                double u = Frequency(c, w) * 2 * Math.PI, v = Frequency(r, h) * 2 * Math.PI;
                double den = u * u + v * v;
                int i = r * w + c;
                if (den == 0) { H[i] = default; continue; }
                // -i u P - i v Q = (u P.Im + v Q.Im) + i (-u P.Re - v Q.Re)
                H[i] = new Complex((u * P[i].Im + v * Q[i].Im) / den, (-u * P[i].Re - v * Q[i].Re) / den);
            }
        return H;
    }

    // a Gaussian low-pass of sigma texels: exp(-2 (π σ)² (u² + v²)), u and v in cycles per texel
    static Complex[] LowPass(Complex[] spectrum, int w, int h, double sigma)
    {
        double k = -2 * Math.PI * Math.PI * sigma * sigma;
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                double u = Frequency(c, w), v = Frequency(r, h);
                spectrum[r * w + c] *= Math.Exp(k * (u * u + v * v));
            }
        return spectrum;
    }

    static Complex[] FromReal(double[] f)
    {
        var o = new Complex[f.Length];
        for (int i = 0; i < f.Length; i++) o[i] = new Complex(f[i], 0);
        return o;
    }

    static Complex[] Copy(Complex[] a) => (Complex[])a.Clone();

    static double[] Real(Complex[] a)
    {
        var o = new double[a.Length];
        for (int i = 0; i < a.Length; i++) o[i] = a[i].Re;
        return o;
    }

    static Complex[] Forward(Complex[] a, int w, int h) => Transform2(a, w, h, inverse: false);

    static Complex[] Inverse(Complex[] a, int w, int h) => Transform2(a, w, h, inverse: true);

    // the 2D transform in place: rows, then columns; the inverse divided by w · h
    static Complex[] Transform2(Complex[] a, int w, int h, bool inverse)
    {
        var row = new Complex[w];
        var rowTurns = Turns(w, inverse);
        for (int r = 0; r < h; r++)
        {
            Array.Copy(a, r * w, row, 0, w);
            Transform(row, rowTurns);
            Array.Copy(row, 0, a, r * w, w);
        }
        var col = new Complex[h];
        var colTurns = Turns(h, inverse);
        for (int c = 0; c < w; c++)
        {
            for (int r = 0; r < h; r++) col[r] = a[r * w + c];
            Transform(col, colTurns);
            for (int r = 0; r < h; r++) a[r * w + c] = col[r];
        }
        if (inverse)
        {
            double s = 1.0 / (w * h);
            for (int i = 0; i < a.Length; i++) a[i] *= s;
        }
        return a;
    }

    // e^{∓2πi k/n} for k below n / 2 (the forward transform's sign is minus)
    static Complex[] Turns(int n, bool inverse)
    {
        var t = new Complex[Math.Max(1, n / 2)];
        for (int k = 0; k < t.Length; k++)
        {
            double angle = 2 * Math.PI * k / n * (inverse ? 1 : -1);
            t[k] = new Complex(Math.Cos(angle), Math.Sin(angle));
        }
        return t;
    }

    // the iterative radix-2 transform of a power-of-two length, in place, with the length's turns
    static void Transform(Complex[] a, Complex[] turns)
    {
        int n = a.Length;
        if (n <= 1) return;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len / 2, stride = n / len;
            for (int start = 0; start < n; start += len)
                for (int k = 0; k < half; k++)
                {
                    var even = a[start + k];
                    var odd = a[start + k + half] * turns[k * stride];
                    a[start + k] = even + odd;
                    a[start + k + half] = even - odd;
                }
        }
    }
}
