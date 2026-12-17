using System.Buffers;
using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A ground decal's mesh seen from above as a picture (the remake's own, renderer.md §13.1 "Ground decal"): its triangles
/// rasterised over the box of their model-space x and z, each texel the mesh's texture as the mesh maps it there, its alpha the
/// texture's alpha times the share of the texel the mesh covers. Texel column i lies at x = <see cref="Min"/>.X + (i + 0.5) /
/// <see cref="Width"/> × the box's width, row j at z = <see cref="Min"/>.Y + (j + 0.5) / <see cref="Height"/> × its depth, so the
/// picture's top row is the box's −z edge, as a Godot <c>Decal</c> maps its texture (u along its local +x, v along +z).
/// Texels the mesh does not cover take the colour of covered ones nearby, so filtering draws no dark rim. Godot-free.
/// </summary>
/// <param name="Width">Texels across x.</param>
/// <param name="Height">Texels across z.</param>
/// <param name="Rgba">Four bytes a texel, rows from −z to +z, the colour as the texture stores it (sRGB).</param>
/// <param name="Min">The box's least model-space (x, z).</param>
/// <param name="Max">The box's greatest model-space (x, z).</param>
public sealed record DecalPicture(int Width, int Height, byte[] Rgba, Vector2 Min, Vector2 Max)
{
    /// <summary>
    /// The most texels a side (a picture follows its texture's density up to this): a plot of about 10 units then has some
    /// 50 texels a unit, as many as a plot covers screen pixels at the closest zoom; a picture is at most 1 MB (plus its mip
    /// levels) in the decal atlas.
    /// </summary>
    public const int MaxSize = 512;

    /// <summary>
    /// The fewest texels a side.
    /// </summary>
    public const int MinSize = 8;

    // samples per texel along each axis
    const int Sub = 2;

    /// <summary>
    /// The picture of a mesh given as triangles (three positions and texture coordinates each, in model space) over a texture
    /// of <paramref name="sourceWidth"/> × <paramref name="sourceHeight"/> RGBA8 texels (rows from the top, texture coordinates
    /// wrapping as the decal's sampler did); its density the finest the mesh maps the texture at, clamped to
    /// <see cref="MinSize"/>..<see cref="MaxSize"/> (<see cref="MinSize"/> when it maps no area of the texture). Null when the
    /// mesh covers no area from above.
    /// </summary>
    public static DecalPicture? Bake(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector2> uvs, int sourceWidth, int sourceHeight,
        byte[] source)
    {
        int triangles = Math.Min(positions.Count, uvs.Count) / 3;
        if (triangles == 0 || sourceWidth <= 0 || sourceHeight <= 0 || source.Length < sourceWidth * sourceHeight * 4) return null;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue, density = 0;
        for (int t = 0; t < triangles; t++)
        {
            Vector3 a = positions[3 * t], b = positions[3 * t + 1], c = positions[3 * t + 2];
            minX = MathF.Min(minX, MathF.Min(a.X, MathF.Min(b.X, c.X)));
            maxX = MathF.Max(maxX, MathF.Max(a.X, MathF.Max(b.X, c.X)));
            minZ = MathF.Min(minZ, MathF.Min(a.Z, MathF.Min(b.Z, c.Z)));
            maxZ = MathF.Max(maxZ, MathF.Max(a.Z, MathF.Max(b.Z, c.Z)));
            float area = MathF.Abs(Cross(b.X - a.X, b.Z - a.Z, c.X - a.X, c.Z - a.Z)) / 2;
            Vector2 ua = uvs[3 * t], ub = uvs[3 * t + 1], uc = uvs[3 * t + 2];
            float texels = MathF.Abs(Cross(ub.X - ua.X, ub.Y - ua.Y, uc.X - ua.X, uc.Y - ua.Y)) / 2 * sourceWidth * sourceHeight;
            if (area > 1e-6f && texels > 0) density = MathF.Max(density, MathF.Sqrt(texels / area));
        }
        float extentX = maxX - minX, extentZ = maxZ - minZ;
        if (extentX <= 1e-4f || extentZ <= 1e-4f) return null;
        int w = Math.Clamp((int)MathF.Ceiling(extentX * density), MinSize, MaxSize);
        int h = Math.Clamp((int)MathF.Ceiling(extentZ * density), MinSize, MaxSize);

        int sw = w * Sub, sh = h * Sub;
        // one bake at a time, so one set of working arrays serves them all: bakes are rare (one per mesh) and a burst of new
        // building types would otherwise rent a set per worker
        lock (BakeLock)
        {
            var taken = Rent<bool>(sw * sh);
            var sum = Rent<float>(w * h * 4);
            var known = Rent<bool>(w * h);
            var colour = Rent<float>(w * h * 3);
            var next = Rent<bool>(w * h);
            try
            {
                return Raster(positions, uvs, sourceWidth, sourceHeight, source, triangles, minX, minZ, maxX, maxZ, w, h, taken, sum,
                    known, colour, next);
            }
            finally
            {
                ArrayPool<bool>.Shared.Return(taken);
                ArrayPool<float>.Shared.Return(sum);
                ArrayPool<bool>.Shared.Return(known);
                ArrayPool<float>.Shared.Return(colour);
                ArrayPool<bool>.Shared.Return(next);
            }
        }
    }

    static readonly object BakeLock = new();

    // the bake's working arrays come from the shared pool, cleared over the length a picture uses: only the finished picture
    // is new
    static T[] Rent<T>(int length)
    {
        var array = ArrayPool<T>.Shared.Rent(length);
        Array.Clear(array, 0, length);
        return array;
    }

