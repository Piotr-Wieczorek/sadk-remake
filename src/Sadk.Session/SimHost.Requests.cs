using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <summary>
/// A request to the thread that holds the world (docs/remake/sim-boundary.md §4.3, §7): posted by the main thread, served by
/// the simulation thread at its next service point between two ticks, in the order posted; without that thread it is served
/// at once, inside the call that posts it. The kinds: a command (<see cref="CommandTicket"/>), the pause, the hold and the
/// local time scale (<see cref="SimHost.SetPaused"/>, <see cref="SimHost.SetHeld"/>, <see cref="SimHost.SetLocalTimeScale"/>),
/// a save (<see cref="SaveTicket"/>) and the log's end (<see cref="LogTicket"/>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public abstract class HostRequest
{
    private protected HostRequest() { }

    // by the thread that holds the world, between two ticks
    internal abstract void Serve(SimHost host);
}

/// <summary>
/// A command posted to the thread that holds the world (<see cref="SimHost.Post"/>): submitted at that thread's next service
/// point, with <see cref="SimHost.Submit"/>'s checks; <see cref="Result"/> tells how. Its effect shows in a later frame.
/// </summary>
public sealed class CommandTicket : HostRequest
{
    volatile bool done;
    SubmitResult result;

    internal CommandTicket(IGameCommand command, bool force)
    {
        Command = command;
        Force = force;
    }

    public IGameCommand Command { get; }
    public bool Force { get; }

    /// <summary>
    /// Whether the command was submitted.
    /// </summary>
    public bool IsDone => done;

    /// <summary>
    /// How the submission went; valid once <see cref="IsDone"/>.
    /// </summary>
    public SubmitResult Result => done ? result : throw new InvalidOperationException("the command has not been submitted yet");

    internal void Complete(SubmitResult r)
    {
        result = r;
        done = true;
    }

    internal override void Serve(SimHost host) => Complete(host.SubmitHere(Command, Force));
}

/// <summary>
/// The log's end asked of the thread that holds the world (<see cref="SimHost.RequestLog"/>): a copy of the command log as it
/// stood between two ticks, with its end (the last tick and the world's state hash then).
/// </summary>
public sealed class LogTicket : HostRequest
{
    volatile CommandLog? log;

    internal LogTicket() { }

    /// <summary>
    /// Whether the log was taken.
    /// </summary>
    public bool IsDone => log is not null;

    /// <summary>
    /// The log with its end; null until <see cref="IsDone"/>.
    /// </summary>
    public CommandLog? Log => log;

    internal override void Serve(SimHost host) => log = host.CopyLog();
}

/// <remarks>
/// Requests to the thread that holds the world (docs/remake/sim-boundary.md §4.3, §4.4, §7): what the main thread wants of the
/// world it posts, and the simulation thread serves it between two ticks, first the requests in the order posted
/// (<see cref="HostRequest"/>), then the questions (<see cref="Ask{TResult}"/>), then a publication. Without the thread they
/// are served at once, on the caller's thread.
/// </remarks>
public sealed partial class SimHost
{
    readonly object requests = new();
    readonly List<HostRequest> posted = new();
    readonly List<HostRequest> serving = new();
    volatile int postedCount;

    /// <summary>
    /// A query answered with every publication from now on (<see cref="FramePublication.Watch{TResult}"/>); read it with
    /// <see cref="ShownWorld.Answer{TResult}"/>. Dispose it to stop.
    /// </summary>
    public StandingQuery<TResult> Watch<TResult>(IWorldQuery<TResult> query)
    {
        var watched = publication.Watch(query);
        if (threaded) wake.Set();
        return watched;
    }

    public bool TryAnswer<TResult>(StandingQuery<TResult> query, out TResult answer) => shown.TryAnswer(query, out answer);

    /// <summary>
    /// A query answered once between two ticks: at the simulation thread's next service point and handed over with a later
    /// frame, or at once without the thread.
    /// </summary>
    public QueryTicket<TResult> Ask<TResult>(IWorldQuery<TResult> query)
    {
        if (!threaded) return publication.Ask(query, now: true);
        CheckMainThread();
        var ticket = publication.Ask(query, now: false);
        wake.Set();
        return ticket;
    }

    /// <summary>
    /// A command submitted by the thread that holds the world at its next service point (<see cref="Submit"/>'s checks); without
    /// the thread at once. It never makes the main thread wait.
    /// </summary>
    public CommandTicket Post(IGameCommand command, bool force = false)
    {
        var ticket = new CommandTicket(command, force);
        PostRequest(ticket);
        return ticket;
    }

