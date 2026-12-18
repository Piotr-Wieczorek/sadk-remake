using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// Where a command ran (docs/remake/sim-boundary.md §4.1): between two ticks (offline, after tick <c>Tick</c>, with that
/// tick's counter), or at the start of tick <c>Tick</c> that closes a net tick (network), before its systems.
/// </summary>
public enum CommandPhase : byte
{
    BetweenTicks = 0,
    NetTickBoundary = 1,
}

/// <summary>
/// A command as it ran, refused ones included: they ran their validation on every machine.
/// </summary>
public sealed record LoggedCommand(int Tick, CommandPhase Phase, int Sender, IGameCommand Command);

/// <summary>
/// The world's check taken when net tick <c>NetTick</c> began, at logic tick <c>Tick</c> (-1: the world as built;
/// <see cref="World.ComputeNetTickCheck"/>).
/// </summary>
public readonly record struct LoggedChecksum(int NetTick, int Tick, NetTickCheck Value);

/// <summary>
/// What a log's header holds: enough to load the same mod set and build the same world before the commands are read.
/// </summary>
/// <param name="Setup">the setup the session's world was built from</param>
/// <param name="Identity">what the session ran with, as far as the log's format records it</param>
/// <param name="StartTick">the tick of the world the log begins from (<see cref="CommandLog.StartTick"/>)</param>
public sealed record CommandLogHeader(MatchSetup Setup, MatchIdentity Identity, int StartTick = 0);

/// <summary>
/// The record of a session (docs/remake/sim-boundary.md §4.1): every command in the order it ran, with its tick and
/// phase, and the check of every net tick (<see cref="NetTickCheck"/>); with the setup and the mod set it is all a replay needs, since the
/// simulation is a function of initial state and command stream (§2). The original records nothing of the kind: offline
/// its commands run inside the interface call and cannot be replayed from tick stamps alone (game-commands.md §8).
/// <para>
/// File form (<c>.sadkreplay</c>), in the simulation's binary form (<see cref="SimBinaryWriter"/>): the magic
/// <c>SADKCLOG</c> and a format version (u16; 2 since the setup carries the map and the slots, 3 since it carries the network
/// flag, 4 since it carries the god players, 5 since it carries the game rules, 6 since it carries the whole
/// <see cref="MatchIdentity"/>, 7 since its setup carries the chosen victory condition, 8 since its identity carries the engine's
/// version and the match settings the session runs with (<see cref="MatchIdentity.MatchSettings"/>, fixed for the match), 9 for a match with the map's C# script, whose setup and identity say so
/// (<see cref="MatchSetup.Form"/> 6), 10 for a match with a seed of its own (<see cref="MatchSetup.MatchSeed"/>, form 7), 11 since
/// every net tick carries the remake's check (<see cref="NetTickCheck"/>) and the end the whole state hash, its header naming the
/// setup's form (a byte before the setup); 1 to 10
/// are still read, a replay of a log without match settings
/// starting with each one's default, their setups as offline sessions without gods as far as they lack the
/// fields, their identities with the registry checksum and the mods, from 5 on the rules); a header block (from 6 on the
/// match identity, then the setup; up to 5 the registry checksum, the mods as id and version, the setup, from 5 on the rules
/// with their layers; from 11 on the setup's form before the setup); the
/// end (last tick, the world's state hash at the end, <see cref="World.ComputeStateHash"/>); the command table (id, version and
/// field signature of every command used, so a command that changed incompatibly is noticed); the commands (tick, phase, sender,
/// table index, fields as a block); the checks (net tick, tick, <see cref="NetTickCheck.Write"/>).
/// </para>
/// <para>
/// A log of format 1 to 10 carries the original's checksum (<c>ComputeChecksum</c> S 00784080) at its net ticks and its end,
/// which this build no longer computes: its header and commands are read, its checksums are not (<see cref="Checked"/> is false),
/// so a replay of it runs the session again without proving it (<see cref="ReplayResult.Proven"/>).
/// </para>
/// </summary>
public sealed class CommandLog
{
    static readonly byte[] Magic = "SADKCLOG"u8.ToArray();

    /// <summary>
    /// The newest version of the file form this code writes.
    /// </summary>
    public static ushort FormatVersion => 11;

    /// <summary>
    /// The first format whose net ticks carry the remake's check (<see cref="NetTickCheck"/>) and whose end is the state hash.
    /// </summary>
    public const ushort FirstCheckedFormat = 11;

    public CommandLog(MatchSetup setup) => Setup = setup;

    public MatchSetup Setup { get; }

