using System.Text;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A command known to the mod set: its id and owner, the record type, the wire id, the original's id and event layout
/// when it has them, and the shape its fields are written in.
/// </summary>
public sealed class CommandType
{
    internal CommandType(string id, string owner, Type type, uint wireId, uint? original, int version, RecordShape shape)
    {
        Id = id;
        Owner = owner;
        Type = type;
        WireId = wireId;
        Original = original;
        Version = version;
        Shape = shape;
    }

    public string Id { get; }

    /// <summary>
    /// The mod that declares it, or <c>engine</c>.
    /// </summary>
    public string Owner { get; }

    public Type Type { get; }

    /// <summary>
    /// The number that names the command in the remake's own packages: the original's id, else a hash of the id with the
    /// top bit set (docs/remake/mods.md §6.7), so it never meets an original id.
    /// </summary>
    public uint WireId { get; }

    /// <summary>
    /// The original's command id (<see cref="GameCommandAttribute.Original"/>), null for a command the original does not have: the
    /// command's stable <see cref="WireId"/>, and the name the session looks a base command up by (the leaver's 0x2002B).
    /// </summary>
    public uint? Original { get; }
    public int Version { get; }

    /// <summary>
    /// <see cref="GameCommandAttribute.Watcher"/>: a watching seat may send it.
    /// </summary>
    public bool Watcher { get; init; }
    public RecordShape Shape { get; }

    public override string ToString() =>
        $"{Id} (wire 0x{WireId:x8}{(Original is { } o ? $", original 0x{o:x5}" : "")}, v{Version}, {(Shape.Signature.Length == 0 ? "no fields" : Shape.Signature)})";

    /// <summary>
    /// The wire id of a command without an original id: FNV-1a over the id's UTF-8 bytes, top bit set.
    /// </summary>
    public static uint HashWireId(string id)
    {
        uint h = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(id)) h = (h ^ b) * 16777619;
        return h | 0x80000000;
    }
}

