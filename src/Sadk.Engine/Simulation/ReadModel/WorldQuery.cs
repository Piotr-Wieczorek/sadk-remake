namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// A question the published frame cannot answer from its views (docs/remake/sim-boundary.md §4.4, §6.1): a rule evaluated
/// against the world (placement, a street's path, an action's availability), a search. A record of plain data whose
/// <see cref="Answer"/> is pure: the thread that holds the world runs it between two ticks, with its own scratch buffers, without
/// drawing a random number, taking an id or filling a cache the checksum covers (the publication's fences check the first two).
/// </summary>
[ModApi]
public interface IWorldQuery<out TResult>
{
    /// <summary>
    /// The answer against the live world.
    /// </summary>
    TResult Answer(IWorldView live);
}

/// <summary>
/// A query whose answer is an object it fills again (the content of a panel with its lists): a standing query hands it the
/// answer it gave for the frame it now fills anew, which no reader holds any more, so a question watched every frame makes
/// nothing new once its buffers have grown. An answer is valid for the frame it was read in: whoever keeps one longer copies it.
/// </summary>
[ModApi(Since = "0.3")]
public interface IWorldRefill<TResult> : IWorldQuery<TResult>, IWorldRefill where TResult : class
{
    /// <summary>
    /// The answer against the live world, filled into <paramref name="into"/> (an earlier answer of this query, free to be
    /// written) or, when that is null or of another shape, into a new one.
    /// </summary>
    TResult Answer(IWorldView live, TResult? into);

    TResult IWorldQuery<TResult>.Answer(IWorldView live) => Answer(live, null);

    object IWorldRefill.AnswerInto(IWorldView live, object? into) => Answer(live, into as TResult);
}

/// <summary>
/// <see cref="IWorldRefill{TResult}"/> without its result type, as the read model calls it.
/// </summary>
[ModApi(Since = "0.3")]
public interface IWorldRefill
{
    /// <summary>
    /// <see cref="IWorldRefill{TResult}.Answer(IWorldView, TResult)"/>; an <paramref name="into"/> of another type counts as none.
    /// </summary>
    object AnswerInto(IWorldView live, object? into);
}

/// <summary>
/// A question written as a function of the world (<see cref="WorldQuery.Of{TResult}"/>): for a read made once, where a record of
/// its own would say no more. The function runs on the thread that holds the world, under a query's rules
/// (<see cref="IWorldQuery{TResult}"/>): it returns plain data, no view and nothing that refers into the world, and touches
/// nothing of the interface. Two such questions are never equal, so it suits a one-shot question or one kept by its owner, not a
/// question compared every frame.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class WorldRead<TResult> : IWorldQuery<TResult>
{
    readonly Func<IWorldView, TResult> read;

    public WorldRead(Func<IWorldView, TResult> read) => this.read = read ?? throw new ArgumentNullException(nameof(read));

    public TResult Answer(IWorldView live) => read(live);
}

/// <summary>
/// Makes questions (<see cref="WorldRead{TResult}"/>).
/// </summary>
[ModApi(Since = "0.3")]
public static class WorldQuery
{
    /// <summary>
    /// The question <paramref name="read"/> answers: <c>host.Ask(WorldQuery.Of(w => w.View&lt;IMyView&gt;()?.Count ?? 0))</c>.
    /// </summary>
    public static WorldRead<TResult> Of<TResult>(Func<IWorldView, TResult> read) => new(read);
}

/// <summary>
/// A query answered at every publication (<see cref="FramePublication.Watch{TResult}"/>): its answer belongs to the frame and is of
/// the frame's tick (<see cref="IWorldFrame.TryAnswer{TResult}"/>, <see cref="ShownWorld.Answer{TResult}"/>). Dispose it to stop.
/// </summary>
[ModApi]
public abstract class StandingQuery : IDisposable
{
    private protected FramePublication? Owner;

    internal abstract void AnswerInto(IWorldView live, WorldFrame frame);

