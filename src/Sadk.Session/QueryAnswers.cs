using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <summary>
/// The standing queries one part of the interface keeps for what it shows now (docs/remake/sim-boundary.md §4.4): a question is
/// watched (<see cref="ISimHost.Watch"/>) the first time it is asked and answered with every frame from then on; when what the part
/// shows changes (another selection), <see cref="Reset"/> drops them. A question is keyed by the delegate that makes it from its
/// owner (a static lambda or method: the compiler keeps one instance), so asking again each frame makes nothing and allocates
/// nothing. The answer is the shown frame's, of its tick; a question not yet answered in the shown frame is answered against the
/// live world, which the main thread holds at the handoff (<see cref="ShownWorld.Answer{TResult}"/>). Without a host (tests,
/// the map editor's still world) the question is answered against the world at once. Main thread.
/// </summary>
[ModApi]
public sealed class StandingAnswers : IDisposable
{
    readonly Func<ISimHost?> host;
    readonly Func<IWorldView> world;
    readonly Dictionary<object, StandingQuery> watched = new(ReferenceEqualityComparer.Instance);
    ISimHost? watchedOn;

    /// <param name="host">the host whose thread answers, null without one</param>
    /// <param name="world">the world a question is answered against without a host</param>
    public StandingAnswers(Func<ISimHost?> host, Func<IWorldView> world)
    {
        this.host = host;
        this.world = world;
    }

    /// <summary>
    /// The host that answers now, null without one.
    /// </summary>
    public ISimHost? Host => host();

    /// <summary>
    /// The questions watched now.
    /// </summary>
    public int Count => watched.Count;

    /// <summary>
    /// The answer of the question <paramref name="ask"/> makes from <paramref name="owner"/>: watched the first time it is asked
    /// since the last <see cref="Reset"/>.
    /// </summary>
    public TResult Answer<TOwner, TResult>(TOwner owner, Func<TOwner, IWorldQuery<TResult>> ask)
    {
        if (host() is not { } h) return ask(owner).Answer(world());
        if (!ReferenceEquals(h, watchedOn))
        {
            Reset();
            watchedOn = h;
        }
        if (!watched.TryGetValue(ask, out var q)) watched[ask] = q = h.Watch(ask(owner));
        var standing = (StandingQuery<TResult>)q;
        return h.World is ShownWorld shown ? shown.Answer(standing) : standing.Query.Answer(h.World);
    }

    /// <summary>
    /// Drops every watched question (what the part shows changed).
    /// </summary>
    public void Reset()
    {
        foreach (var q in watched.Values) q.Dispose();
        watched.Clear();
    }

    public void Dispose() => Reset();
}

/// <summary>
/// One standing question whose terms change with what the interface shows (the street cursor's cell, the attack target): watched
/// anew when the question changes (<see cref="IEquatable{T}"/>), the old one dropped. Until the new question's answer is in a
/// frame, the shown world answers it live at the handoff (<see cref="ShownWorld.Answer{TResult}"/>); <see cref="Last"/> is the
/// last answer read. Without a host the question is answered against the world at once. Main thread.
/// </summary>
[ModApi]
public sealed class WatchedAnswer<TQuery, TResult> : IDisposable where TQuery : class, IWorldQuery<TResult>, IEquatable<TQuery>
{
    StandingQuery<TResult>? standing;
    ISimHost? watchedOn;

    /// <summary>
    /// The last answer read, default before the first.
    /// </summary>
    public TResult Last { get; private set; } = default!;

    /// <summary>
    /// The question watched now, null before the first.
    /// </summary>
    public TQuery? Question => standing?.Query as TQuery;

    /// <summary>
    /// The answer of <paramref name="question"/> (watched when it differs from the question watched now).
    /// </summary>
    public TResult Answer(ISimHost? host, IWorldView world, TQuery question)
    {
        if (host is null) return Last = question.Answer(world);
        if (standing is null || !ReferenceEquals(host, watchedOn) || !question.Equals(standing.Query as TQuery))
        {
            standing?.Dispose();
            standing = host.Watch(question);
            watchedOn = host;
        }
        return Last = host.World is ShownWorld shown ? shown.Answer(standing) : question.Answer(host.World);
    }

    /// <summary>
    /// Stops watching.
    /// </summary>
    public void Dispose()
    {
        standing?.Dispose();
        standing = null;
    }
}

/// <summary>
/// A one-shot question asked again whenever its terms change (a planner step, a placement check, a search): answered by the thread
/// that holds the world between two ticks and handed over with a later frame (<see cref="ISimHost.Ask"/>); until then the last
/// answer stands (<see cref="Last"/>: the interface shows the last answer, not nothing). Without a host the question is answered at
/// once. Main thread.
/// </summary>
[ModApi]
public sealed class AskedAnswer<TQuery, TResult> where TQuery : class, IWorldQuery<TResult>, IEquatable<TQuery>
{
    QueryTicket<TResult>? pending;

    /// <summary>
    /// The question asked last, null before the first.
    /// </summary>
    public TQuery? Question { get; private set; }

    /// <summary>
    /// The question <see cref="Last"/> answers, null before the first answer.
    /// </summary>
    public TQuery? Answered { get; private set; }

    /// <summary>
    /// The answer of the latest question handed over, default before the first.
    /// </summary>
    public TResult Last { get; private set; } = default!;

    /// <summary>
    /// Whether <see cref="Last"/> answers the question asked last.
    /// </summary>
    public bool Current => Question is not null && ReferenceEquals(Question, Answered);

    /// <summary>
    /// Asks <paramref name="question"/> unless it equals the question asked last; returns whether its answer is there now
    /// (<see cref="Current"/>).
    /// </summary>
    public bool Ask(ISimHost? host, IWorldView world, TQuery question)
    {
        if (Question is not null && question.Equals(Question)) return Take();
        Question = question;
        if (host is null)
        {
            Last = question.Answer(world);
            Answered = question;
            pending = null;
            return true;
        }
        pending = host.Ask(question);
        return Take();
    }

    /// <summary>
    /// Takes the answer of the question asked last once it is handed over; returns whether <see cref="Last"/> answers it.
    /// </summary>
    public bool Take()
    {
        if (pending is { } t && t.TryGet(out var answer))
        {
            Last = answer;
            Answered = (TQuery)t.Query;
            pending = null;
        }
        return Current;
    }

    /// <summary>
    /// Forgets the question and its answer.
    /// </summary>
    public void Clear()
    {
        pending = null;
        Question = Answered = null;
        Last = default!;
    }
}
