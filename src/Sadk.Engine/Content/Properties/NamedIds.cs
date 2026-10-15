namespace Sadk.Engine.Content.Properties;

/// <summary>
/// Record ids for <c>X_createNamed(name)</c> (the remake's addition to the <c>properties</c> API, lua.md §3.3): maps store
/// records by id (a pattern id per cell), so a mod's new record needs an id that is the same in every run, and two mods
/// must not collide by accident. The id is derived from the kind and the mod-qualified name; when that id is taken, the
/// next one in a fixed pseudo-random sequence is tried, and so on.
/// <list type="bullet">
/// <item><description>the start is the 32-bit FNV-1a hash of the UTF-8 text <c>&lt;kind&gt;:&lt;key&gt;</c>;</description></item>
/// <item><description>the sequence is <c>x → x · 1664525 + 1013904223 (mod 2³²)</c>, a linear congruential generator with full
/// period (the increment is odd and the multiplier minus one is a multiple of 4), so it visits every 32-bit value
/// exactly once: as long as one id is free, it is found;</description></item>
/// <item><description><c>-1</c> is never handed out: the original reads it as "no record";</description></item>
/// <item><description>when every other id of the kind is taken, there is none (the caller reports that the kind's ids are
/// exhausted).</description></item>
/// </list>
/// <para>
/// The result depends only on the name and on which ids are taken when the call runs, which the load order fixes: two
/// mods whose names hash to the same id get their ids in load order. A mod that loads before core.game may take an id
/// that core.game's scripts create later with a hex id; that create is then a load error naming both records
/// (<see cref="PropertyDatabase"/>), never a silent takeover.
/// </para>
/// </summary>
public static class NamedIds
{
    /// <summary>
    /// The original's "no record" id, never generated.
    /// </summary>
    public const int None = -1;

    /// <summary>
    /// How many ids a kind can hand out: every 32-bit value but <see cref="None"/>.
    /// </summary>
    public const long Usable = (1L << 32) - 1;

    /// <summary>
    /// The 32-bit FNV-1a hash of <c>&lt;kind&gt;:&lt;key&gt;</c> in UTF-8: where the search starts.
    /// </summary>
    public static uint Start(string kind, string key)
    {
        uint h = 2166136261;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes($"{kind}:{key}"))
            h = unchecked((h ^ b) * 16777619);
        return h;
    }

    /// <summary>
    /// The value after <c>x</c> in the search sequence.
    /// </summary>
    public static uint Next(uint x) => unchecked(x * 1664525u + 1013904223u);

    /// <summary>
    /// The id for a key: the first value of the sequence from <see cref="Start"/> that is not taken and not
    /// <see cref="None"/>; null when the kind has no free id. <c>takenCount</c> is how many ids the kind holds.
    /// </summary>
    public static int? Find(string kind, string key, Func<int, bool> taken, long takenCount) =>
        Find(Start(kind, key), taken, takenCount);

    /// <summary>
    /// As <see cref="Find(string, string, Func{int, bool}, long)"/>, from a given start.
    /// </summary>
    public static int? Find(uint start, Func<int, bool> taken, long takenCount)
    {
        if (takenCount >= Usable) return null;
        uint x = start;
        for (long n = 0; n < 1L << 32; n++, x = Next(x))
        {
            int id = unchecked((int)x);
            if (id != None && !taken(id)) return id;
        }
        return null;
    }
}
