using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The weather's spells of one match (docs/remake/map-editor.md §3.3, renderer.md §11.3; the remake's own): the spells the map
/// names (<see cref="EnvSpells.Fixed"/>) and those that come at random (<see cref="EnvSpells.Random"/>), drawn in order from the
/// match's weather seed (<see cref="SeedOf"/>) with a generator of their own and never from the simulation's random numbers, so
/// every player of a match, a replay and a loaded save see the same weather at the same minute and nothing of it is saved. A
/// spell fades in over its first <see cref="FadeMinutes"/> (one from the match's start is there at once) and out over its last;
/// a spell the map names wins over a random one.
/// </summary>
public sealed class WeatherPlan
{
    /// <summary>
    /// How long a spell takes to come and to go, in minutes of the match's clock (the remake's design value).
    /// </summary>
    public const float FadeMinutes = 0.5f;

    readonly EnvSpells? spells;
    readonly List<EnvSpell> drawn = new();
    ulong state;
    // where the next random spell may start, in minutes
    double nextFrom;

    public WeatherPlan(EnvSpells? spells, ulong seed)
    {
        this.spells = spells;
        Seed = seed;
        state = seed;
        if (spells?.Random is { Length: > 0, Kinds.Count: > 0 } r) nextFrom = Gap(r);
    }

    /// <summary>
    /// The seed the random spells are drawn from.
    /// </summary>
    public ulong Seed { get; }

    /// <summary>
    /// A match's weather seed: its setup's seeds (the simulation's <c>RandomSeed</c>, the lobby's <c>GameSeed</c> and the match's
    /// own <see cref="Sadk.Engine.Simulation.MatchSetup.MatchSeed"/>, which a save and a replay keep) and the map's identity (its
    /// GUID), mixed: every new offline match draws other weather (its own seed), a network match too (the lobby's), two maps of
    /// one setup differ. A match seed of 0 (none) leaves the mix as the two seeds alone make it.
    /// </summary>
    public static ulong SeedOf(uint randomSeed, uint gameSeed, uint matchSeed, ReadOnlySpan<byte> mapId)
    {
        ulong h = 14695981039346656037UL;    // FNV-1a over the map's identity, then the seeds
        foreach (var b in mapId) h = (h ^ b) * 1099511628211UL;
        h = (h ^ randomSeed) * 1099511628211UL;
        h = (h ^ gameSeed) * 1099511628211UL;
        if (matchSeed != 0) h = (h ^ matchSeed) * 1099511628211UL;
        return h;
    }

    /// <summary>
    /// The spell running at a minute of the match's clock with its fade (0..1: how far it has come), or null when none runs.
    /// </summary>
    public EnvWeather? SpellAt(double minutes, out float fade)
    {
        fade = 0;
        if (spells is null || minutes < 0) return null;
        foreach (var s in spells.Fixed)
            if (Covers(s, minutes, out fade)) return s.Weather;
        if (spells.Random is { Length: > 0, Kinds.Count: > 0 } r)
        {
            while (nextFrom <= minutes) Draw(r);
            for (int i = drawn.Count - 1; i >= 0; i--)
            {
                if (drawn[i].From + drawn[i].Length < minutes) break;
                if (Covers(drawn[i], minutes, out fade)) return drawn[i].Weather;
            }
        }
        fade = 0;
        return null;
    }

    /// <summary>
    /// The random spells drawn so far that start before <paramref name="minutes"/>, in order (drawing up to there first).
    /// </summary>
    public IReadOnlyList<EnvSpell> RandomUntil(double minutes)
    {
        if (spells?.Random is { Length: > 0, Kinds.Count: > 0 } r)
            while (nextFrom <= minutes) Draw(r);
        return drawn.Where(s => s.From < minutes).ToList();
    }

    static bool Covers(EnvSpell s, double minutes, out float fade)
    {
        fade = 0;
        if (s.Length <= 0 || minutes < s.From || minutes > s.From + s.Length) return false;
        double ramp = Math.Min(FadeMinutes, s.Length / 2);
        // a spell from the match's start is there at once: it fades out only
        double inside = s.From <= 0 ? s.From + s.Length - minutes : Math.Min(minutes - s.From, s.From + s.Length - minutes);
        fade = ramp <= 0 ? 1 : (float)Math.Clamp(inside / ramp, 0, 1);
        return true;
    }

    void Draw(EnvRandomSpells r)
    {
        // at least a tenth of a minute, so a match's minutes take few draws
        float length = Math.Max(0.1f, r.Length * (0.5f + Next()));
        string kind = r.Kinds[(int)(Next() * r.Kinds.Count) % r.Kinds.Count];
        float strength = r.MinStrength + (r.MaxStrength - r.MinStrength) * Next();
        float heading = 360f * Next();
        float wind = r.Wind * Next();
        var spell = new EnvSpell((float)nextFrom, length, new EnvWeather(kind, strength, heading, wind));
        drawn.Add(spell);
        nextFrom = spell.From + spell.Length + Gap(r);
    }

    float Gap(EnvRandomSpells r) => r.Every * (0.5f + Next());

    // SplitMix64: a number in [0, 1)
    float Next()
    {
        ulong z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 40) / (float)(1UL << 24);
    }
}
