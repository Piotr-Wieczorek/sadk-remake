using System.Numerics;
using System.Runtime.CompilerServices;

namespace Pbr.Core;

/// <summary>
/// Portable SIMD helpers on <see cref="Vector{T}"/> (no platform intrinsics: the JIT picks the width, 4 lanes on NEON, 8 on
/// AVX2, 16 on AVX-512). Every element, the partial vector at an array's end included, goes through the same vector
/// operations in the same order, so a result does not depend on the width.
/// </summary>
public static class Simd
{
    /// <summary>Lanes per vector on this machine.</summary>
    public static readonly int Width = Vector<float>.Count;

    /// <summary>The vector at <paramref name="i"/>; past the array's end the missing lanes are 0.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector<float> Load(float[] a, int i)
    {
        if (i + Width <= a.Length) return new Vector<float>(a, i);
        Span<float> t = stackalloc float[Vector<float>.Count];
        a.AsSpan(i).CopyTo(t);
        return new Vector<float>(t);
    }

    /// <summary>Stores <paramref name="v"/> at <paramref name="i"/>, only the lanes that fit in the array.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(Vector<float> v, float[] a, int i)
    {
        if (i + Width <= a.Length) { v.CopyTo(a, i); return; }
        Span<float> t = stackalloc float[Vector<float>.Count];
        v.CopyTo(t);
        t[..(a.Length - i)].CopyTo(a.AsSpan(i));
    }

    /// <summary>Runs <paramref name="body"/>(start, end) over <c>0 .. n</c> in parallel chunks whose starts are multiples of the width.</summary>
    public static void For(int n, Action<int, int> body)
    {
        int chunk = Math.Max(Width, (1 << 15) / Width * Width);
        int count = (n + chunk - 1) / chunk;
        Parallel.For(0, count, c => body(c * chunk, Math.Min(n, (c + 1) * chunk)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector<float> Clamp(Vector<float> v, float lo, float hi) => Vector.Min(Vector.Max(v, new Vector<float>(lo)), new Vector<float>(hi));

    /// <summary><c>x^p</c> for x &gt; 0 as <c>exp(p · log x)</c>; lanes with x &lt;= 0 are undefined (callers select them away).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector<float> Pow(Vector<float> x, float p) => Vector.Exp(Vector.Log(x) * p);

    /// <summary>The sRGB transfer function, decoding (IEC 61966-2-1).</summary>
    public static Vector<float> SrgbToLinear(Vector<float> c)
    {
        var lin = c / 12.92f;
        var pow = Pow(Vector.Max((c + new Vector<float>(0.055f)) / 1.055f, new Vector<float>(1e-12f)), 2.4f);
        return Vector.ConditionalSelect(Vector.LessThanOrEqual(c, new Vector<float>(0.04045f)), lin, pow);
    }

    /// <summary>The sRGB transfer function, encoding.</summary>
    public static Vector<float> LinearToSrgb(Vector<float> c)
    {
        var lin = c * 12.92f;
        var pow = Pow(Vector.Max(c, new Vector<float>(1e-12f)), 1 / 2.4f) * 1.055f - new Vector<float>(0.055f);
        return Vector.ConditionalSelect(Vector.LessThanOrEqual(c, new Vector<float>(0.0031308f)), lin, pow);
    }

    /// <summary>The sum in double, sequential: the same on every machine.</summary>
    public static double Sum(float[] a)
    {
        double s = 0;
        foreach (float v in a) s += v;
        return s;
    }
}
