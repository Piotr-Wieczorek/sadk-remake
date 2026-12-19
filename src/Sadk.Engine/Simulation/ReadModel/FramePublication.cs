using System.Diagnostics;

namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// The read model of one world (docs/remake/sim-boundary.md §4.4): three <see cref="WorldFrame"/>s in rotation, the standing
/// queries answered with each, and the one-shot queries waiting for the thread that holds the world.
/// <para>
/// The thread that holds the world fills the <i>back</i> frame at a tick boundary (<see cref="Publish()"/>) and swaps it with the
/// <i>ready</i> one; the main thread takes the ready frame as its <i>front</i> when a newer one is there (<see cref="TakeFrame"/>)
/// and reads only that. A frame is refilled only after the main thread has moved past it, so what it read stays valid for its
/// frame; the swaps are lock-free, so neither side waits for the other. Nothing of a publication flows back: with the fences on, a
/// fill or a query that draws a random number or takes an id throws.
/// </para>
/// </summary>
[ModApi]
public sealed class FramePublication
{
    /// <summary>
    /// The frames in rotation: front, ready and back.
    /// </summary>
    public const int FrameCount = 3;

    const int Fresh = 4;
    readonly World world;
    readonly WorldFrame[] frames;
    readonly bool fenced;
    readonly List<EntityId> scratch = new();
    readonly object inbox = new();
    readonly List<QueryTicket> asked = new(), answered = new(), serving = new();
    volatile int askedCount;
    StandingQuery[] standing = Array.Empty<StandingQuery>();
    int back, front = 1;
    // the ready frame's index, with Fresh while the main thread has not taken it
    int ready = 2;
    bool hasFront;
    volatile bool wanted = true;
    long publishTicks;

    /// <summary>
    /// The read model of <paramref name="world"/> with the publishers of its catalog (<see cref="PublisherSet.Of"/>).
    /// </summary>
    public FramePublication(World world, PublisherSet publishers, bool fenced)
    {
        this.world = world;
        this.fenced = fenced;
        Publishers = publishers;
        frames = new WorldFrame[FrameCount];
        for (int i = 0; i < FrameCount; i++) frames[i] = new WorldFrame(i, publishers, fenced);
    }

    public PublisherSet Publishers { get; }

    /// <summary>
    /// The publications made so far.
    /// </summary>
    public long Count { get; private set; }