/// <summary>
/// The game commands of a mod set (docs/remake/sim-boundary.md §7): every record with <see cref="GameCommandAttribute"/> in
/// the engine and in the mods' simulation assemblies, rebuilt whenever the mod set changes. It encodes and decodes
/// commands in the remake's form (the wire id, then the fields as a block, <see cref="RecordShape"/>), the one form of every
/// command on the wire (docs/remake/multiplayer.md §2 "One wire form"), in command logs and in saves.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class CommandRegistry
{
    readonly List<CommandType> types = new();
    readonly Dictionary<Type, CommandType> byType = new();
    readonly Dictionary<string, CommandType> byId = new(StringComparer.Ordinal);
    readonly Dictionary<uint, CommandType> byWire = new();
    readonly Dictionary<uint, CommandType> byOriginal = new();

    /// <summary>
    /// The commands, ordered by id.
    /// </summary>
    public IReadOnlyList<CommandType> Types => types;

    /// <summary>
    /// Adds the commands among <c>types</c>, declared by <c>owner</c>; problems go to <c>diagnostics</c> as
    /// <c>[owner] ...</c> lines.
    /// </summary>
    internal void Add(string owner, IEnumerable<Type> candidates, Diagnostics diagnostics)
    {
        foreach (var t in candidates)
        {
            if (t.GetCustomAttributes(typeof(GameCommandAttribute), false).FirstOrDefault() is not GameCommandAttribute a) continue;
            var where = t.FullName ?? t.Name;
            if (!typeof(IGameCommand).IsAssignableFrom(t)) { diagnostics.Error(owner, $"{where}: a [GameCommand] must implement IGameCommand"); continue; }
            if (!a.Id.StartsWith(owner + ".", StringComparison.Ordinal))
            {
                diagnostics.Error(owner, $"{where} declares the command {a.Id}, which is outside its own namespace \"{owner}.\"");
                continue;
            }
            if (byId.TryGetValue(a.Id, out var same)) { diagnostics.Error(owner, $"{where} declares the command {a.Id} a second time (first: {same.Type.FullName})"); continue; }
            if (a.Version < 1) { diagnostics.Error(owner, $"{a.Id}: version {a.Version}; versions start at 1"); continue; }
            RecordShape shape;
            try { shape = RecordShape.Of(t); }
            catch (InvalidDataException e) { diagnostics.Error(owner, $"{a.Id}: {e.Message}"); continue; }
            uint? original = a.Original != 0 ? (uint)a.Original : null;
            if (original is { } o && byOriginal.TryGetValue(o, out var taken)) { diagnostics.Error(owner, $"{a.Id} claims the original id 0x{o:x5}, which {taken.Id} has"); continue; }
            uint wire = original ?? CommandType.HashWireId(a.Id);
            if (byWire.TryGetValue(wire, out var clash)) { diagnostics.Error(owner, $"{a.Id} and {clash.Id} have the same wire id 0x{wire:x8}; rename one"); continue; }
            var type = new CommandType(a.Id, owner, t, wire, original, a.Version, shape) { Watcher = a.Watcher };
            types.Add(type);
            byType[t] = type;
            byId[a.Id] = type;
            byWire[wire] = type;
            if (original is { } oo) byOriginal[oo] = type;
        }
        types.Sort((x, y) => string.CompareOrdinal(x.Id, y.Id));
    }

    /// <summary>
    /// The command type of <paramref name="command"/>; an <c>ArgumentException</c> for a record that is no command of this mod set.
    /// </summary>
    public CommandType Of(IGameCommand command) => Of(command.GetType());

    /// <summary>
    /// The command type of the record type <paramref name="type"/>; an <c>ArgumentException</c> for a type that is no command of
    /// this mod set.
    /// </summary>
    public CommandType Of(Type type) =>
        byType.TryGetValue(type, out var t) ? t : throw new ArgumentException($"{type.FullName} is no command of this mod set (a record with [GameCommand] in a loaded simulation assembly)");

    /// <summary>
    /// The command of the id (<c>core.game.build</c>), false when the mod set has none.
    /// </summary>
    public bool TryGet(string id, out CommandType type) => byId.TryGetValue(id, out type!);

    /// <summary>
    /// The command of the wire id (<see cref="CommandType.WireId"/>), false when the mod set has none.
    /// </summary>
    public bool TryGetByWireId(uint wire, out CommandType type) => byWire.TryGetValue(wire, out type!);

    /// <summary>
    /// The command of the original's event id, false when no command of the mod set claims it.
    /// </summary>
    public bool TryGetByOriginal(uint original, out CommandType type) => byOriginal.TryGetValue(original, out type!);

    /// <summary>
    /// A command in the remake's form: its wire id, then its fields as a block.
    /// </summary>
    public void Write(SimBinaryWriter w, IGameCommand command)
    {
        var type = Of(command);
        w.VarUInt(type.WireId);
        var payload = new SimBinaryWriter();
        type.Shape.Write(payload, command);
        w.Block(payload.Written);
    }

    /// <summary>
    /// A command written by <see cref="Write"/>; an unknown wire id or malformed fields are an <c>InvalidDataException</c>.
    /// </summary>
    public (CommandType Type, IGameCommand Command) Read(SimBinaryReader r)
    {
        uint wire = checked((uint)r.VarUInt());
        if (!byWire.TryGetValue(wire, out var type)) throw new InvalidDataException($"no command has the wire id 0x{wire:x8}");
        return (type, (IGameCommand)type.Shape.Read(r.Block(), versioned: true));
    }

    /// <summary>
    /// <see cref="Write"/> into a block of its own.
    /// </summary>
    public byte[] Encode(IGameCommand command)
    {
        var w = new SimBinaryWriter();
        Write(w, command);
        return w.ToArray();
    }

    /// <summary>
    /// A command encoded by <see cref="Encode"/>; bytes after it are an <c>InvalidDataException</c>.
    /// </summary>
    public IGameCommand Decode(byte[] data)
    {
        var r = new SimBinaryReader(data);
        var (_, command) = Read(r);
        if (!r.AtEnd) throw new InvalidDataException($"{r.Remaining} bytes after the command");
        return command;
    }
}
