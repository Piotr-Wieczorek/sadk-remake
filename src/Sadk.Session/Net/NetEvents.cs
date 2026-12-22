using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// The session event ids (the original's <c>NE_*</c>, names registered in S 00421bd0, network-session.md §3.6), and the
/// remake's own beside them.
/// </summary>
public static class NetEventIds
{
    public const uint UserInformation = 0x30001;
    public const uint PlayerInformation = 0x30002;
    public const uint GameInformation = 0x30003;
    public const uint GameLoaded = 0x30004;
    public const uint StartGame = 0x30005;
    public const uint ChatToAll = 0x30006;
    public const uint ChatToAllied = 0x30007;
    public const uint UserInSessionList = 0x30008;
    public const uint SendChecksum = 0x30009;
    public const uint PlayerLeavesGame = 0x3000a;
    public const uint PlayerLeftGame = 0x3000b;
    public const uint RemoveLogicData = 0x3000c;
    public const uint ChangeNetTickLength = 0x3000d;
    public const uint ClientReconnect = 0x3000e;
    public const uint HostReconnectRestart = 0x3000f;
    public const uint KickUser = 0x30010;
    public const uint PlayerReady = 0x30011;
    public const uint StartLoading = 0x30012;

    /// <summary>
    /// The remake's: a peer's per-system state hashes at a net tick (the desync report, the end of a headless run). The
    /// original has no such event; ids from 0x3f000 on are the remake's.
    /// </summary>
    public const uint StateHashes = 0x3f001;

    /// <summary>
    /// The remake's (docs/remake/multiplayer.md §5): the host holds a peer for a resync; the peer stops and answers with
    /// <see cref="ResyncReady"/> (<see cref="IntEvent"/>, the round).
    /// </summary>
    public const uint ResyncHold = 0x3f002;

    /// <summary>
    /// The remake's: a held peer stopped; every package it sent before is with the host (the session's channels keep their order).
    /// </summary>
    public const uint ResyncReady = 0x3f003;

    /// <summary>
    /// The remake's: a peer loaded the host's world and goes on from the host's tick.
    /// </summary>
    public const uint ResyncLoaded = 0x3f004;

    /// <summary>
    /// The remake's: where each player can be reached (<see cref="PeerAddressesEvent"/>), from the host to everyone, so the
    /// players find a successor when the host is gone (the original's reconnector has its peer list, §3.9).
    /// </summary>
    public const uint PeerAddresses = 0x3f005;

    /// <summary>
    /// The remake's (docs/remake/multiplayer.md §5 "Who may send what"): a player tells the host the key of its rejoin secret
    /// (<see cref="RejoinKeysEvent"/>, one entry), once it holds a slot.
    /// </summary>
    public const uint RejoinKey = 0x3f006;

    /// <summary>
    /// The remake's: the host tells everyone every player's rejoin key (<see cref="RejoinKeysEvent"/>), so whoever hosts after
    /// a host change checks a returning player's secret too.
    /// </summary>
    public const uint RejoinKeys = 0x3f007;

    /// <summary>
    /// The remake's (docs/remake/multiplayer.md §2 "The slot's values"): a player's values of its own slot
    /// (<see cref="SlotValuesEvent"/>) to the host.
    /// </summary>
    public const uint SlotValues = 0x3f008;

    /// <summary>
    /// The remake's (docs/remake/multiplayer.md §5 "The way back"): a host by a host change gives way to an earlier host of the match
    /// and tells its players to follow (<see cref="IntEvent"/>, the slot of the host to follow); they come back to that host at
    /// once, without trying this one first.
    /// </summary>
    public const uint HostMoves = 0x3f009;

    /// <summary>
    /// Whether the id is a session event (handled by the session, <c>HandleEvent</c> S 0040e560), not a game command.
    /// </summary>
    public static bool IsSession(uint type) => type is >= 0x30001 and <= 0x3ffff;
}