    /// <summary>
    /// What the session ran with (<see cref="World.Identity"/>): the registry checksum, the mods with their versions, the
    /// systems, the game rules, the startup settings, the named implementations, the engine's version and the match settings
    /// as the session started.
    /// </summary>
    public MatchIdentity Identity { get; set; } = new();

    public List<LoggedCommand> Commands { get; } = new();
    public List<LoggedChecksum> Checksums { get; } = new();

    /// <summary>
    /// The log's checks are this build's (format <see cref="FirstCheckedFormat"/> on, or a log this build wrote): a replay compares
    /// them. False for a log of an older format, whose checksums of the original's form are not read.
    /// </summary>
    public bool Checked { get; private init; } = true;

    /// <summary>
    /// The last tick the session ran when the log was finished; -1 when it ran none.
    /// </summary>
    public int EndTick { get; set; } = -1;

    /// <summary>
    /// The world's state hash when the log was finished (<see cref="World.ComputeStateHash"/>): after <see cref="EndTick"/> and the
    /// commands that ran after it.
    /// </summary>
    public uint? EndStateHash { get; set; }

    public CommandLogHeader Header => new(Setup, Identity, StartTick);

    /// <summary>
    /// The tick of the world the log begins from: 0 for a match built from its map, the save's tick for a world loaded from a save
    /// (a continued match, a player resynced from the host's world, a save the host loaded into the match). A replay of a log that
    /// begins from a save needs that save (<see cref="WorldInputs.Save"/>): the log holds the commands from there on, not the world.
    /// Written from format 11 on (0 in an older log).
    /// </summary>
    public int StartTick { get; init; }

    public void Write(Stream stream, CommandRegistry registry)
    {
        var w = new SimBinaryWriter(4096);
        w.Bytes(Magic);
        w.UInt16(FormatVersion);
        var header = new SimBinaryWriter();
        Identity.Write(header);
        header.Byte((byte)Setup.Form);
        Setup.Write(header);
        header.VarInt(StartTick);
        w.Block(header.Written);
        w.VarInt(EndTick);
        w.Bool(EndStateHash.HasValue);
        w.UInt32(EndStateHash ?? 0);
        var table = new List<CommandType>();
        var indexOf = new Dictionary<CommandType, int>();
        foreach (var c in Commands)
        {
            var type = registry.Of(c.Command);
            if (indexOf.TryAdd(type, table.Count)) table.Add(type);
        }
        w.VarUInt((ulong)table.Count);
        foreach (var t in table) { w.String(t.Id); w.VarInt(t.Version); w.String(t.Shape.Signature); }
        w.VarUInt((ulong)Commands.Count);
        var payload = new SimBinaryWriter();
        foreach (var c in Commands)
        {
            var type = registry.Of(c.Command);
            w.VarInt(c.Tick);
            w.Byte((byte)c.Phase);
            w.VarInt(c.Sender);
            w.VarUInt((ulong)indexOf[type]);
            payload.Clear();
            type.Shape.Write(payload, c.Command);
            w.Block(payload.Written);
        }
        w.VarUInt((ulong)Checksums.Count);
        foreach (var c in Checksums)
        {
            w.VarInt(c.NetTick);
            w.VarInt(c.Tick);
            c.Value.Write(w);
        }
        stream.Write(w.Written);
    }

    public void Write(string path, CommandRegistry registry)
    {
        using var f = File.Create(path);
        Write(f, registry);
    }

    static SimBinaryReader Open(byte[] data)
    {
        var r = new SimBinaryReader(data);
        if (data.Length < Magic.Length + 2 || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("no command log (the file does not start with SADKCLOG)");
        r.Bytes(Magic.Length);
        ushort version = r.UInt16();
        if (version is < 1 || version > FormatVersion) throw new InvalidDataException($"a command log of format {version}; this build reads 1..{FormatVersion}");
        return r;
    }

    static int VersionOf(byte[] data) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(Magic.Length));

