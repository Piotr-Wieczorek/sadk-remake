namespace Core.Game.Logic;

/// <summary>
/// The original's floating point: the x87 runs with 24-bit precision (<c>Fpu_SetDefaultControlWord</c> S 0057b9b0;
/// app-shell.md §3.3), so every arithmetic result is rounded to a float's mantissa, and C# <c>float</c> arithmetic
/// reproduces it when all operands are floats or small integers. Conversions to int are truncations (<c>_ftol2</c>),
/// which a C# <c>(int)</c> cast of a float is for operands in the int range. NaN and operands outside it give
/// <c>_ftol2</c>'s integer indefinite 0x80000000, a .NET cast saturates instead (NaN 0, above the range
/// <c>int.MaxValue</c>; .NET 9 and later, on every processor). Saturation is the remake's rule (docs/design-principles.md
/// §5.4): a conversion is a plain cast; the older helpers that reproduce <c>_ftol2</c> (<c>VillageUpgrades.Ftol</c>, the
/// Lua and property conversions) say so.
/// <para>
/// One case differs: an operand that is a <b>double</b> constant in memory (<c>FSUB double ptr</c>) enters the
/// operation exactly, and only the result is rounded to 24 bits. Doing the subtraction in double and then rounding to
/// float would round twice; <see cref="SubtractDouble"/> rounds once.
/// </para>
/// </summary>
public static class X87Single
{
    /// <summary>
    /// <c>a - b</c> with <c>a</c> a float and <c>b</c> a double constant, rounded once to the nearest float (ties to even),
    /// as <c>FLD float; FSUB double; FSTP float</c> computes at 24-bit precision.
    /// </summary>
    public static float SubtractDouble(float a, double b)
    {
        double x = a, nb = -b;
        double s = x + nb;
        float f = (float)s;
        if (double.IsNaN(s) || double.IsInfinity(s)) return f;
        // exact error of the double sum (Knuth's two-sum): x - b = s + err exactly
        double bb = s - x;
        double err = (x - (s - bb)) + (nb - bb);
        if (err == 0) return f;
        // a second rounding can only be wrong when s lies exactly halfway between two floats
        float lo, hi;
        if ((double)f <= s)
        {
            lo = f;
            hi = MathF.BitIncrement(f);
        }
        else
        {
            hi = f;
            lo = MathF.BitDecrement(f);
        }
        if (((double)lo + hi) * 0.5 != s) return f;
        return err > 0 ? hi : lo;
    }
}
