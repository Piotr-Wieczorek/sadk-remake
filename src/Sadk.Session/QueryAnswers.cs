using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <summary>
/// The standing queries one part of the interface keeps for what it shows now (docs/remake/sim-boundary.md §4.4): a question is
/// watched (<see cref="IMatchHost.Watch"/>) the first time it is asked and answered with every frame from then on; when what the part
/// shows changes (another selection), <see cref="Reset"/> drops them. A question is keyed by the delegate that makes it from its
/// owner (a static lambda or method: the compiler keeps one instance), so asking again each frame makes nothing and allocates
/// nothing. The answer is the shown frame's, of its tick. A question the simulation's thread has not answered yet (it was watched
/// in this frame) has no answer: <see cref="TryAnswer{TOwner, TResult}"/> says so, <see cref="Answer{TOwner, TResult}"/> gives the
/// default of its type. Where no simulation thread runs (tests, <c>thread=false</c>) or without a host (the map editor's still
/// world) the question is answered against the world at once. Main thread.
/// </summary>
[ModApi]
public sealed class StandingAnswers : IDisposable
{
    readonly Func<IMatchHost?> host;
    readonly Func<IWorldView> world;
    readonly Dictionary<object, StandingQuery> watched = new(ReferenceEqualityComparer.Instance);
    IMatchHost? watchedOn;

    /// <param name="host">the host whose thread answers, null without one</param>
    /// <param name="world">the world a question is answered against without a host</param>
    public StandingAnswers(Func<IMatchHost?> host, Func<IWorldView> world)
    {
        this.host = host;
        this.world = world;
    }

    /// <summary>
    /// The host that answers now, null without one.
    /// </summary>
    public IMatchHost? Host => host();

    /// <summary>
    /// The questions watched now.
    /// </summary>
    public int Count => watched.Count;

    /// <summary>
    /// The answer of the question <paramref name="ask"/> makes from <paramref name="owner"/>: watched the first time it is asked
    /// since the last <see cref="Reset"/>; the default of <typeparamref name="TResult"/> until its first answer is there.
    /// </summary>
    public TResult Answer<TOwner, TResult>(TOwner owner, Func<TOwner, IWorldQuery<TResult>> ask) =>
        TryAnswer(owner, ask, out var answer) ? answer : default!;

