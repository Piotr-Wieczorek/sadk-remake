using System;
using System.Globalization;

namespace MoonSharp.Interpreter
{
	/// <summary>
	/// Sadk.Lua fork: number ↔ string as the original's Lua 5.0.2 does it on the MSVC 2005 runtime, independent of the
	/// current culture (sadk-resurrected docs/remake/lua.md §2.5). Upstream formatted with .NET's
	/// <c>double.ToString</c>, in one path (<c>CastToString</c>, so every <c>..</c>) with the current culture: a German
	/// Windows printed <c>20,4</c>; and it parsed with <c>NumberStyles.Any</c>, which takes <c>"1,000"</c> or
	/// <c>"(5)"</c> as numbers.
	/// </summary>
	public static class LuaNumberFormat
	{
		/// <summary>
		/// <c>lua_number2str</c> = <c>sprintf("%.14g")</c>: 14 significant digits, trailing zeros dropped, integers
		/// without a decimal point, the exponent form below 1e−4 and from 1e14 on. The MSVC runtime writes at least
		/// three exponent digits (<c>1e+015</c>, <c>1.5e-007</c>), infinities as <c>1.#INF</c> / <c>-1.#INF</c> and
		/// NaNs as <c>-1.#IND</c> (the x87's default NaN, sign set) / <c>1.#QNAN</c>. The digits are .NET's "G14",
		/// which is exact; an exact decimal tie at the 15th digit goes to even there, where the MSVC runtime may round
		/// it up (not reached by values of 24 significant bits).
		/// </summary>
		public static string Format(double d)
		{
			if (double.IsNaN(d))
				return BitConverter.DoubleToInt64Bits(d) < 0 ? "-1.#IND" : "1.#QNAN";
			if (double.IsInfinity(d))
				return d > 0 ? "1.#INF" : "-1.#INF";
			if (d == 0)
				return BitConverter.DoubleToInt64Bits(d) < 0 ? "-0" : "0";

			string s = d.ToString("G14", CultureInfo.InvariantCulture);
			int e = s.IndexOf('E');
			if (e < 0)
				return s;
			int exponent = int.Parse(s.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
			return s.Substring(0, e) + (exponent < 0 ? "e-" : "e+") + Math.Abs(exponent).ToString("000", CultureInfo.InvariantCulture);
		}

		/// <summary>
		/// <c>luaO_str2d</c> of Lua 5.0.2 over the MSVC 2005 <c>strtod</c>: optional white space, an optional sign,
		/// digits with an optional decimal point (at least one digit), an optional exponent <c>e</c>/<c>E</c> with an
		/// optional sign and at least one digit, optional white space, nothing else. No hexadecimal, no <c>inf</c> or
		/// <c>nan</c>, no thousands separators. The value is the correctly rounded double.
		/// </summary>
		public static bool TryParse(string s, out double result)
		{
			result = 0;
			if (s == null)
				return false;

			int i = 0, n = s.Length;
			while (i < n && IsSpace(s[i])) i++;
			int start = i;
			if (i < n && (s[i] == '+' || s[i] == '-')) i++;
			int digits = 0;
			while (i < n && IsDigit(s[i])) { i++; digits++; }
			if (i < n && s[i] == '.')
			{
				i++;
				while (i < n && IsDigit(s[i])) { i++; digits++; }
			}
			if (digits == 0)
				return false;
			if (i < n && (s[i] == 'e' || s[i] == 'E'))
			{
				int j = i + 1;
				if (j < n && (s[j] == '+' || s[j] == '-')) j++;
				int expDigits = 0;
				while (j < n && IsDigit(s[j])) { j++; expDigits++; }
				if (expDigits > 0)
					i = j;      // strtod stops before an exponent without digits; the rest then fails below
			}
			int end = i;
			while (i < n && IsSpace(s[i])) i++;
			if (i != n)
				return false;

			return double.TryParse(s.Substring(start, end - start), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
				CultureInfo.InvariantCulture, out result);
		}

		static bool IsDigit(char c)
		{
			return c >= '0' && c <= '9';
		}

		/// <summary>C's <c>isspace</c> in the "C" locale.</summary>
		static bool IsSpace(char c)
		{
			return c == ' ' || (c >= '\t' && c <= '\r');
		}
	}
}