    /// <summary>
    /// Whether the query was disposed and is no longer answered.
    /// </summary>
    public bool Disposed { get; private set; }

    public void Dispose()
    {
        if (Disposed) return;
        Disposed = true;
        Owner?.Unwatch(this);
    }
}

/// <summary>
/// A standing query of <typeparamref name="TResult"/>: one answer slot per frame of the publication, so reading an answer
/// allocates nothing.
/// </summary>
[ModApi]
public sealed class StandingQuery<TResult> : StandingQuery
{
    readonly TResult[] answers = new TResult[FramePublication.FrameCount];
    readonly long[] generations = new long[FramePublication.FrameCount];
    // the answer made at once where no simulation thread runs (ShownWorld.TryAnswer), refilled in place by a refilling query
    TResult atOnce = default!;

    internal StandingQuery(IWorldQuery<TResult> query, FramePublication? owner)
    {
        Query = query;
        Owner = owner;
    }

    /// <summary>
    /// The question.
    /// </summary>
    public IWorldQuery<TResult> Query { get; }

    internal override void AnswerInto(IWorldView live, WorldFrame frame)
    {
        // the frame is filled anew: the main thread has moved past the answer it held, so a refilling query may write it again
        answers[frame.Index] = Refill(live, answers[frame.Index]);
        generations[frame.Index] = frame.Generation;
    }

    TResult Refill(IWorldView live, TResult old) =>
        Query is IWorldRefill refill ? (TResult)refill.AnswerInto(live, old) : Query.Answer(live);

    /// <summary>
    /// The answer against the live world now, for a reader on the thread that holds it (no simulation thread runs).
    /// </summary>
    internal TResult AnswerAtOnce(IWorldView live) => atOnce = Refill(live, atOnce);

    internal bool TryAnswerOf(WorldFrame frame, out TResult answer)
    {
        if (frame.Generation != 0 && generations[frame.Index] == frame.Generation)
        {
            answer = answers[frame.Index];
            return true;
        }
        answer = default!;
        return false;
    }
}

/// <summary>
/// A one-shot query (<see cref="FramePublication.Ask{TResult}"/>): answered by the thread that holds the world at its next
/// service point between two ticks, and handed to the main thread with the next frame it takes, with the tick it was answered
/// at. Where no simulation thread runs it is answered at once.
/// </summary>
[ModApi]
public abstract class QueryTicket
{
    private protected volatile int State;   // 0 asked, 1 answered (not yet handed over), 2 handed over

    /// <summary>
    /// Whether the answer has been handed over to the main thread.
    /// </summary>
    public bool IsAnswered => State == 2;

    /// <summary>
    /// The tick the answer is of; valid once <see cref="IsAnswered"/>.
    /// </summary>
    public int Tick { get; private protected set; } = -1;

    internal abstract void AnswerNow(IWorldView live);

    internal void HandOver() => State = 2;
}

/// <summary>
/// A one-shot query of <typeparamref name="TResult"/>.
/// </summary>
[ModApi]
public sealed class QueryTicket<TResult> : QueryTicket
{
    TResult result = default!;

    internal QueryTicket(IWorldQuery<TResult> query) => Query = query;

    /// <summary>
    /// The question.
    /// </summary>
    public IWorldQuery<TResult> Query { get; }

    /// <summary>
    /// The answer; an <c>InvalidOperationException</c> before <see cref="QueryTicket.IsAnswered"/>.
    /// </summary>
    public TResult Result => IsAnswered ? result : throw new InvalidOperationException("the query has not been answered yet");

    /// <summary>
    /// The answer once handed over.
    /// </summary>
    public bool TryGet(out TResult answer)
    {
        answer = IsAnswered ? result : default!;
        return IsAnswered;
    }

    internal override void AnswerNow(IWorldView live)
    {
        result = Query.Answer(live);
        Tick = live.Tick;
        State = 1;
    }
}