    /// <summary>
    /// <see cref="Answer{TOwner, TResult}"/>, telling whether the question has an answer yet.
    /// </summary>
    public bool TryAnswer<TOwner, TResult>(TOwner owner, Func<TOwner, IWorldQuery<TResult>> ask, out TResult answer)
    {
        if (host() is not { } h)
        {
            answer = AtOnce.Answer(ask(owner), world());
            return true;
        }
        if (!ReferenceEquals(h, watchedOn))
        {
            Reset();
            watchedOn = h;
        }
        if (!watched.TryGetValue(ask, out var q)) watched[ask] = q = h.Watch(ask(owner));
        return h.TryAnswer((StandingQuery<TResult>)q, out answer);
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
/// One standing question whose terms change with what the interface shows (the street cursor's cell, the selected object):
/// watched anew when the question changes (<see cref="IEquatable{T}"/>), the old one dropped. The simulation's thread answers a
/// new question with the next frame: until then <see cref="TryAnswer"/> is false and <see cref="Answer"/> gives the last answer
/// read, that of the question before (<see cref="Last"/>: what is shown stands until what follows it is known). Where no
/// simulation thread runs or without a host the question is answered against the world at once. Main thread.
/// </summary>
[ModApi]
public sealed class WatchedAnswer<TQuery, TResult> : IDisposable where TQuery : class, IWorldQuery<TResult>, IEquatable<TQuery>
{
    StandingQuery<TResult>? standing;
    IMatchHost? watchedOn;
    TQuery? atOnce;

    /// <summary>
    /// The last answer read, default before the first.
    /// </summary>
    public TResult Last { get; private set; } = default!;

    /// <summary>
    /// The question watched now, null before the first.
    /// </summary>
    public TQuery? Question => standing?.Query as TQuery ?? atOnce;

    /// <summary>
    /// The answer of <paramref name="question"/> (watched when it differs from the question watched now), or the last answer
    /// read while it has none yet.
    /// </summary>
    public TResult Answer(IMatchHost? host, IWorldView world, TQuery question)
    {
        TryAnswer(host, world, question, out _);
        return Last;
    }

    /// <summary>
    /// The answer of <paramref name="question"/> (watched when it differs from the question watched now); false while the
    /// simulation's thread has not answered it yet.
    /// </summary>
    public bool TryAnswer(IMatchHost? host, IWorldView world, TQuery question, out TResult answer)
    {
        if (host is null)
        {
            standing?.Dispose();
            standing = null;
            // a refilling question writes the answer it gave before, when the question is the same one
            var old = question.Equals(atOnce) ? Last : default!;
            atOnce = question;
            answer = Last = AtOnce.Answer(question, world, old);
            return true;
        }
        if (standing is null || !ReferenceEquals(host, watchedOn) || !question.Equals(standing.Query as TQuery))
        {
            standing?.Dispose();
            standing = host.Watch(question);
            watchedOn = host;
            atOnce = null;
        }
        if (!host.TryAnswer(standing, out answer)) return false;
        Last = answer;
        return true;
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
/// A question answered at once by the caller's thread, which holds the world: no host runs it (tests, the map editor's still
/// world). The one place the answer helpers read the live world themselves.
/// </summary>
static class AtOnce
{
    public static TResult Answer<TResult>(IWorldQuery<TResult> query, IWorldView world) => query.Answer(world);

    public static TResult Answer<TResult>(IWorldQuery<TResult> query, IWorldView world, TResult old) =>
        query is IWorldRefill refill ? (TResult)refill.AnswerInto(world, old) : query.Answer(world);
}

/// <summary>
/// A one-shot question asked again whenever its terms change (a planner step, a placement check, a search): answered by the thread
/// that holds the world between two ticks and handed over with a later frame (<see cref="IMatchHost.Ask"/>); until then the last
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
    public bool Ask(IMatchHost? host, IWorldView world, TQuery question)
    {
        if (Question is not null && question.Equals(Question)) return Take();
        Question = question;
        if (host is null)
        {
            Last = AtOnce.Answer(question, world);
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

/// <summary>
/// The questions of one part of the interface that are asked once and whose answers it acts on (a click's rule check, what a
/// panel shows when it opens): each is answered by the simulation's thread between two ticks (<see cref="IMatchHost.Ask"/>) and its
/// continuation runs on the main thread when the answer is handed over, with the next frame (<see cref="Take"/>), in the order
/// the questions were asked. Where no simulation thread runs, or without a host, a question is answered at once and its
/// continuation runs before <see cref="Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/> returns. Main thread.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class Questions
{
    readonly Func<IMatchHost?> host;
    readonly Func<IWorldView> world;
    readonly Queue<Pending> pending = new();
    bool taking;

    abstract class Pending
    {
        public abstract bool TryRun();
    }

    sealed class Pending<TResult>(QueryTicket<TResult> ticket, Action<TResult> then) : Pending
    {
        public override bool TryRun()
        {
            if (!ticket.TryGet(out var answer)) return false;
            then(answer);
            return true;
        }
    }

    /// <param name="host">the host whose thread answers, null without one</param>
    /// <param name="world">the world a question is answered against without a host</param>
    public Questions(Func<IMatchHost?> host, Func<IWorldView> world)
    {
        this.host = host;
        this.world = world;
    }

    /// <summary>
    /// The questions whose answers have not come yet.
    /// </summary>
    public int Waiting => pending.Count;

    /// <summary>
    /// Asks <paramref name="query"/>; <paramref name="then"/> runs with its answer on the main thread: at once where no
    /// simulation thread runs, else with the frame the answer comes with, after the continuations of the questions asked before.
    /// </summary>
    public void Ask<TResult>(IWorldQuery<TResult> query, Action<TResult> then)
    {
        if (host() is not { } h)
        {
            Take();
            then(AtOnce.Answer(query, world()));
            return;
        }
        var ticket = h.Ask(query);
        if (pending.Count == 0 && ticket.TryGet(out var answer))
        {
            then(answer);
            return;
        }
        pending.Enqueue(new Pending<TResult>(ticket, then));
        Take();
    }

    /// <summary>
    /// <see cref="Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/> for a question written as a function of the world
    /// (<see cref="WorldRead{TResult}"/>): <paramref name="read"/> runs on the thread that holds the world and returns plain data.
    /// </summary>
    public void Ask<TResult>(Func<IWorldView, TResult> read, Action<TResult> then) => Ask(new WorldRead<TResult>(read), then);

    /// <summary>
    /// Runs the continuations of the questions answered since, in the order they were asked; a question not answered yet holds
    /// back those asked after it. Once per frame, after the host's advance.
    /// </summary>
    public void Take()
    {
        if (taking) return;
        taking = true;
        try
        {
            while (pending.Count > 0 && pending.Peek().TryRun()) pending.Dequeue();
        }
        finally
        {
            taking = false;
        }
    }

    /// <summary>
    /// Forgets the questions still waiting: their continuations never run (the part closes).
    /// </summary>
    public void Clear() => pending.Clear();
}
