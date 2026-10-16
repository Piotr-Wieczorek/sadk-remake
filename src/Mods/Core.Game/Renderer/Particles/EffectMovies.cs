using System.Globalization;
using System.Xml.Linq;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One keyframe of an effect movie (<c>&lt;FX start duration particles link sound&gt;</c>, a 0x5c-byte record of
/// <c>EffectScriptMgr::LoadEffectMovies</c> S 00686160): from <see cref="Start"/> seconds after the movie's start it plays
/// its particle effect and its sound at the <see cref="Link"/> bone of the owner's model; it ends at
/// <c>Start + Duration</c>, never when <see cref="Duration"/> is 0 or less (<c>EffectMovieElement::IsPastEnd</c> S 006c67c0).
/// </summary>
/// <param name="Start">seconds after the movie's start (+0x00)</param>
/// <param name="Duration">seconds it runs (+0x04); 0: until the movie is stopped</param>
/// <param name="Link">the bone it is placed at (+0x08); null or a bone the model lacks: the owner's origin</param>
/// <param name="Particles">the particle effect (+0x24), null for none</param>
/// <param name="Sound">the sound (+0x40), null for none</param>
public sealed record EffectMovieFx(float Start, float Duration, string? Link, string? Particles, string? Sound);

/// <summary>
/// An effect movie (<c>&lt;EffectMovie name&gt;</c> of <c>game/settings/effectMovies.xml</c>): a timed sequence of
/// keyframes on one owner (a sacrifice building, a healed soldier, a sinking ship, a revealed building; sadk-resurrected
/// docs/sim/particles.md §3.13).
/// </summary>
public sealed record EffectMovie(string Name, IReadOnlyList<EffectMovieFx> Keyframes);

/// <summary>
/// The effect movies of the mod set (<c>EffectScriptMgr::LoadEffectMovies</c> S 00686160, read from
/// <c>game/settings/effectMovies.xml</c>, a presentation document a mod can patch). A movie is found by its exact name
/// (<c>FindEffectMovieByName</c> S 006858b0 compares the bytes and the length); an unknown name or a movie without keyframes
/// plays nothing (<c>EffectList::AddEffect</c> S 006c6ac0).
/// </summary>
public sealed class EffectMovies
{
    /// <summary>
    /// The document the movies are read from.
    /// </summary>
    public const string File = "game/settings/effectMovies.xml";

    readonly Dictionary<string, EffectMovie> movies = new(StringComparer.Ordinal);

    /// <summary>
    /// The movies in file order.
    /// </summary>
    public List<EffectMovie> All { get; } = new();

    /// <summary>
    /// A movie by its exact name, or null.
    /// </summary>
    public EffectMovie? Get(string? name) => name is not null && movies.TryGetValue(name, out var m) && m.Keyframes.Count > 0 ? m : null;

    /// <summary>
    /// Reads the <c>&lt;EffectMovie&gt;</c> elements and their <c>&lt;FX&gt;</c> children; a missing number is 0, an empty name
    /// none. A repeated movie name keeps the first (the lookup returns the first match).
    /// </summary>
    public static EffectMovies Parse(XDocument? doc)
    {
        var table = new EffectMovies();
        if (doc?.Root is not { } root) return table;
        foreach (var m in root.Elements("EffectMovie"))
        {
            if (Text(m, "name") is not { } name) continue;
            var fx = m.Elements("FX").Select(f => new EffectMovieFx(Number(f, "start"), Number(f, "duration"), Text(f, "link"),
                Text(f, "particles"), Text(f, "sound"))).ToList();
            var movie = new EffectMovie(name, fx);
            table.All.Add(movie);
            table.movies.TryAdd(name, movie);
        }
        return table;
    }

    static string? Text(XElement e, string name) => e.Attribute(name)?.Value is { Length: > 0 } v ? v : null;

    static float Number(XElement e, string name) =>
        float.TryParse(e.Attribute(name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0;
}

/// <summary>
/// The state of one keyframe of a playing movie (<c>EffectMovieElement +0x14</c>): 0 waiting, 1 running, 2 stopped.
/// </summary>
public enum MovieFxState : byte
{
    Waiting = 0,
    Running = 1,
    Stopped = 2,
}

/// <summary>
/// What one frame does to a keyframe (<see cref="EffectMovieTiming.Step"/>).
/// </summary>
public enum MovieFxStep : byte
{
    /// <summary>
    /// Nothing changes.
    /// </summary>
    None,

    /// <summary>
    /// It starts its particles and its sound now (<c>EffectMovieElement::Start</c> S 006c6bc0).
    /// </summary>
    Start,

    /// <summary>
    /// It stops (<c>EffectMovieElement::Stop</c> S 006c6790): its effect is let go, its sound removed.
    /// </summary>
    Stop,

    /// <summary>
    /// It was stopped a frame ago and leaves the list (<c>EffectList::Update</c> S 006c6d20 deletes it, and the owner handle's
    /// destructor stops an effect that still emits).
    /// </summary>
    Remove,
}

/// <summary>
/// The keyframe timing of a playing movie, separate from Godot so the tests can run it.
/// </summary>
public static class EffectMovieTiming
{
    /// <summary>
    /// <c>EffectMovieElement::IsPastEnd</c> S 006c67c0: a keyframe with a positive duration is past its end once
    /// <c>start + duration &lt;= elapsed</c>; one without never ends by itself.
    /// </summary>
    public static bool IsPastEnd(EffectMovieFx fx, float elapsed) => fx.Duration > 0 && fx.Start + fx.Duration <= elapsed;

    /// <summary>
    /// <c>EffectMovieElement::Update</c> S 006c6c80 for one frame, <paramref name="elapsed"/> = now − the movie's start: a waiting
    /// keyframe starts once <c>start &lt;= elapsed</c>, or stops at once without starting when it is already past its end (a movie
    /// started back-dated skips its short keyframes); a running one stops past its end; a stopped one leaves the list.
    /// </summary>
    public static MovieFxStep Step(EffectMovieFx fx, MovieFxState state, float elapsed) => state switch
    {
        MovieFxState.Waiting when fx.Start <= elapsed => IsPastEnd(fx, elapsed) ? MovieFxStep.Stop : MovieFxStep.Start,
        MovieFxState.Running when IsPastEnd(fx, elapsed) => MovieFxStep.Stop,
        MovieFxState.Stopped => MovieFxStep.Remove,
        _ => MovieFxStep.None,
    };

    /// <summary>
    /// The presentation time a movie's timeline starts at (<c>SacrificeBuilding::StartEffect</c> S 006ace00): now, back-dated by
    /// <c>end − start</c> ticks of the tick length (time info +8), so a movie re-attached to a sacrifice already running stays in
    /// phase. The difference is taken as an unsigned 32-bit value and converted to float32.
    /// </summary>
    public static double StartTime(double now, int startTick, int endTick, double tickSeconds)
    {
        float ticks = unchecked((uint)(endTick - startTick));
        return now - ticks * tickSeconds;
    }
}
