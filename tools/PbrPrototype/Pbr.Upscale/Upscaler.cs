using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Pbr.Core;

namespace Pbr.Upscale;

/// <summary>
/// Runs a 1x3xHxW image-to-image ONNX model in tiles with feathered seams. The host chooses the runtime (CPU, DirectML, ...)
/// through <paramref name="configure"/>; this library uses only ONNX Runtime's managed API.
/// <para><b>Abandoned</b> (2026-12-17): the AI upscale is far too slow to ship (README "Abandoned: AI upscaling"). Kept for reference; do not build on it.</para>
/// </summary>
public sealed class Upscaler(byte[] model, Action<SessionOptions>? configure = null, int scale = 4) : IDisposable
{
    readonly InferenceSession session = Create(model, configure);
    public int Scale { get; } = scale;
    /// <summary>The model's input name (any .onnx a user drops in may name it differently) and its declared shape (-1 = dynamic).</summary>
    public string InputName => session.InputMetadata.Keys.First();
    public int[] InputShape => session.InputMetadata.Values.First().Dimensions;
    /// <summary>3 for RGB models, 4 for models that take and give RGBA.</summary>
    public int ModelChannels => InputShape.Length > 1 && InputShape[1] > 0 ? InputShape[1] : 3;
    public int TileSize { get; set; } = 256;
    public int Overlap { get; set; } = 32;

    static InferenceSession Create(byte[] model, Action<SessionOptions>? configure)
    {
        var o = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        configure?.Invoke(o);
        return new InferenceSession(model, o);
    }

    public void Dispose() => session.Dispose();

    /// <summary>Upscales <see cref="ModelChannels"/> planes (values fed as they are, 0..1). With <paramref name="wrap"/> the input is wrap-padded so the result still tiles.</summary>
    public float[][] Run(float[][] rgb, int w, int h, bool wrap = false, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        int nc = rgb.Length;
        int pad = wrap ? Overlap : 0;
        int pw = w + 2 * pad, ph = h + 2 * pad;
        var src = new float[nc][];
        for (int c = 0; c < nc; c++)
        {
            src[c] = new float[pw * ph];
            for (int y = 0; y < ph; y++)
                for (int x = 0; x < pw; x++)
                    src[c][y * pw + x] = rgb[c][((y - pad + h) % h) * w + ((x - pad + w) % w)];
        }
        while (true)
        {
            try
            {
                var full = RunTiled(src, pw, ph, progress, ct);
                if (pad == 0) return full;
                int s = Scale, ow = w * s, oh = h * s, fw = pw * s;
                var o = new float[nc][];
                for (int c = 0; c < nc; c++)
                {
                    o[c] = new float[ow * oh];
                    for (int y = 0; y < oh; y++) Array.Copy(full[c], (y + pad * s) * fw + pad * s, o[c], y * ow, ow);
                }
                return o;
            }
            catch (OnnxRuntimeException) when (TileSize > 64)
            {
                TileSize /= 2; // out of memory: halve the tile
            }
        }
    }

    float[][] RunTiled(float[][] src, int w, int h, IProgress<double>? progress, CancellationToken ct)
    {
        int s = Scale, ow = w * s, oh = h * s;
        int tile = Math.Min(TileSize, Math.Max(w, h)), ov = Overlap;
        int nc = src.Length;
        var acc = new float[nc][];
        for (int c = 0; c < nc; c++) acc[c] = new float[ow * oh];
        var wsum = new float[ow * oh];
        var xs = Starts(w, tile, ov);
        var ys = Starts(h, tile, ov);
        int done = 0, total = xs.Count * ys.Count;
        foreach (int ty in ys)
            foreach (int tx in xs)
            {
                ct.ThrowIfCancellationRequested();
                int tw = Math.Min(tile, w - tx), th = Math.Min(tile, h - ty);
                var input = new DenseTensor<float>([1, nc, th, tw]);
                for (int c = 0; c < nc; c++)
                    for (int y = 0; y < th; y++)
                        for (int x = 0; x < tw; x++)
                            input[0, c, y, x] = src[c][(ty + y) * w + tx + x];
                using var results = session.Run([NamedOnnxValue.CreateFromTensor(InputName, input)]);
                var outT = results.First().AsTensor<float>();
                int otw = tw * s, oth = th * s;
                for (int y = 0; y < oth; y++)
                {
                    float wy = Feather(y, oth, ty > 0, ty + th < h, ov * s);
                    for (int x = 0; x < otw; x++)
                    {
                        float wt = wy * Feather(x, otw, tx > 0, tx + tw < w, ov * s);
                        int i = (ty * s + y) * ow + tx * s + x;
                        for (int c = 0; c < nc; c++) acc[c][i] += wt * outT[0, c, y, x];
                        wsum[i] += wt;
                    }
                }
                progress?.Report(++done / (double)total);
            }
        for (int i = 0; i < wsum.Length; i++)
            for (int c = 0; c < nc; c++) acc[c][i] = Math.Clamp(acc[c][i] / wsum[i], 0, 1);
        return acc;
    }

