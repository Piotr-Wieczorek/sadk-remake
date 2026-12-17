using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <summary>
/// A command posted to the thread that holds the world (<see cref="SimHost.Post"/>): submitted at that thread's next service
/// point, with <see cref="SimHost.Submit"/>'s checks; <see cref="Result"/> tells how. Its effect shows in a later frame.
/// </summary>
public sealed class CommandTicket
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
}

/// <remarks>
/// Requests to the thread that holds the world (docs/remake/sim-boundary.md §4.4): queries and commands the main thread posts
/// and that thread serves between two ticks. At the handoff the simulation thread serves them at the end of a drawing's ticks,
/// before it publishes the frame the answers are handed over with; without the thread they are served at once.
/// </remarks>
public sealed partial class SimHost
{
    readonly object requests = new();
    readonly List<CommandTicket> posted = new();
    readonly List<CommandTicket> serving = new();

    /// <summary>
    /// A query answered with every publication from now on (<see cref="FramePublication.Watch{TResult}"/>); read it with
    /// <see cref="ShownWorld.Answer{TResult}"/>. Dispose it to stop.
    /// </summary>
    public StandingQuery<TResult> Watch<TResult>(IWorldQuery<TResult> query) => publication.Watch(query);

    /// <summary>
    /// A query answered once between two ticks: at the simulation thread's next service point and handed over with the next
    /// frame, or at once without the thread.
    /// </summary>
    public QueryTicket<TResult> Ask<TResult>(IWorldQuery<TResult> query)
    {
        if (!threaded) return publication.Ask(query, now: true);
        CheckMainThread();
        return publication.Ask(query, now: false);
    }

    /// <summary>
    /// A command submitted by the thread that holds the world at its next service point (<see cref="Submit"/>'s checks); without the
    /// thread at once. Unlike <see cref="Submit"/> it never makes the main thread wait for the world.
    /// </summary>
    public CommandTicket Post(IGameCommand command, bool force = false)
    {
        var ticket = new CommandTicket(command, force);
        if (!threaded)
        {
            ticket.Complete(Submit(command, force));
            return ticket;
        }
        CheckMainThread();
        lock (requests) posted.Add(ticket);
        return ticket;
    }

    // the posted commands, by the thread that holds the world
    void ServeInbox()
    {
        lock (requests)
        {
            if (posted.Count == 0) return;
            serving.AddRange(posted);
            posted.Clear();
        }
        foreach (var t in serving) t.Complete(SubmitHere(t.Command, t.Force));
        serving.Clear();
    }
}
