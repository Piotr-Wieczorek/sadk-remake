using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// A kind of session message a mod adds to the network session (docs/remake/multiplayer.md §5 "Session messages"): the record
/// it travels as and who may send it. A session message is the room's and the match's talk outside the lockstep (a vote, a
/// pause request, a ready check of a mod's own): it reaches the other peers on the session's immediate channel at once, is
/// handled on the main thread, and changes no simulation state; what changes the game is a command. The record is written
/// by its fields as a command's are (<see cref="RecordShape"/>: the constructor's parameters, numbers, strings, enums, lists
/// and nested records; fields added at the end with defaults read from an older peer).
/// <code><![CDATA[
/// public sealed record PauseVote(bool Yes);
/// ctx.Register(SessionMessages.Registry, "mymod.pauseVote", SessionMessageType.Of<PauseVote>(EventSender.SlotOwner));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SessionMessageType
{
    SessionMessageType(Type record, EventSender sender)
    {
        Record = record;
        Sender = sender;
    }

    /// <summary>
    /// The record the message travels as.
    /// </summary>
    public Type Record { get; }

    /// <summary>
    /// Who may send it: <see cref="EventSender.SlotOwner"/> (a player who holds a slot; the message names that slot as its
    /// sender, whatever a peer writes), <see cref="EventSender.Host"/> (only the host) or <see cref="EventSender.Connection"/>
    /// (any connection, a slot or not). A message its sender may not send is dropped with a notice.
    /// </summary>
    public EventSender Sender { get; }

    /// <summary>
    /// A message type of the record <typeparamref name="T"/>.
    /// </summary>
    public static SessionMessageType Of<T>(EventSender sender = EventSender.SlotOwner) where T : notnull => new(typeof(T), sender);
}

/// <summary>
/// The session messages of the loaded mod set by name (docs/remake/mods.md §14.5): a mod registers its own under its id; the
/// session takes the registry's entries when it is made, so both ends of a session know the same names (their mod sets are
/// equal: the join's content hash). A message's name is its identity on the wire (its FNV-1a hash, <see cref="WireId"/>), so
/// it is the same whatever order the mods registered in.
/// <code><![CDATA[
/// ctx.Register(SessionMessages.Registry, "mymod.pauseVote", SessionMessageType.Of<PauseVote>());
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class SessionMessages
{
    /// <summary>
    /// The session message types by name.
    /// </summary>
    public static readonly RegistryKey<SessionMessageType> Registry = new("engine.sessionMessages");

    /// <summary>
    /// The number a message's name travels as: FNV-1a over its UTF-8 bytes with the top bit set (a mod command's wire id,
    /// <see cref="CommandType.HashWireId"/>).
    /// </summary>
    public static uint WireId(string name) => CommandType.HashWireId(name);
}

/// <summary>
/// A session message that arrived: its name, the record, and who sent it (its session slot, -1 for a sender without one, and
/// the player index of that slot, -1 for none).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record SessionMessageReceived(string Name, object Message, int SenderSlot, int SenderPlayer);

/// <summary>
/// Sending and receiving session messages (<see cref="SessionMessages"/>): what a mod's room or match part uses. The network
/// match offers it in its services; a network session (<see cref="NetSession.Messages"/>) is one.
/// <code><![CDATA[
/// var messages = c.Services.Get<ISessionMessages>();               // null offline
/// c.Own(messages?.On<PauseVote>((vote, from) => Count(vote, from)));
/// messages?.Send(new PauseVote(true));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public interface ISessionMessages
{
    /// <summary>
    /// Sends a message to every player of the session, this one included (its handlers run when the session next raises its
    /// events). A record no registered type has, or a session before its room, sends nothing: false.
    /// </summary>
    bool Send(object message);

    /// <summary>
    /// Sends a message to the player of one session slot (this one's own slot: handled here).
    /// </summary>
    bool Send(object message, int slot);

    /// <summary>
    /// Every message that arrives, in the order of arrival, on the session's event thread (the main thread in a match).
    /// </summary>
    IDisposable OnAny(Action<SessionMessageReceived> handler);

    /// <summary>
    /// The messages of one record type, with the sender's session slot.
    /// </summary>
    IDisposable On<T>(Action<T, int> handler) where T : notnull;
}

/// <summary>
/// The session message types a session was made with, by name and by wire id: the codec's table (<see cref="NetCodec"/>).
/// </summary>
public sealed class SessionMessageTable
{
    readonly Dictionary<uint, (string Name, SessionMessageType Type, RecordShape Shape)> byWire = new();
    readonly Dictionary<Type, (string Name, uint Wire)> byRecord = new();

    /// <summary>
    /// No message types.
    /// </summary>
    public static SessionMessageTable Empty { get; } = new(Array.Empty<RegistryEntry<SessionMessageType>>());

    /// <summary>
    /// The table of a registry's entries; two names of one wire id, two names of one record, or a record whose fields the
    /// binary form does not write are refused (<see cref="Problems"/>), and those entries left out.
    /// </summary>
    public SessionMessageTable(IEnumerable<RegistryEntry<SessionMessageType>> entries)
    {
        foreach (var e in entries)
        {
            uint wire = SessionMessages.WireId(e.Name);
            if (byWire.TryGetValue(wire, out var clash)) { problems.Add($"{e.Name} and {clash.Name} have the same wire id 0x{wire:x8}; rename one"); continue; }
            if (byRecord.TryGetValue(e.Value.Record, out var same)) { problems.Add($"{e.Name}: {e.Value.Record.FullName} is already the message {same.Name}"); continue; }
            RecordShape shape;
            try { shape = RecordShape.Of(e.Value.Record); }
            catch (InvalidDataException x) { problems.Add($"{e.Name}: {x.Message}"); continue; }
            byWire[wire] = (e.Name, e.Value, shape);
            byRecord[e.Value.Record] = (e.Name, wire);
        }
    }

    readonly List<string> problems = new();

    /// <summary>
    /// The entries refused, with the reason.
    /// </summary>
    public IReadOnlyList<string> Problems => problems;

    /// <summary>
    /// The names, in ordinal order.
    /// </summary>
    public IReadOnlyList<string> Names => byWire.Values.Select(v => v.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();

    internal bool TryGet(uint wire, out string name, out SessionMessageType type, out RecordShape shape)
    {
        if (byWire.TryGetValue(wire, out var v)) { (name, type, shape) = v; return true; }
        (name, type, shape) = ("", null!, null!);
        return false;
    }

    internal bool TryGet(Type record, out string name, out uint wire)
    {
        if (byRecord.TryGetValue(record, out var v)) { (name, wire) = v; return true; }
        (name, wire) = ("", 0);
        return false;
    }
}

/// <summary>
/// A session message on the wire (<see cref="NetClassTags.RemakeSessionMessage"/>): the event header with the name's wire id as
/// its type, then the record's fields as one block. Only the immediate channel carries it, never a tick package.
/// </summary>
public sealed class SessionMessageEvent(string name, object message) : NetEvent(SessionMessages.WireId(name))
{
    public string Name = name;
    public object Message = message;

    /// <summary>
    /// The policy of its type (who may send it), set by the codec.
    /// </summary>
    public EventSender Sender = EventSender.SlotOwner;

    public override uint ClassTag => NetClassTags.RemakeSessionMessage;
    internal override void WritePayload(SimBinaryWriter w) => throw new NotSupportedException("written by NetCodec");
}
