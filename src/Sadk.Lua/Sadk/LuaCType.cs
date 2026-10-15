namespace MoonSharp.Interpreter
{
	/// <summary>
	/// Sadk.Lua fork: C's <c>tolower</c> / <c>toupper</c> in the "C" locale, which changes only A–Z. Upstream used
	/// .NET's culture-dependent <c>ToLower</c> / <c>ToUpper</c> (a Turkish system maps <c>I</c> to <c>ı</c>), so two
	/// peers could compute different strings.
	/// </summary>
	public static class LuaCType
	{
		public static string ToLower(string s)
		{
			char[] c = s.ToCharArray();
			for (int i = 0; i < c.Length; i++)
				if (c[i] >= 'A' && c[i] <= 'Z')
					c[i] = (char)(c[i] + ('a' - 'A'));
			return new string(c);
		}

		public static string ToUpper(string s)
		{
			char[] c = s.ToCharArray();
			for (int i = 0; i < c.Length; i++)
				if (c[i] >= 'a' && c[i] <= 'z')
					c[i] = (char)(c[i] - ('a' - 'A'));
			return new string(c);
		}
	}
}