/// <summary>
/// The class tags of the session's events (§3.2; the factory <c>NComm_Event_CreateFromStream</c> S 00420540). The remake's
/// own classes have tags the original does not know, so an original client refuses them as it refuses any unknown class.
/// </summary>
public static class NetClassTags
{
    public const uint Event1Integer = 0x11111010;
    public const uint EventText = 0x44440101;
    public const uint EventUserLeave = 0x55550404;
    public const uint EventPlayerInformation = 0x55550606;
    public const uint EventUserInformation = 0x55551010;
    public const uint EventKickUser = 0x55553030;
    public const uint EventUserChecksum = 0x55555050;
    public const uint EventUserLeft = 0x55557070;
    public const uint EventGameInformation = 0x66660101;

    /// <summary>
    /// The remake's: <see cref="EventGameInformation"/> followed by the remake's block (the setup, the match settings).
    /// </summary>
    public const uint RemakeGameInformation = 0x5adc6601;

    /// <summary>
    /// The remake's <see cref="EventKickUser"/> with what the room needs (<see cref="KickUserEvent.Needs"/>).
    /// </summary>
    public const uint RemakeKickUser = 0x5adc3030;

    /// <summary>
    /// The remake's: a game command without an original id, in the remake's command form.
    /// </summary>
    public const uint RemakeCommand = 0x5adc0101;

    /// <summary>
    /// The remake's: <see cref="StateHashesEvent"/>.
    /// </summary>
    public const uint RemakeStateHashes = 0x5adc0202;

    /// <summary>
    /// The remake's <c>EventUserReJoinGame</c> (the original's tag 0x55550202, the GUID and the net tick): with the logic tick
    /// and the checksum of the net tick (<see cref="RejoinEvent"/>).
    /// </summary>
    public const uint RemakeUserReJoinGame = 0x5adc0203;

    /// <summary>
    /// The remake's: <see cref="PeerAddressesEvent"/>.
    /// </summary>
    public const uint RemakePeerAddresses = 0x5adc0204;

    /// <summary>
    /// The remake's: <see cref="RejoinKeysEvent"/>.
    /// </summary>
    public const uint RemakeRejoinKeys = 0x5adc0205;

    /// <summary>
    /// The remake's: <see cref="SlotValuesEvent"/>.
    /// </summary>
    public const uint RemakeSlotValues = 0x5adc0206;

    /// <summary>
    /// The remake's: a mod's session message (<see cref="SessionMessageEvent"/>); the header's type is the message name's wire id.
    /// </summary>
    public const uint RemakeSessionMessage = 0x5adc0301;
}

/// <summary>
/// An event on the wire (the original's event header, §3.2: class tag, type id, sender net id, sender slot, then the
/// payload; <c>NComm_Event_WriteToStream</c> S 004201f0).
/// </summary>
public abstract class NetEvent
{
    public uint Type;
    public uint SenderId = NetIds.None;
    /// <summary>The sender's session slot, -1 unknown.</summary>
    public int SenderSlot = -1;

    protected NetEvent(uint type) => Type = type;

    public abstract uint ClassTag { get; }

    internal abstract void WritePayload(SimBinaryWriter w);

    public override string ToString() => $"{GetType().Name} 0x{Type:x5} from {SenderId:x8}/{SenderSlot}";
}

/// <summary>
/// <c>Event1Integer</c> (tag 0x11111010): one 32-bit value (0x30004, 0x3000d, 0x30011).
/// </summary>
public sealed class IntEvent(uint type, int value) : NetEvent(type)
{
    public int Value = value;
    public override uint ClassTag => NetClassTags.Event1Integer;
    internal override void WritePayload(SimBinaryWriter w) => w.Int32(Value);
}

/// <summary>
/// <c>EventText</c> (tag 0x44440101): a string (chat 0x30006, 0x30007; the user list 0x30008).
/// </summary>
public sealed class TextEvent(uint type, string text) : NetEvent(type)
{
    public string Text = text;
    public override uint ClassTag => NetClassTags.EventText;
    internal override void WritePayload(SimBinaryWriter w) => NetWire.String(w, Text);
}

