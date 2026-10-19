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
/// The checksum taken when net tick <c>NetTick</c> began, at logic tick <c>Tick</c> (-1: the world as built).
/// </summary>
public readonly record struct LoggedChecksum(int NetTick, int Tick, uint Value);

/// <summary>
/// What a log's header holds: enough to load the same mod set and build the same world before the commands are read.
/// </summary>
public sealed record CommandLogHeader(MatchSetup Setup, string RegistryChecksum, IReadOnlyList<(string Id, string Version)> Mods)
{
    /// <summary>
    /// The game rules the session ran by (<see cref="RuleSet.Record"/>); empty for a log of format 4 or older.
    /// </summary>
    public IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> Rules { get; init; } = Array.Empty<(string, IReadOnlyList<RuleLayer>)>();
}

/// <summary>
/// The record of a session (docs/remake/sim-boundary.md §4.1): every command in the order it ran, with its tick and
/// phase, and the checksum of every net tick; with the setup and the mod set it is all a replay needs, since the
/// simulation is a function of initial state and command stream (§2). The original records nothing of the kind: offline
/// its commands run inside the interface call and cannot be replayed from tick stamps alone (game-commands.md §8).
/// <para>
/// File form (<c>.sadkreplay</c>), in the simulation's binary form (<see cref="SimBinaryWriter"/>): the magic
/// <c>SADKCLOG</c> and a format version (u16; 2 since the setup carries the map and the slots, 3 since it carries the network
/// flag, 4 since it carries the god players, 5 since it carries the game rules; 1 to 4 are still read, their setups as offline
/// sessions without gods as far as they lack the fields, without rules); a header block (registry checksum, mods as id and
/// version, the setup, from 5 on the rules with their layers, <see cref="RuleSet.Record"/>); the
/// end (last tick, checksum at the end); the command table (id, version and field signature of every command used, so a
/// command that changed incompatibly is noticed); the commands (tick, phase, sender, table index, fields as a block); the
/// checksums (net tick, tick, value).
/// </para>
/// </summary>
public sealed class CommandLog
{
    static readonly byte[] Magic = "SADKCLOG"u8.ToArray();

    /// <summary>
    /// The version of the file form this code writes.
    /// </summary>
    public static ushort FormatVersion => 5;

    public CommandLog(MatchSetup setup) => Setup = setup;

    public MatchSetup Setup { get; }

    /// <summary>
    /// The registry checksum of the mod set the session ran with (docs/remake/mods.md §6.5).
    /// </summary>
    public string RegistryChecksum { get; set; } = "";

    /// <summary>
    /// The simulation mods of the session in load order, as id and version.
    /// </summary>
    public IReadOnlyList<(string Id, string Version)> Mods { get; set; } = Array.Empty<(string, string)>();

    /// <summary>
    /// The game rules of the session (<see cref="RuleSet.Record"/>): each rule's name and layers.
    /// </summary>
    public IReadOnlyList<(string Name, IReadOnlyList<RuleLayer> Layers)> Rules { get; set; } = Array.Empty<(string, IReadOnlyList<RuleLayer>)>();

    public List<LoggedCommand> Commands { get; } = new();
    public List<LoggedChecksum> Checksums { get; } = new();

    /// <summary>
    /// The last tick the session ran when the log was finished; -1 when it ran none.
    /// </summary>
    public int EndTick { get; set; } = -1;

    /// <summary>
    /// The world's checksum when the log was finished: after <see cref="EndTick"/> and the commands that ran after it.
    /// </summary>
    public uint? EndChecksum { get; set; }

    public CommandLogHeader Header => new(Setup, RegistryChecksum, Mods) { Rules = Rules };

    public void Write(Stream stream, CommandRegistry registry)
    {
        var w = new SimBinaryWriter(4096);
        w.Bytes(Magic);
        w.UInt16(FormatVersion);
        var header = new SimBinaryWriter();
        header.String(RegistryChecksum);
        header.VarUInt((ulong)Mods.Count);
        foreach (var (id, version) in Mods) { header.String(id); header.String(version); }
        Setup.Write(header);
        header.VarUInt((ulong)Rules.Count);
        foreach (var (name, layers) in Rules)
        {
            header.String(name);
            header.VarUInt((ulong)layers.Count);
            foreach (var l in layers) { header.String(l.Owner); header.String(l.Implementation); }
        }
        w.Block(header.Written);
        w.VarInt(EndTick);
        w.Bool(EndChecksum.HasValue);
        w.UInt32(EndChecksum ?? 0);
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
        foreach (var c in Checksums) { w.VarInt(c.NetTick); w.VarInt(c.Tick); w.UInt32(c.Value); }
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
        var checksum = h.String() ?? "";
        var mods = new (string, string)[h.Count(2)];
        for (int i = 0; i < mods.Length; i++) mods[i] = (h.String() ?? "", h.String() ?? "");
        // the setup's form: the log's version up to 4; format 5 added the rules after a setup of form 4
        var setup = MatchSetup.Read(h, Math.Min(version, 4));
        var rules = new List<(string, IReadOnlyList<RuleLayer>)>();
        if (version >= 5)
            for (int i = h.Count(2); i > 0; i--)
            {
                string name = h.String() ?? "";
                var layers = new RuleLayer[h.Count(2)];
                for (int k = 0; k < layers.Length; k++) layers[k] = new RuleLayer(h.String() ?? "", h.String() ?? "");
                rules.Add((name, layers));
            }
        return new CommandLogHeader(setup, checksum, mods) { Rules = rules };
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
        var header = ReadHeader(r, VersionOf(data));
        var log = new CommandLog(header.Setup) { RegistryChecksum = header.RegistryChecksum, Mods = header.Mods, Rules = header.Rules };
        log.EndTick = (int)r.VarInt();
        bool hasEnd = r.Bool();
        uint end = r.UInt32();
        log.EndChecksum = hasEnd ? end : null;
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
        int sums = r.Count(6);
        for (int i = 0; i < sums; i++) log.Checksums.Add(new LoggedChecksum((int)r.VarInt(), (int)r.VarInt(), r.UInt32()));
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