    static DecalPicture Raster(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector2> uvs, int sourceWidth, int sourceHeight,
        byte[] source, int triangles, float minX, float minZ, float maxX, float maxZ, int w, int h, bool[] taken, float[] sum,
        bool[] known, float[] colour, bool[] next)
    {
        float extentX = maxX - minX, extentZ = maxZ - minZ;
        int sw = w * Sub, sh = h * Sub;
        for (int t = 0; t < triangles; t++)
        {
            Vector3 a = positions[3 * t], b = positions[3 * t + 1], c = positions[3 * t + 2];
            float d = Cross(b.X - a.X, b.Z - a.Z, c.X - a.X, c.Z - a.Z);
            if (MathF.Abs(d) < 1e-9f) continue;
            Vector2 ua = uvs[3 * t], ub = uvs[3 * t + 1], uc = uvs[3 * t + 2];
            int x0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.X, MathF.Min(b.X, c.X)) - minX) / extentX * sw - 0.5f));
            int x1 = Math.Min(sw - 1, (int)MathF.Ceiling((MathF.Max(a.X, MathF.Max(b.X, c.X)) - minX) / extentX * sw - 0.5f));
            int z0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) - minZ) / extentZ * sh - 0.5f));
            int z1 = Math.Min(sh - 1, (int)MathF.Ceiling((MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) - minZ) / extentZ * sh - 0.5f));
            for (int sz = z0; sz <= z1; sz++)
            {
                float pz = minZ + (sz + 0.5f) / sh * extentZ;
                for (int sx = x0; sx <= x1; sx++)
                {
                    int at = sz * sw + sx;
                    if (taken[at]) continue;
                    float px = minX + (sx + 0.5f) / sw * extentX;
                    // barycentric weights of b and c; a sample on an edge belongs to the first triangle that has it
                    float wb = Cross(px - a.X, pz - a.Z, c.X - a.X, c.Z - a.Z) / d;
                    float wc = Cross(b.X - a.X, b.Z - a.Z, px - a.X, pz - a.Z) / d;
                    const float eps = -1e-5f;
                    if (wb < eps || wc < eps || wb + wc > 1 - eps) continue;
                    taken[at] = true;
                    float wa = 1 - wb - wc;
                    var (r, g, bl, al) = Sample(source, sourceWidth, sourceHeight,
                        wa * ua.X + wb * ub.X + wc * uc.X, wa * ua.Y + wb * ub.Y + wc * uc.Y);
                    int o = ((sz / Sub) * w + sx / Sub) * 4;
                    sum[o] += r * al;
                    sum[o + 1] += g * al;
                    sum[o + 2] += bl * al;
                    sum[o + 3] += al;
                }
            }
        }

        var rgba = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            float al = sum[4 * i + 3];
            rgba[4 * i + 3] = Byte(al / (Sub * Sub));
            if (al <= 0) continue;
            known[i] = true;
            for (int k = 0; k < 3; k++) colour[3 * i + k] = sum[4 * i + k] / al;
        }
        Spread(colour, known, next, w, h);
        for (int i = 0; i < w * h; i++)
            for (int k = 0; k < 3; k++) rgba[4 * i + k] = Byte(colour[3 * i + k]);
        return new DecalPicture(w, h, rgba, new Vector2(minX, minZ), new Vector2(maxX, maxZ));
    }

    static float Cross(float ax, float az, float bx, float bz) => ax * bz - az * bx;

    static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    // the texture at (u, v), filtered bilinearly and wrapping (a GROUND mesh's texture coordinates may leave 0..1)
    static (float R, float G, float B, float A) Sample(byte[] src, int w, int h, float u, float v)
    {
        float x = u * w - 0.5f, y = v * h - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        float r = 0, g = 0, b = 0, a = 0;
        for (int k = 0; k < 4; k++)
        {
            int dx = k & 1, dy = k >> 1;
            float weight = (dx == 0 ? 1 - fx : fx) * (dy == 0 ? 1 - fy : fy);
            int sx = ((x0 + dx) % w + w) % w, sy = ((y0 + dy) % h + h) % h;
            int o = (sy * w + sx) * 4;
            r += src[o] * weight;
            g += src[o + 1] * weight;
            b += src[o + 2] * weight;
            a += src[o + 3] * weight;
        }
        return (r / 255f, g / 255f, b / 255f, a / 255f);
    }

    // the uncovered texels take the mean colour of their covered neighbours, ring by ring; any left (far from the mesh)
    // the mean of all covered texels
    static void Spread(float[] colour, bool[] known, bool[] next, int w, int h)
    {
        Array.Copy(known, next, w * h);
        for (int ring = 0; ring < 4; ring++)
        {
            bool any = false;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (known[i]) continue;
                    float r = 0, g = 0, b = 0;
                    int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || !known[ny * w + nx]) continue;
                            int j = ny * w + nx;
                            r += colour[3 * j]; g += colour[3 * j + 1]; b += colour[3 * j + 2];
                            n++;
                        }
                    if (n == 0) continue;
                    colour[3 * i] = r / n; colour[3 * i + 1] = g / n; colour[3 * i + 2] = b / n;
                    next[i] = any = true;
                }
            Array.Copy(next, known, w * h);
            if (!any) break;
        }
        float mr = 0, mg = 0, mb = 0;
        int count = 0;
        for (int i = 0; i < w * h; i++)
        {
            if (!known[i]) continue;
            mr += colour[3 * i]; mg += colour[3 * i + 1]; mb += colour[3 * i + 2];
            count++;
        }
        if (count == 0) return;
        for (int i = 0; i < w * h; i++)
        {
            if (known[i]) continue;
            colour[3 * i] = mr / count; colour[3 * i + 1] = mg / count; colour[3 * i + 2] = mb / count;
        }
    }
}