/// <summary>
/// <c>EventPlayerInformation</c> (tag 0x55550606, 0x30002; <c>docs/sim/network-session.md</c> §2.8, §3.6): a player's own
/// pre-game room slot choices (tribe, team, colour, start position) sent to the host.
/// </summary>
public sealed class PlayerInformationEvent(NetGuid guid, int tribe, int team, int colour, int playerIndex) : NetEvent(NetEventIds.PlayerInformation)
{
    public NetGuid Guid = guid;
    public int Tribe = tribe;
    public int Team = team;
    public int Colour = colour;
    public int PlayerIndex = playerIndex;
    public override uint ClassTag => NetClassTags.EventPlayerInformation;

    internal override void WritePayload(SimBinaryWriter w)
    {
        NetWire.Guid(w, Guid);
        w.Int32(Tribe);
        w.Int32(Team);
        w.Int32(Colour);
        w.Int32(PlayerIndex);
    }
}

/// <summary>
/// <c>EventUserInformation</c> (tag 0x55551010, 0x30001; <c>Serialize</c> S 00409950, reader S 00420230): what a joiner
/// tells the host.
/// </summary>
public sealed class UserInformationEvent() : NetEvent(NetEventIds.UserInformation)
{
    public string Name = "";
    public NetGuid Guid;
    /// <summary>The protocol version (the original's build version, S 0041f230).</summary>
    public int BuildVersion;
    /// <summary>The content hash (the original's build checksum, S 0041f240).</summary>
    public int BuildChecksum;
    public int ConnectionType;
    public int Tribe;
    public int AvatarTribeGenderLevel;
    public uint AvatarColors;
    public int AvatarId;
    public byte[] PasswordMd5 = new byte[16];

    public override uint ClassTag => NetClassTags.EventUserInformation;

    internal override void WritePayload(SimBinaryWriter w)
    {
        NetWire.String(w, Name);
        NetWire.Guid(w, Guid);
        w.Int32(BuildVersion);
        w.Int32(BuildChecksum);
        w.Int32(ConnectionType);
        w.Int32(Tribe);
        w.Int32(AvatarTribeGenderLevel);
        w.UInt32(AvatarColors);
        w.Int32(AvatarId);
        w.Bytes(PasswordMd5);
    }
}

/// <summary>
/// <c>EventKickUser</c> (tag 0x55553030, 0x30010): the reason text. A refused joiner of a remake's room also gets what the room needs
/// (<see cref="Needs"/>); it then travels under <see cref="NetClassTags.RemakeKickUser"/>, the original's payload first.
/// </summary>
public sealed class KickUserEvent(string reason) : NetEvent(NetEventIds.KickUser)
{
    public string Reason = reason;

    /// <summary>
    /// What the room needs of a player, for one who was refused over it.
    /// </summary>
    public RoomNeeds? Needs;

    public override uint ClassTag => Needs is null ? NetClassTags.EventKickUser : NetClassTags.RemakeKickUser;

    internal override void WritePayload(SimBinaryWriter w)
    {
        NetWire.String(w, Reason);
        if (Needs is null) return;
        NetWire.String(w, Needs.MapName);
        NetWire.String(w, Needs.ToText(short.MaxValue));
    }

    internal static KickUserEvent ReadRemake(SimBinaryReader r)
    {
        var reason = NetWire.String(r);
        var map = NetWire.String(r);
        return new KickUserEvent(reason) { Needs = RoomNeeds.Parse(NetWire.String(r), map) };
    }
}

/// <summary>
/// <c>EventUserChecksum</c> (tag 0x55555050, 0x30009): the net tick, the sender's check of it and the sender's GUID. The original
/// carries its checksum (a u32) where the remake carries its check (<see cref="NetTickCheck.Write"/>: the random generator, the id
/// counter, the part in turn and its hash; docs/remake/multiplayer.md §6), since protocol <c>0x5adc0005</c>.
/// </summary>
public sealed class UserChecksumEvent(int tick, NetTickCheck checksum, NetGuid guid) : NetEvent(NetEventIds.SendChecksum)
{
    public int Tick = tick;
    public NetTickCheck Checksum = checksum;
    public NetGuid Guid = guid;
    public override uint ClassTag => NetClassTags.EventUserChecksum;