    /// <summary>
    /// The milliseconds the publications took the thread that made them, summed (the <c>stats=true</c> line's <c>publish</c>).
    /// </summary>
    public double PublishTotalMs => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref publishTicks)).TotalMilliseconds;

    /// <summary>
    /// Whether a standing query is watched (its answers come with the publications).
    /// </summary>
    public bool Watched => Volatile.Read(ref standing).Length > 0;

    /// <summary>
    /// Whether the main thread has taken a frame since the last publication began (a publication is wanted).
    /// </summary>
    public bool Wanted => wanted;

    /// <summary>
    /// The frame the main thread holds; null before the first <see cref="TakeFrame"/> that found one.
    /// </summary>
    public WorldFrame? Front => hasFront ? frames[front] : null;

    // the set of standing queries the last publication answered: another set now means a query waits for its first answer
    StandingQuery[]? answeredSet;

    /// <summary>
    /// Whether the standing queries changed since the last publication: a query watched since then waits for its first answer,
    /// which is a reason to publish even while the world stands (a pause).
    /// </summary>
    public bool WatchedChanged => !ReferenceEquals(Volatile.Read(ref standing), answeredSet);

    /// <summary>
    /// Fills the back frame from the world, answers the standing queries into it and makes it the ready frame. On the thread that
    /// holds the world, at a tick boundary. The frame holds every publisher's views (tests, a frame asked for whole).
    /// </summary>
    public void Publish() => Publish(null);

    /// <summary>
    /// <see cref="Publish()"/> with what the frame holds: of the publishers' views and entity kinds only those switched over in
    /// <paramref name="readers"/> (<see cref="ShownWorld.RoutedViews"/>), so what nothing reads is not walked; null: all of them.
    /// </summary>
    public void Publish(ShownWorld? readers)
    {
        long start = Stopwatch.GetTimestamp();
        // before the frame is filled: a frame the main thread takes while this one is made asks for the next one
        wanted = false;
        long draws = world.Random.Draws;
        ulong ids = world.Ids.Next;
        var frame = frames[back];
        frame.Fill(world, scratch, readers?.RoutedViews, readers?.RoutedKinds);
        var watched = Volatile.Read(ref standing);
        answeredSet = watched;
        foreach (var q in watched) q.AnswerInto(world, frame);
        CheckFences(draws, ids, "a publication");
        back = Interlocked.Exchange(ref ready, back | Fresh) & 3;
        Count++;
        Interlocked.Add(ref publishTicks, Stopwatch.GetTimestamp() - start);
    }

    /// <summary>
    /// Answers the one-shot queries asked since the last service; on the thread that holds the world, between two ticks. They are
    /// handed over with the next <see cref="TakeFrame"/>.
    /// </summary>
    public void ServeAsked()
    {
        if (askedCount == 0) return;
        // answered outside the lock: whoever asks meanwhile never waits for an answer being worked out
        lock (inbox)
        {
            serving.AddRange(asked);
            asked.Clear();
            askedCount = 0;
        }
        long draws = world.Random.Draws;
        ulong ids = world.Ids.Next;
        try
        {
            foreach (var t in serving) t.AnswerNow(world);
            CheckFences(draws, ids, "a query");
        }
        finally
        {
            lock (inbox) answered.AddRange(serving);
            serving.Clear();
        }
    }

    /// <summary>
    /// Whether a one-shot query waits for the thread that holds the world (<see cref="ServeAsked"/>); from any thread.
    /// </summary>
    public bool AskedWaiting => askedCount > 0;

    /// <summary>
    /// The main thread's frame: the ready one when it is newer than the front one, else the front one (null before the first
    /// publication); hands over the one-shot answers made since. Never waits.
    /// </summary>
    public WorldFrame? TakeFrame()
    {
        if ((Volatile.Read(ref ready) & Fresh) != 0)
        {
            frames[front].IsFront = false;
            front = Interlocked.Exchange(ref ready, front) & 3;
            frames[front].IsFront = true;
            hasFront = true;
        }
        wanted = true;
        lock (inbox)
        {
            foreach (var t in answered) t.HandOver();
            answered.Clear();
        }
        return Front;
    }

    /// <summary>
    /// Drops the front frame (the main thread reads the live world again: the simulation thread stopped).
    /// </summary>
    public void DropFront()
    {
        if (hasFront) frames[front].IsFront = false;
        hasFront = false;
    }

    /// <summary>
    /// A query answered with every publication from now on, until it is disposed.
    /// </summary>
    public StandingQuery<TResult> Watch<TResult>(IWorldQuery<TResult> query)
    {
        var q = new StandingQuery<TResult>(query, this);
        lock (inbox) Volatile.Write(ref standing, standing.Append(q).ToArray());
        return q;
    }

    internal void Unwatch(StandingQuery query)
    {
        lock (inbox) Volatile.Write(ref standing, standing.Where(q => q != query).ToArray());
    }

    /// <summary>
    /// A query answered at the next service point (<see cref="ServeAsked"/>), or at once with <paramref name="now"/> (the caller
    /// holds the world: no simulation thread runs).
    /// </summary>
    public QueryTicket<TResult> Ask<TResult>(IWorldQuery<TResult> query, bool now)
    {
        var t = new QueryTicket<TResult>(query);
        if (now)
        {
            long draws = world.Random.Draws;
            ulong ids = world.Ids.Next;
            t.AnswerNow(world);
            CheckFences(draws, ids, "a query");
            t.HandOver();
            return t;
        }
        lock (inbox)
        {
            asked.Add(t);
            askedCount = asked.Count;
        }
        return t;
    }

    void CheckFences(long draws, ulong ids, string what)
    {
        if (!fenced) return;
        if (world.Random.Draws != draws)
            throw new InvalidOperationException($"read model fence: {what} drew {world.Random.Draws - draws} random numbers at tick {world.Tick} (sim-boundary.md §4.4, §10)");
        if (world.Ids.Next != ids)
            throw new InvalidOperationException($"read model fence: {what} took {world.Ids.Next - ids} unique ids at tick {world.Tick} (sim-boundary.md §4.4, §10)");
    }
}
