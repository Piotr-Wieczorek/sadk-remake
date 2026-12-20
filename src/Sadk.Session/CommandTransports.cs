using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// What a mod's transport is given (<see cref="CommandTransportKind.Wrap"/>): the match's transport as chosen so far (the offline
/// one, a replay's, the network session, or a wrapper of an earlier entry), the match's setup and the local slot.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record CommandTransportRequest(ICommandTransport Transport, MatchSetup Setup, int LocalSlot);

/// <summary>
/// A mod's transport of a match's commands: given the transport chosen so far, returns the one the match runs on (the same to
/// stay out of this match, a <see cref="CommandTransportWrapper"/> to record, filter or delay commands, or a transport of its
/// own, a spectator's or a hotseat's).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record CommandTransportKind(Func<CommandTransportRequest, ICommandTransport> Wrap);

/// <summary>
/// The mods' transports of a match's commands (docs/remake/sim-boundary.md §4.1, docs/remake/multiplayer.md §2 "Links"): the game
/// and the headless runner choose a match's transport (offline, a replay, the network session) and hand it through every entry of
/// <see cref="Registry"/> in order before the tick driver takes it (<see cref="Apply"/>).
/// <code><![CDATA[
/// // a mod that counts the commands of every match
/// ctx.Register(CommandTransports.Registry, "mymod.count", new CommandTransportKind(r => new Counting(r.Transport)));
///
/// sealed class Counting(ICommandTransport inner) : CommandTransportWrapper(inner)
/// {
///     public int Count;
///     public override SubmitResult Submit(int sender, IGameCommand command) { Count++; return base.Submit(sender, command); }
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class CommandTransports
{
    /// <summary>
    /// The mods' transports by name, applied in the registry's order.
    /// </summary>
    public static readonly RegistryKey<CommandTransportKind> Registry = new("engine.commandTransports");

    /// <summary>
    /// The transport a match runs on: <paramref name="transport"/> handed through every entry of <see cref="Registry"/> in order.
    /// </summary>
    public static ICommandTransport Apply(ICommandTransport transport, MatchSetup setup, int localSlot)
    {
        foreach (var entry in Registry.Current.Entries)
            transport = entry.Value.Wrap(new CommandTransportRequest(transport, setup, localSlot)) ?? transport;
        return transport;
    }
}

/// <summary>
/// A transport that hands every member to another (<see cref="Inner"/>): a mod's transport overrides only what it changes.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class CommandTransportWrapper(ICommandTransport inner) : ICommandTransport
{
    /// <summary>
    /// The transport this one wraps.
    /// </summary>
    public ICommandTransport Inner { get; } = inner;

    /// <inheritdoc/>
    public virtual void Start(NetTickState state, NetTickCheck check) => Inner.Start(state, check);

    /// <inheritdoc/>
    public virtual void Pump(NetTickState state) => Inner.Pump(state);

    /// <inheritdoc/>
    public virtual SubmitResult Submit(int sender, IGameCommand command) => Inner.Submit(sender, command);

    /// <inheritdoc/>
    public virtual void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into) => Inner.TakeGapCommands(state, into);

    /// <inheritdoc/>
    public virtual bool CanAdvance(NetTickState state) => Inner.CanAdvance(state);

    /// <inheritdoc/>
    public virtual void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into) => Inner.TakeBoundaryCommands(state, into);

    /// <inheritdoc/>
    public virtual void EndNetTick(NetTickState state, NetTickCheck check) => Inner.EndNetTick(state, check);

    /// <inheritdoc/>
    public virtual bool Local => Inner.Local;

    /// <inheritdoc/>
    public virtual string? Waiting => Inner.Waiting;

    /// <inheritdoc/>
    public virtual string? Hang => Inner.Hang;
}