    internal override void WritePayload(SimBinaryWriter w)
    {
        w.Int32(Tick);
        Checksum.Write(w);
        NetWire.Guid(w, Guid);
    }
}

/// <summary>
/// <c>EventUserLeave</c> (tag 0x55550404, 0x3000a): the leaver's GUID.
/// </summary>
public sealed class UserLeaveEvent(NetGuid guid) : NetEvent(NetEventIds.PlayerLeavesGame)
{
    public NetGuid Guid = guid;
    public override uint ClassTag => NetClassTags.EventUserLeave;
    internal override void WritePayload(SimBinaryWriter w) => NetWire.Guid(w, Guid);
}

/// <summary>
/// <c>EventUserLeft</c> (tag 0x55557070, 0x3000b): the leaver's player index, net id and GUID.
/// </summary>
public sealed class UserLeftEvent(int playerIndex, uint netId, NetGuid guid) : NetEvent(NetEventIds.PlayerLeftGame)
{
    public int PlayerIndex = playerIndex;
    public uint NetId = netId;
    public NetGuid Guid = guid;
    public override uint ClassTag => NetClassTags.EventUserLeft;

    internal override void WritePayload(SimBinaryWriter w)
    {
        w.Int32(PlayerIndex);
        w.UInt32(NetId);
        NetWire.Guid(w, Guid);
    }
}

/// <summary>
/// <c>EventGameInformation</c> (tag 0x66660101; 0x30003, 0x30005, 0x3000f, 0x30012): the whole session description. With
/// the remake's part it travels under <see cref="NetClassTags.RemakeGameInformation"/>, the original's payload first.
/// </summary>
public sealed class GameInformationEvent(uint type, SessionDescription description) : NetEvent(type)
{
    public SessionDescription Description = description;

    public override uint ClassTag => Description.Setup is null && Description.MatchSettings is null && Description.Needs is null
        && Description.Save is null && Description.AutosaveSeconds == 0 && !Description.HasSlotValues && !Description.MatchId.IsValid
        ? NetClassTags.EventGameInformation : NetClassTags.RemakeGameInformation;

    internal override void WritePayload(SimBinaryWriter w)
    {
        Description.WriteOriginal(w);
        if (ClassTag == NetClassTags.RemakeGameInformation) Description.WriteRemake(w);
    }
}

/// <summary>
/// The remake's per-system state hashes of a peer (<see cref="World.ComputeStateHashes"/>) at a tick: sent by every peer
/// when the checksums stop agreeing, so each can name the systems that differ; also at the end of a headless run.
/// </summary>
public sealed class StateHashesEvent(StateHashKind kind, int tick, IReadOnlyList<(string Id, uint Hash)> hashes) : NetEvent(NetEventIds.StateHashes)
{
    public StateHashKind Kind = kind;
    public int Tick = tick;
    public IReadOnlyList<(string Id, uint Hash)> Hashes = hashes;
    public override uint ClassTag => NetClassTags.RemakeStateHashes;

    internal override void WritePayload(SimBinaryWriter w)
    {
        w.Byte((byte)Kind);
        w.Int32(Tick);
        w.VarUInt((ulong)Hashes.Count);
        foreach (var (id, hash) in Hashes)
        {
            w.String(id);
            w.UInt32(hash);
        }
    }
}