    static CommandLogHeader ReadHeader(SimBinaryReader r, int version)
    {
        var h = r.Block();
        // the setup's form: the log's version up to 4; formats 5 and 6 changed the identity around a setup of form 4; 7 carries
        // a setup of form 5 (the chosen victory condition), as does 8 (an identity of form 3: the engine's version, the match settings);
        // 9 carries one of form 6 (the map's C# script), 10 one of form 7 (a seed of the match's own); from 11 on the setup's form
        // is written before it
        if (version >= 6)
        {
            var identity = MatchIdentity.Read(h);
            int form = version >= 11 ? h.Byte() : version >= 10 ? 7 : version >= 9 ? 6 : version >= 7 ? 5 : 4;
            var read = MatchSetup.Read(h, form);
            return new CommandLogHeader(read, identity, version >= 11 ? (int)h.VarInt() : 0);
        }
        var checksum = h.String() ?? "";
        var mods = new (string, string)[h.Count(2)];
        for (int i = 0; i < mods.Length; i++) mods[i] = (h.String() ?? "", h.String() ?? "");
        var setup = MatchSetup.Read(h, Math.Min(version, 4));
        List<(string, IReadOnlyList<RuleLayer>)>? rules = null;
        if (version >= 5)
        {
            rules = new();
            for (int i = h.Count(2); i > 0; i--)
            {
                string name = h.String() ?? "";
                var layers = new RuleLayer[h.Count(2)];
                for (int k = 0; k < layers.Length; k++) layers[k] = new RuleLayer(h.String() ?? "", h.String() ?? "");
                rules.Add((name, layers));
            }
        }
        return new CommandLogHeader(setup, new MatchIdentity { RegistryChecksum = checksum, Mods = mods, Rules = rules });
    }

    /// <summary>
    /// The header alone, without the mod set the commands need.
    /// </summary>
    public static CommandLogHeader ReadHeader(byte[] data) => ReadHeader(Open(data), VersionOf(data));

    /// <summary>
    /// A whole log; its commands are read with the given registry. A command the registry lacks, one written by a newer
    /// version, or one whose fields changed other than by gaining fields at the end is an <c>InvalidDataException</c>.
    /// </summary>
    public static CommandLog Read(byte[] data, CommandRegistry registry)
    {
        var r = Open(data);
        int format = VersionOf(data);
        bool checkedForm = format >= FirstCheckedFormat;
        var header = ReadHeader(r, format);
        var log = new CommandLog(header.Setup) { Identity = header.Identity, Checked = checkedForm, StartTick = header.StartTick };
        log.EndTick = (int)r.VarInt();
        bool hasEnd = r.Bool();
        uint end = r.UInt32();
        // an older log's end is the original's checksum, not a state hash
        log.EndStateHash = hasEnd && checkedForm ? end : null;
        var table = new CommandType[r.Count(3)];
        for (int i = 0; i < table.Length; i++)
        {
            var id = r.String() ?? "";
            int version = (int)r.VarInt();
            var signature = r.String() ?? "";
            if (!registry.TryGet(id, out var type)) throw new InvalidDataException($"the log uses the command {id}, which no loaded mod declares");
            if (version > type.Version) throw new InvalidDataException($"the log has {id} of version {version}; the loaded mod has version {type.Version}");
            if (!Compatible(signature, type.Shape.Signature))
                throw new InvalidDataException($"{id} changed its fields from ({signature}) to ({type.Shape.Signature}); the log cannot be read");
            table[i] = type;
        }
        int count = r.Count(4);
        for (int i = 0; i < count; i++)
        {
            int tick = (int)r.VarInt();
            var phase = (CommandPhase)r.Byte();
            if (phase is not (CommandPhase.BetweenTicks or CommandPhase.NetTickBoundary)) throw new InvalidDataException($"command {i}: phase {(byte)phase}");
            int sender = (int)r.VarInt();
            ulong index = r.VarUInt();
            if (index >= (ulong)table.Length) throw new InvalidDataException($"command {i}: table index {index} of {table.Length}");
            var type = table[index];
            var command = (IGameCommand)type.Shape.Read(r.Block(), versioned: true);
            log.Commands.Add(new LoggedCommand(tick, phase, sender, command));
        }
        int sums = r.Count(checkedForm ? 8 : 6);
        for (int i = 0; i < sums; i++)
        {
            int netTick = (int)r.VarInt(), tick = (int)r.VarInt();
            if (checkedForm) log.Checksums.Add(new LoggedChecksum(netTick, tick, NetTickCheck.Read(r)));
            // the original's checksum of an older log: read past, not kept
            else r.UInt32();
        }
        if (!r.AtEnd) throw new InvalidDataException($"{r.Remaining} bytes after the log");
        return log;
    }

    public static CommandLog Read(string path, CommandRegistry registry) => Read(File.ReadAllBytes(path), registry);

    /// <summary>
    /// The fields a log was written with against the record's now: the same, or the same followed by fields with
    /// defaults (which <see cref="RecordShape.Read"/> fills in).
    /// </summary>
    static bool Compatible(string logged, string current) =>
        logged == current || logged.Length == 0 || current.StartsWith(logged + ",", StringComparison.Ordinal);
}
