using System;

namespace MoonSharp.Interpreter
{
	/// <summary>
	/// Sadk.Lua fork: how a script's arithmetic rounds (sadk-resurrected docs/remake/lua.md §2.5). Chosen per script
	/// with <see cref="ScriptOptions.NumberModel"/>.
	/// </summary>
	public enum NumberModel
	{
		/// <summary>Plain IEEE double arithmetic, as upstream MoonSharp and a PC Lua build compute.</summary>
		Double,

		/// <summary>
		/// The original game's: its Lua runs with the x87 precision control at 24 bits (control word 0xA001F,
		/// lua-runtime.md §8), so every arithmetic result is the exact result rounded once, to nearest even, to a
		/// 24-bit significand, keeping the double's exponent range, and stored as a double.
		/// </summary>
		Single24,
	}

	/// <summary>
	/// Sadk.Lua fork: the arithmetic of the VM instructions <c>Add Sub Mul Div Mod Power</c>, the numeric <c>for</c>
	/// loop and dynamic expressions, under a <see cref="NumberModel"/> (lua.md §2.5).
	///
	/// <para><see cref="NumberModel.Single24"/> rounds the exact result once. C#'s <c>(float)(a * b)</c> would round
	/// twice (to double, then to float) and differ where the double result lies exactly on a float midpoint; so each
	/// operation computes its double result together with the sign of the exact error (two-sum for + and −, a fused
	/// multiply-add for * and /) and <see cref="Round24"/> uses that sign to settle such midpoints.</para>
	/// </summary>
	public static class LuaArithmetic
	{
		/// <summary>The 29 low significand bits a 24-bit significand drops from a double's 53.</summary>
		const int DroppedBits = 52 - 23;
		const long DroppedMask = (1L << DroppedBits) - 1;
		const long Half = 1L << (DroppedBits - 1);
		const long Unit = 1L << DroppedBits;

		public static double Add(double a, double b, NumberModel model)
		{
			double s = a + b;
			if (model == NumberModel.Double || !IsFinite(s))
				return s;
			// two-sum (Knuth): s + err == a + b exactly
			double bb = s - a;
			double err = (a - (s - bb)) + (b - bb);
			return Round24(s, Sign(err));
		}

		public static double Sub(double a, double b, NumberModel model)
		{
			return Add(a, -b, model);
		}

		public static double Mul(double a, double b, NumberModel model)
		{
			double p = a * b;
			if (model == NumberModel.Double || !IsFinite(p))
				return p;
			// p + err == a * b exactly (barring underflow of err)
			double err = Math.FusedMultiplyAdd(a, b, -p);
			return Round24(p, Sign(err));
		}

		public static double Div(double a, double b, NumberModel model)
		{
			double q = a / b;
			if (model == NumberModel.Double || !IsFinite(q) || q == 0)
				return q;
			// r = a - q*b is exact for a correctly rounded q; a/b = q + r/b, so the error has the sign of r/b
			double r = Math.FusedMultiplyAdd(-q, b, a);
			return Round24(q, Sign(r) * Sign(b));
		}

		/// <summary>
		/// <c>a % b</c> as the floored modulo <c>a - floor(a/b)*b</c> taken exactly (Lua 5.3's definition, which 5.2's
		/// double formula approximates), then rounded once: <c>fmod</c> is exact, and the one correction <c>+ b</c>
		/// (when the signs differ) is an ordinary rounded addition. Lua 5.0 has no <c>%</c>; the converter rejects it,
		/// so only <c>remake-1</c> scripts reach this. Upstream used <c>Math.IEEERemainder</c> plus <c>b</c>, which is
		/// wrong for a negative <c>b</c> (<c>5 % -3</c> gave −4 instead of −1).
		/// </summary>
		public static double Mod(double a, double b, NumberModel model)
		{
			double m = a % b;
			if (m != 0 && (m < 0) != (b < 0))
				return Add(m, b, model);
			return model == NumberModel.Double ? m : Round24(m, 0);
		}

		/// <summary>
		/// <c>a ^ b</c>: .NET's <c>Math.Pow</c> rounded to 24 bits. <c>Math.Pow</c> is not correctly rounded, so no
		/// exact error term exists; a double result exactly on a float midpoint goes to even. (The original's <c>^</c>
		/// calls the global <c>__pow</c> = <c>math.pow</c>, the C runtime's <c>pow</c>; whether that ran on the x87 at
		/// 24 bits or on SSE2 at full double precision is open, lua.md §12.)
		/// </summary>
		public static double Pow(double a, double b, NumberModel model)
		{
			double p = Math.Pow(a, b);
			if (model == NumberModel.Double || !IsFinite(p))
				return p;
			return Round24(p, 0);
		}

		/// <summary>
		/// Rounds <paramref name="value"/> + ε to a 24-bit significand, to nearest, ties to even, where ε is an exact
		/// error too small to change <paramref name="value"/> as a double and <paramref name="errorSign"/> is its
		/// sign (−1, 0, +1): a value exactly halfway between two 24-bit numbers goes away from zero when the exact
		/// result lies beyond it, toward zero when it lies short of it, and to even only when it is the exact result.
		/// The exponent keeps the double's range (the x87 keeps its wide exponent while rounding the significand), so
		/// there is no float overflow or float denormal; a double subnormal (below 2^−1022) is returned unchanged.
		/// </summary>
		public static double Round24(double value, int errorSign)
		{
			long bits = BitConverter.DoubleToInt64Bits(value);
			int exponent = (int)((bits >> 52) & 0x7FF);
			if (exponent == 0 || exponent == 0x7FF)
				return value;     // zero, subnormal, infinity, NaN

			long low = bits & DroppedMask;
			if (low == 0)
				return value;     // already 24 bits; an error below half a double ulp cannot reach a float midpoint

			long truncated = bits & ~DroppedMask;     // toward zero: the bits are sign and magnitude
			bool up;
			if (low > Half)
				up = true;
			else if (low < Half)
				up = false;
			else
			{
				// on a midpoint: the exact result's side of it decides; the error is relative to the value's sign
				int beyond = errorSign * (value > 0 ? 1 : -1);
				if (beyond != 0)
					up = beyond > 0;
				else
					up = (truncated & Unit) != 0;     // a true tie: to even
			}
			// rounding up carries into the exponent where needed, and past the largest finite value into infinity
			return BitConverter.Int64BitsToDouble(up ? truncated + Unit : truncated);
		}

		static bool IsFinite(double d)
		{
			return !double.IsNaN(d) && !double.IsInfinity(d);
		}

		static int Sign(double d)
		{
			return d > 0 ? 1 : d < 0 ? -1 : 0;
		}
	}
}