/// <summary>
/// 0x3000e (<c>NE_InGame_ClientReconnect</c>, network-session.md §3.9): a player whose host was lost comes back, to the old host or
/// to the successor. The original's <c>EventUserReJoinGame</c> carries the GUID and the net tick the player froze at; the remake's adds
/// the logic tick and its check of that net tick (<see cref="NetTickCheck"/>), so the host tells a player that froze where it did from one that did not
/// (that one is resynced, where the original kicks it with <c>!COULD NOT RECONNECT</c>).
/// <para>
/// The GUID is public (every game information carries it), so it names the slot but does not prove the player: the remake's event
/// also carries the player's rejoin secret (<see cref="Secret"/>), which the host checks against the key the player sent when it
/// took its slot (<see cref="RejoinKeysEvent"/>). The original takes the GUID's word.
/// </para>
/// </summary>
public sealed class RejoinEvent(NetGuid guid, int netTick, int tick, NetTickCheck checksum, byte[] secret) : NetEvent(NetEventIds.ClientReconnect)
{
    /// <summary>The bytes of a rejoin secret.</summary>
    public const int SecretBytes = 16;

    public NetGuid Guid = guid;
    public int NetTick = netTick;
    public int Tick = tick;
    public NetTickCheck Checksum = checksum;

    /// <summary>
    /// The secret this player made for the session (<see cref="SecretBytes"/> bytes), sent only to the host it comes back to.
    /// </summary>
    public byte[] Secret = secret;

    public override uint ClassTag => NetClassTags.RemakeUserReJoinGame;

    internal override void WritePayload(SimBinaryWriter w)
    {
        NetWire.Guid(w, Guid);
        w.Int32(NetTick);
        w.Int32(Tick);
        Checksum.Write(w);
        w.Bytes(Secret.AsSpan(0, SecretBytes));
    }
}

/// <summary>
/// The rejoin keys (<see cref="NetEventIds.RejoinKey"/> from a player to the host, <see cref="NetEventIds.RejoinKeys"/> from the
/// host to everyone): per player its GUID and the key of its rejoin secret (<see cref="KeyOf"/>), a hash that does not give the
/// secret away, so the list may go to everyone and a successor host checks a returning player by it.
/// </summary>
public sealed class RejoinKeysEvent(uint type, IReadOnlyList<(NetGuid Guid, byte[] Key)> keys) : NetEvent(type)
{
    /// <summary>The bytes of a key.</summary>
    public const int KeyBytes = 16;

    public IReadOnlyList<(NetGuid Guid, byte[] Key)> Keys = keys;

    public override uint ClassTag => NetClassTags.RemakeRejoinKeys;

    /// <summary>
    /// The key of a secret: the first <see cref="KeyBytes"/> bytes of its SHA-256.
    /// </summary>
    public static byte[] KeyOf(ReadOnlySpan<byte> secret) => System.Security.Cryptography.SHA256.HashData(secret)[..KeyBytes];

    internal override void WritePayload(SimBinaryWriter w)
    {
        w.VarUInt((ulong)Keys.Count);
        foreach (var (guid, key) in Keys)
        {
            NetWire.Guid(w, guid);
            w.Bytes(key.AsSpan(0, KeyBytes));
        }
    }

    internal static RejoinKeysEvent Read(uint type, SimBinaryReader r)
    {
        int count = r.Count(20 + KeyBytes);
        if (count > SessionDescription.MaxSlots) throw r.Fail($"{count} rejoin keys for at most {SessionDescription.MaxSlots} slots");
        var keys = new List<(NetGuid, byte[])>(count);
        for (int i = 0; i < count; i++) keys.Add((NetWire.Guid(r), r.Bytes(KeyBytes)));
        return new RejoinKeysEvent(type, keys);
    }
}

/// <summary>
/// The remake's slot values (<see cref="NetEventIds.SlotValues"/>, docs/remake/multiplayer.md §2 "The slot's values"): a player's
/// values of its own slot, by name, to the host, which sets them on the sender's slot (taken from the link) and sends the
/// description.
/// </summary>
public sealed class SlotValuesEvent(IReadOnlyList<(string Name, string Value)> values) : NetEvent(NetEventIds.SlotValues)
{
    public IReadOnlyList<(string Name, string Value)> Values = values;
    public override uint ClassTag => NetClassTags.RemakeSlotValues;

    internal override void WritePayload(SimBinaryWriter w)
    {
        w.VarUInt((ulong)Values.Count);
        foreach (var (name, value) in Values)
        {
            w.String(name);
            w.String(value);
        }
    }

