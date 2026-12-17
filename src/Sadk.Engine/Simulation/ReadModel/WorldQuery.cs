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
        answers[frame.Index] = Query.Answer(live);
        generations[frame.Index] = frame.Generation;
    }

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