    // a request to the thread that holds the world: served at once without the thread
    void PostRequest(HostRequest request)
    {
        if (!threaded)
        {
            request.Serve(this);
            return;
        }
        CheckMainThread();
        lock (requests)
        {
            posted.Add(request);
            postedCount = posted.Count;
        }
        wake.Set();
    }

    // whether a request or a question waits for the thread that holds the world
    bool Waiting => postedCount > 0 || publication.AskedWaiting;

    // the posted requests, in order, by the thread that holds the world
    void ServeInbox()
    {
        if (postedCount == 0) return;
        lock (requests)
        {
            serving.AddRange(posted);
            posted.Clear();
            postedCount = 0;
        }
        foreach (var r in serving) r.Serve(this);
        serving.Clear();
    }

    // waits on the main thread for something the simulation thread does at its next service point (a save's capture, the
    // log's end): at most the tick that runs; throws what the thread threw
    void AwaitService(Func<bool> done)
    {
        CheckMainThread();
        wake.Set();
        var spin = new SpinWait();
        while (!done())
        {
            ThrowSimFailure();
            if (simThread is not { IsAlive: true }) throw new InvalidOperationException("the simulation thread ended");
            spin.SpinOnce();
        }
    }

    // ── the pause, the hold, the local time scale ────────────────────────

    // the simulation thread's: the game stands (no simulation seconds), real time stands too (no hang), the last request served
    bool paused, held;
    long controlServed;
    // the main thread's: what it asked for last, and the number of its last request
    bool askedPaused, askedHeld;
    long controlAsked;

    sealed class ControlRequest(long number, Action<SimHost> apply) : HostRequest
    {
        internal override void Serve(SimHost host)
        {
            apply(host);
            host.controlServed = number;
        }
    }

    // a request that changes how the thread paces the ticks; its number (the clock stamp tells the last one served)
    long Control(Action<SimHost> apply)
    {
        long number = ++controlAsked;
        PostRequest(new ControlRequest(number, apply));
        return number;
    }

    /// <summary>
    /// Asks for the log with its end (<see cref="FinishLog"/>) without waiting: the thread that holds the world takes a copy at
    /// its next service point; at once without the thread.
    /// </summary>
    public LogTicket RequestLog()
    {
        var ticket = new LogTicket();
        PostRequest(ticket);
        return ticket;
    }

    // a copy of the log with its end, by the thread that holds the world: the thread goes on writing its own
    internal CommandLog CopyLog()
    {
        var end = EndLog();
        if (!threaded) return end;
        var copy = new CommandLog(end.Setup) { Identity = end.Identity, StartTick = end.StartTick, EndTick = end.EndTick, EndStateHash = end.EndStateHash };
        copy.Commands.AddRange(end.Commands);
        copy.Checksums.AddRange(end.Checksums);
        return copy;
    }

    /// <summary>
    /// The pause (the original's speed scale 0, <c>nMenu::Game::SetPaused</c> S 005ea9b0; <see cref="LocalPause"/>): while it is
    /// set the clock takes no simulation seconds, so no tick becomes due, and the due ticks that have not run are dropped; real
    /// time goes on, so the session hangs after <see cref="SimHostOptions.HangSeconds"/> as the original's does, and commands
    /// still run between two ticks. Local, never a command; a request to the thread that holds the world.
    /// </summary>
    public void SetPaused(bool paused)
    {
        if (askedPaused == paused) return;
        askedPaused = paused;
        Control(h => h.paused = paused);
    }

    /// <summary>
    /// The hold: the clock takes neither simulation nor real seconds (no tick becomes due and the session does not hang),
    /// while requests and questions are still served and what a command changed is published: a tool that lets the match
    /// stand while it thinks. Local, never a command; a request to the thread that holds the world.
    /// </summary>
    public void SetHeld(bool held)
    {
        if (askedHeld == held) return;
        askedHeld = held;
        Control(h => h.held = held);
    }

    /// <summary>
    /// Whether the pause was asked for (<see cref="SetPaused"/>).
    /// </summary>
    public bool Paused => askedPaused;

    /// <summary>
    /// Whether the hold was asked for (<see cref="SetHeld"/>).
    /// </summary>
    public bool Held => askedHeld;
}