    static List<int> Starts(int n, int tile, int ov)
    {
        var l = new List<int>();
        if (tile >= n) { l.Add(0); return l; }
        for (int p = 0; ; p += tile - 2 * ov)
        {
            if (p + tile >= n) { l.Add(n - tile); break; }
            l.Add(p);
        }
        return l;
    }

    /// <summary>A linear ramp over the overlap at a tile side shared with a neighbour; 1 at the image's own edges.</summary>
    static float Feather(int i, int n, bool lowNeighbour, bool highNeighbour, int ramp)
    {
        float wt = 1;
        if (lowNeighbour) wt = Math.Min(wt, (i + 0.5f) / ramp);
        if (highNeighbour) wt = Math.Min(wt, (n - i - 0.5f) / ramp);
        return Math.Clamp(wt, 1e-4f, 1);
    }

    /// <summary>
    /// Upscales a whole image: RGB directly, alpha on its own as grey (copied to three channels, averaged back). Before the RGB
    /// pass the colour of opaque pixels is spread into transparent ones, so the hidden colour under alpha 0 does not bleed into edges.
    /// </summary>
    public FloatImage Upscale(FloatImage img, bool wrap = false)
    {
        int w = img.Width, h = img.Height;
        var rgb = new float[3][] { img.Planes[0], img.Planes[1], img.Planes[2] };
        bool hasAlpha = img.Channels == 4 && img.Planes[3].Any(a => a < 0.999f);
        if (hasAlpha) rgb = Bleed(img);
        if (ModelChannels == 4)
        {
            // An RGBA model: colour and alpha in one pass.
            var alpha = img.Channels == 4 ? img.Planes[3] : Enumerable.Repeat(1f, w * h).ToArray();
            var r4 = Run([rgb[0], rgb[1], rgb[2], alpha], w, h, wrap);
            var o4 = new FloatImage(w * Scale, h * Scale, img.Channels, img.Srgb);
            for (int c = 0; c < img.Channels; c++) o4.Planes[c] = r4[c];
            return o4;
        }
        var up = Run(rgb, w, h, wrap);
        var o = new FloatImage(w * Scale, h * Scale, img.Channels, img.Srgb);
        for (int c = 0; c < 3; c++) o.Planes[c] = up[c];
        if (img.Channels == 4 && !hasAlpha) Array.Fill(o.Planes[3], 1f);
        else if (img.Channels == 4)
        {
            var a = Run([img.Planes[3], img.Planes[3], img.Planes[3]], w, h, wrap);
            for (int i = 0; i < a[0].Length; i++) o.Planes[3][i] = (a[0][i] + a[1][i] + a[2][i]) / 3;
        }
        return o;
    }

    static float[][] Bleed(FloatImage img)
    {
        int w = img.Width, h = img.Height, n = w * h;
        var rgb = new float[3][] { (float[])img.Planes[0].Clone(), (float[])img.Planes[1].Clone(), (float[])img.Planes[2].Clone() };
        var known = img.Planes[3].Select(a => a > 0.02f).ToArray();
        for (int pass = 0; pass < 32; pass++)
        {
            var next = (bool[])known.Clone();
            bool any = false;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (known[i]) continue;
                    float r = 0, g = 0, b = 0; int k = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            int j = yy * w + xx;
                            if (!known[j]) continue;
                            r += rgb[0][j]; g += rgb[1][j]; b += rgb[2][j]; k++;
                        }
                    if (k == 0) { any = true; continue; }
                    rgb[0][i] = r / k; rgb[1][i] = g / k; rgb[2][i] = b / k; next[i] = true;
                }
            known = next;
            if (!any) break;
        }
        return rgb;
    }
}