    internal static SlotValuesEvent Read(SimBinaryReader r)
    {
        int count = r.Count(2);
        if (count > SessionDescription.MaxSlotValues) throw r.Fail($"{count} values in one slot (at most {SessionDescription.MaxSlotValues})");
        var values = new (string, string)[count];
        for (int i = 0; i < count; i++) values[i] = (r.String() ?? "", r.String() ?? "");
        return new SlotValuesEvent(values);
    }
}

/// <summary>
/// Where one player can be reached: the way it came in, its address as the host sees it, its own network addresses.
/// </summary>
public sealed record PeerAddress(NetGuid Guid, LinkPath Path, System.Net.IPEndPoint? Outside, IReadOnlyList<System.Net.IPEndPoint> Locals);

/// <summary>
/// The remake's peer list (<see cref="NetEventIds.PeerAddresses"/>): the host's word on where each player can be reached, sent when
/// the match starts and when a player comes back. The original's reconnector keeps such a list in TinCat (network-session.md §3.9).
/// </summary>
public sealed class PeerAddressesEvent(IReadOnlyList<PeerAddress> peers) : NetEvent(NetEventIds.PeerAddresses)
{
    public IReadOnlyList<PeerAddress> Peers = peers;
    public override uint ClassTag => NetClassTags.RemakePeerAddresses;

    internal override void WritePayload(SimBinaryWriter w)
    {
        w.VarUInt((ulong)Peers.Count);
        foreach (var p in Peers)
        {
            NetWire.Guid(w, p.Guid);
            w.Byte((byte)p.Path);
            WriteEndPoint(w, p.Outside);
            w.VarUInt((ulong)Math.Min(p.Locals.Count, 8));
            foreach (var l in p.Locals.Take(8)) WriteEndPoint(w, l);
        }
    }

    static void WriteEndPoint(SimBinaryWriter w, System.Net.IPEndPoint? e)
    {
        var bytes = e?.Address.MapToIPv4().GetAddressBytes() ?? new byte[4];
        foreach (var b in bytes) w.Byte(b);
        w.UInt16((ushort)(e?.Port ?? 0));
    }

    internal static System.Net.IPEndPoint? ReadEndPoint(SimBinaryReader r)
    {
        var bytes = r.Bytes(4);
        int port = r.UInt16();
        return port == 0 ? null : new System.Net.IPEndPoint(new System.Net.IPAddress(bytes), port);
    }
}

/// <summary>
/// Why a peer shares its state hashes.
/// </summary>
public enum StateHashKind : byte
{
    /// <summary>At the net tick boundary where the checksums stopped agreeing (<see cref="StateHashesEvent.Tick"/> is the net tick).</summary>
    Desync = 0,
    /// <summary>At a tick a tool names (<see cref="StateHashesEvent.Tick"/> is the logic tick): the end of a headless run.</summary>
    Checkpoint = 1,
    /// <summary>
    /// The world as built, at the match start: what differs then is per machine (the local and the remote human slot kinds,
    /// <see cref="MatchSetup"/>'s <c>SlotKind</c>), and a later report marks those systems.
    /// </summary>
    Build = 2,
}

/// <summary>
/// A game command on the wire, every one in the remake's form (<see cref="NetClassTags.RemakeCommand"/>: the header with the
/// command's wire id, then <see cref="CommandRegistry.Write"/> as a block), whether the original has it or a mod adds it
/// (docs/remake/multiplayer.md §2 "One wire form"; the original's per-class layouts of game-commands.md §2.2 are gone with
/// crossplay).
/// </summary>
public sealed class CommandEvent(IGameCommand command) : NetEvent(0)
{
    public IGameCommand Command = command;
    public override uint ClassTag => NetClassTags.RemakeCommand;
    internal override void WritePayload(SimBinaryWriter w) => throw new NotSupportedException("written by NetCodec");
}

/// <summary>
/// The event codec: <c>NComm_Event_WriteToStream</c> S 004201f0 and the factory <c>NComm_Event_CreateFromStream</c>
/// S 00420540.
/// </summary>
public sealed class NetCodec(CommandRegistry commands, SessionMessageTable? messages = null)
{
    public CommandRegistry Commands => commands;

    /// <summary>
    /// The session message types this codec writes and reads (<see cref="SessionMessages"/>).
    /// </summary>
    public SessionMessageTable Messages { get; } = messages ?? SessionMessageTable.Empty;

    /// <summary>
    /// Writes an event: class tag, type id, sender net id, sender slot, payload.
    /// </summary>
    public void Write(SimBinaryWriter w, NetEvent e)
    {
        if (e is CommandEvent c)
        {
            var type = commands.Of(c.Command);
            w.UInt32(NetClassTags.RemakeCommand);
            w.UInt32(type.WireId);
            w.UInt32(c.SenderId);
            w.Int32(c.SenderSlot);
            w.Block(commands.Encode(c.Command));
            return;
        }
        if (e is SessionMessageEvent m)
        {
            if (!Messages.TryGet(m.Message.GetType(), out _, out uint wire) || !Messages.TryGet(wire, out _, out _, out var shape))
                throw new InvalidOperationException($"{m.Message.GetType().FullName} is no session message of this session (SessionMessages.Registry)");
            w.UInt32(NetClassTags.RemakeSessionMessage);
            w.UInt32(wire);
            w.UInt32(m.SenderId);
            w.Int32(m.SenderSlot);
            var fields = new SimBinaryWriter();
            shape.Write(fields, m.Message);
            w.Block(fields.Written);
            return;
        }
        w.UInt32(e.ClassTag);
        w.UInt32(e.Type);
        w.UInt32(e.SenderId);
        w.Int32(e.SenderSlot);
        e.WritePayload(w);
    }

    public byte[] Encode(NetEvent e)
    {
        var w = new SimBinaryWriter();
        Write(w, e);
        return w.ToArray();
    }

    /// <summary>
    /// Reads one event. A class the codec does not know, or a payload that does not parse, throws
    /// <see cref="InvalidDataException"/> (the original's factory returns false and its package execution stops there).
    /// </summary>
    public NetEvent Read(SimBinaryReader r)
    {
        if (r.Remaining < 16) throw r.Fail("an event header needs 16 bytes");
        var head = r.Peek(8);
        uint tag = BitConverter.ToUInt32(head[..4]);
        uint type = BitConverter.ToUInt32(head[4..8]);
        if (tag == NetClassTags.RemakeCommand)
        {
            r.Skip(4);
            uint wire = r.UInt32();
            uint sender = r.UInt32();
            int slot = r.Int32();
            var data = r.Block();
            var command = commands.Decode(data.Bytes(data.Remaining));
            if (commands.Of(command).WireId != wire) throw r.Fail($"command 0x{wire:x8} decodes as another command");
            return new CommandEvent(command) { Type = wire, SenderId = sender, SenderSlot = slot };
        }
        if (tag == NetClassTags.RemakeSessionMessage)
        {
            r.Skip(8);
            uint sender = r.UInt32();
            int slot = r.Int32();
            var fields = r.Block();
            if (!Messages.TryGet(type, out var name, out var kind, out var shape))
                throw r.Fail($"no session message has the wire id 0x{type:x8} (a mod this peer does not have?)");
            return new SessionMessageEvent(name, shape.Read(fields, versioned: true)) { SenderId = sender, SenderSlot = slot, Sender = kind.Sender };
        }
        // a game command in an original class (protocol 5 and before): refused, commands travel in the remake's form
        if (!NetEventIds.IsSession(type))
            throw r.Fail($"a command in the original's form (class 0x{tag:x8}, id 0x{type:x5}); commands travel in the remake's form");
        r.Skip(8);
        uint senderId = r.UInt32();
        int senderSlot = r.Int32();
        NetEvent e = tag switch
        {
            NetClassTags.Event1Integer => new IntEvent(type, r.Int32()),
            NetClassTags.EventText => new TextEvent(type, NetWire.String(r)),
            NetClassTags.EventKickUser => new KickUserEvent(NetWire.String(r)),
            NetClassTags.RemakeKickUser => KickUserEvent.ReadRemake(r),
            NetClassTags.EventUserLeave => new UserLeaveEvent(NetWire.Guid(r)),
            NetClassTags.EventPlayerInformation => new PlayerInformationEvent(NetWire.Guid(r), r.Int32(), r.Int32(), r.Int32(), r.Int32()),
            NetClassTags.EventUserChecksum => new UserChecksumEvent(r.Int32(), NetTickCheck.Read(r), NetWire.Guid(r)),
            NetClassTags.EventUserLeft => new UserLeftEvent(r.Int32(), r.UInt32(), NetWire.Guid(r)),
            NetClassTags.EventUserInformation => ReadUserInformation(r),
            NetClassTags.EventGameInformation => new GameInformationEvent(type, SessionDescription.ReadOriginal(r)),
            NetClassTags.RemakeGameInformation => ReadRemakeGameInformation(type, r),
            NetClassTags.RemakeStateHashes => ReadStateHashes(r),
            NetClassTags.RemakeUserReJoinGame => new RejoinEvent(NetWire.Guid(r), r.Int32(), r.Int32(), NetTickCheck.Read(r), r.Bytes(RejoinEvent.SecretBytes)),
            NetClassTags.RemakeRejoinKeys => RejoinKeysEvent.Read(type, r),
            NetClassTags.RemakePeerAddresses => ReadPeerAddresses(r),
            NetClassTags.RemakeSlotValues => SlotValuesEvent.Read(r),
            _ => throw new InvalidDataException($"unknown event class 0x{tag:x8} (type 0x{type:x5})"),
        };
        e.Type = type;
        e.SenderId = senderId;
        e.SenderSlot = senderSlot;
        return e;
    }

    public NetEvent Decode(byte[] data)
    {
        var r = new SimBinaryReader(data);
        var e = Read(r);
        if (!r.AtEnd) throw r.Fail($"{r.Remaining} bytes after the event");
        return e;
    }

    static UserInformationEvent ReadUserInformation(SimBinaryReader r) => new()
    {
        Name = NetWire.String(r),
        Guid = NetWire.Guid(r),
        BuildVersion = r.Int32(),
        BuildChecksum = r.Int32(),
        ConnectionType = r.Int32(),
        Tribe = r.Int32(),
        AvatarTribeGenderLevel = r.Int32(),
        AvatarColors = r.UInt32(),
        AvatarId = r.Int32(),
        PasswordMd5 = r.Bytes(16),
    };

    static GameInformationEvent ReadRemakeGameInformation(uint type, SimBinaryReader r)
    {
        var d = SessionDescription.ReadOriginal(r);
        d.ReadRemake(r);
        return new GameInformationEvent(type, d);
    }

    static PeerAddressesEvent ReadPeerAddresses(SimBinaryReader r)
    {
        int count = r.Count(24);
        var peers = new List<PeerAddress>(count);
        for (int i = 0; i < count; i++)
        {
            var guid = NetWire.Guid(r);
            var path = (LinkPath)r.Byte();
            var outside = PeerAddressesEvent.ReadEndPoint(r);
            int locals = r.Count(6);
            var list = new List<System.Net.IPEndPoint>(locals);
            for (int j = 0; j < locals; j++)
                if (PeerAddressesEvent.ReadEndPoint(r) is { } l) list.Add(l);
            peers.Add(new PeerAddress(guid, path, outside, list));
        }
        return new PeerAddressesEvent(peers);
    }

    static StateHashesEvent ReadStateHashes(SimBinaryReader r)
    {
        var kind = (StateHashKind)r.Byte();
        int tick = r.Int32();
        int count = r.Count(5);
        var hashes = new List<(string, uint)>(count);
        for (int i = 0; i < count; i++) hashes.Add((r.String() ?? "", r.UInt32()));
        return new StateHashesEvent(kind, tick, hashes);
    }
}
