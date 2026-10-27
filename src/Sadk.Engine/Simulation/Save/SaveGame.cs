using System.Buffers.Binary;
using System.Text;
using Sadk.Engine.Content;
using Sadk.Formats.Container;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A save file read into memory (save-format.md §2.5): the plaintext, its map part parsed with the map loader, where the logic
/// part begins, and the remake's own part. A world is built from it with <see cref="World.Load"/>.
/// <para>
/// The layout of the plaintext is the original's up to the end of the logic part: <c>Game File Map</c> v1 with the map file's
/// sections (§3.2), then <c>Game File Logic</c> v6 with the random generator and the subsystems' sections (§3.3). The original
/// reads nothing after its chests, and the remake appends its own part there: the tag <c>Remake Save</c> v3 with the match's
/// identity (<see cref="MatchIdentity"/>: the registry's checksum, the mods with their versions, the systems, the game rules
/// with their layers, the startup settings; v2 has the checksum, the systems and the rules, v1 no rules), the match setup,
/// the session values and the extension sections
/// (<see cref="SavePart.Extension"/>), each under its system's id and with its length; then a 16-byte footer, <c>SADKSAVE</c>,
/// the offset of the remake part and the footer's version, so the remake part is found without reading the logic part.
/// A save without the footer is one of the original's.
/// </para>
/// </summary>
public sealed class SaveGame
{
    /// <summary>
    /// The footer's magic.
    /// </summary>
    public static ReadOnlySpan<byte> FooterMagic => "SADKSAVE"u8;

    /// <summary>
    /// The version of the remake part (<c>Remake Save</c>).
    /// </summary>
    public const int RemakeVersion = 3;

    /// <summary>
    /// The extension of the files the game writes (the original's map type 110, <c>.aav</c>; save-format.md §2.6).
    /// </summary>
    public const string FileExtension = ".aav";

    SaveGame(byte[] data, S2mMap map, int logicOffset)
    {
        Data = data;
        Map = map;
        LogicOffset = logicOffset;
    }

    /// <summary>
    /// The plaintext.
    /// </summary>
    public byte[] Data { get; }

    /// <summary>
    /// The map part, as the map loader reads it.
    /// </summary>
    public S2mMap Map { get; }

    /// <summary>
    /// The offset of the <c>Game File Logic</c> tag.
    /// </summary>
    public int LogicOffset { get; }

    /// <summary>
    /// The version of the <c>Game File Logic</c> tag.
    /// </summary>
    public int LogicVersion { get; private set; }

    /// <summary>
    /// The offset of the remake part (where the logic part must end); -1 for one of the original's saves.
    /// </summary>
    public int RemakeOffset { get; private set; } = -1;

    /// <summary>
    /// The setup of the match as it was started; null for one of the original's saves.
    /// </summary>
    public MatchSetup? Setup { get; private set; }

    /// <summary>
    /// What the saving world ran with (<see cref="World.Identity"/>), as far as the remake part's version records it; null for
    /// one of the original's saves.
    /// </summary>
    public MatchIdentity? Identity { get; private set; }

    public int GameSpeed { get; private set; } = 1;
    public int NetTickLength { get; private set; } = 1;

    /// <summary>
    /// The extension sections by system id: offset and length in <see cref="Data"/>.
    /// </summary>
    public IReadOnlyDictionary<string, (int Offset, int Length)> Extensions { get; private set; } =
        new Dictionary<string, (int, int)>();

    /// <summary>
    /// The tick the save was written after (the logic system's tick counter, map-format.md §4.3).
    /// </summary>
    public int Tick => unchecked((int)Map.TickCounter);

    /// <summary>
    /// The setup a world is built from to load the save: the stored one, or for one of the original's saves one made from the
    /// map part's <c>MapInfo</c> (the slots as <c>StartPendingMap</c> S 005d9fd0 sets them up), always with the map type
    /// <see cref="MapTypes.Save"/> (no new players, no <c>onStarted</c>; save-format.md §3.8).
    /// </summary>
    public MatchSetup LoadSetup => (Setup ?? FromMapInfo(Map)) with { MapType = MapTypes.Save };

    static MatchSetup FromMapInfo(S2mMap map) => new()
    {
        Map = new MapRef("maps/" + map.Info.Name + ".sadkmap", ""),
        WinCondition = map.Info.WinCondition,
        Slots = Enumerable.Range(0, MatchSetup.SlotCount).Select(i =>
        {
            var (tribe, colour, team, ai) = map.Info.Players[i];
            return new MatchSlot((SlotKind)Math.Clamp(map.Info.PlayerController[i], 0, 3), tribe, colour, team, ai, map.Info.PlayerNames[i] ?? "");
        }).ToArray(),
    };

    /// <summary>
    /// Reads a save's plaintext: the footer and the remake part, then the map part with the registry's doodad lifetimes
    /// (<see cref="MatchMaps.Parse"/>).
    /// </summary>
    public static SaveGame Parse(byte[] plain, Registry.Registry registry)
    {
        var map = S2mReader.ParseMapPart(plain, id => registry.TryGetById(BaseKinds.Doodad, id, out var d) && d.Definition is DoodadDef { LifeTime: >= 0 },
            out int logic);
        var save = new SaveGame(plain, map, logic);
        save.ReadRemakePart(registry);
        return save;
    }

    /// <summary>
    /// Reads a save file: a container is decrypted under its own name (a <c>.aav</c> under any name), a plain file is taken as
    /// the plaintext (the install's one <c>C02.sav</c> is one, save-format.md §2.6).
    /// </summary>
    public static SaveGame ReadFile(string path, Registry.Registry registry) => Parse(SadkContainer.ReadFile(path), registry);

    /// <summary>
    /// Writes a save's plaintext into a container keyed by the file's name, through a temporary file that then replaces the
    /// target (the original truncates and writes in place, save-format.md §9).
    /// </summary>
    public static void WriteFile(string path, ReadOnlySpan<byte> plain)
    {
        var blob = SadkContainer.Encrypt(plain, Path.GetFileName(path));
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, blob);
        File.Move(temp, path, overwrite: true);
    }

    internal void SetLogicVersion(int version) => LogicVersion = version;

    void ReadRemakePart(Registry.Registry registry)
    {
        var d = Data;
        if (d.Length < 16 || !d.AsSpan(d.Length - 16, 8).SequenceEqual(FooterMagic)) return;
        int offset = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(d.Length - 8));
        int footer = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(d.Length - 4));
        if (footer != 1) throw new SaveFormatException($"a save footer of version {footer}");
        if (offset < LogicOffset || offset > d.Length - 16) throw new SaveFormatException($"the remake part at 0x{offset:x} lies outside the save");
        RemakeOffset = offset;
        var r = new SaveReader(d, offset, d.Length - 16 - offset, registry);
        int version = r.Section("Remake Save", 1, 2, RemakeVersion);
        Identity = version >= 3 ? ReadIdentity(r.Block()) : ReadIdentityV2(r, version);
        var setup = r.Block();
        int setupVersion = setup.Int32();
        var bytes = setup.Bytes(setup.Remaining);
        Setup = MatchSetup.Read(new SimBinaryReader(bytes), setupVersion);
        GameSpeed = r.Int32();
        NetTickLength = r.Int32();
        var extensions = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        for (int n = r.Count(8); n > 0; n--)
        {
            string id = r.String();
            int length = r.Count();
            int at = r.Position;
            r.Bytes(length);
            if (!extensions.TryAdd(id, (at, length))) throw r.Fail($"the extension section {id} twice");
        }
        Extensions = extensions;
        r.ExpectEnd("the remake part");
    }

    /// <summary>
    /// The identity of the remake part from version 3 on: a block with <see cref="MatchIdentity.Write"/>'s form.
    /// </summary>
    static MatchIdentity ReadIdentity(SaveReader block)
    {
        var r = new SimBinaryReader(block.Bytes(block.Remaining));
        var identity = MatchIdentity.Read(r);
        if (!r.AtEnd) throw block.Fail($"{r.Remaining} bytes after the match identity");
        return identity;
    }

    /// <summary>
    /// The identity of the remake part's versions 1 and 2: the registry's checksum and the systems (id, owner); from version 2
    /// on the game rules with their layers.
    /// </summary>
    static MatchIdentity ReadIdentityV2(SaveReader r, int version)
    {
        string checksum = r.String();
        var systems = new (string, string)[r.Count(8)];
        for (int i = 0; i < systems.Length; i++) systems[i] = (r.String(), r.String());
        (string, IReadOnlyList<RuleLayer>)[]? rules = null;
        if (version >= 2)
        {
            rules = new (string, IReadOnlyList<RuleLayer>)[r.Count(8)];
            for (int i = 0; i < rules.Length; i++)
            {
                string name = r.String();
                var layers = new RuleLayer[r.Count(8)];
                for (int k = 0; k < layers.Length; k++) layers[k] = new RuleLayer(r.String(), r.String());
                rules[i] = (name, layers);
            }
        }
        return new MatchIdentity { RegistryChecksum = checksum, Systems = systems, Rules = rules };
    }

    /// <summary>
    /// The remake part and the footer for a world's save (<see cref="World.Save(Stream, LogicClock, IMessageArchive)"/>).
    /// </summary>
    internal static void WriteRemakePart(SaveWriter w, World world, IReadOnlyList<(string Id, byte[] Bytes)> extensions)
    {
        int offset = w.Length;
        w.Section("Remake Save", RemakeVersion);
        w.Block(b =>
        {
            var identity = new SimBinaryWriter();
            world.Identity.Write(identity);
            b.Bytes(identity.Written);
        });
        w.Block(b =>
        {
            b.Int32(MatchSetup.FormatVersion);
            var setup = new SimBinaryWriter();
            world.StartSetup.Write(setup);
            b.Bytes(setup.Written);
        });
        w.Int32(world.Session.GameSpeed);
        w.Int32(world.Session.NetTickLength);
        w.Count(extensions.Count);
        foreach (var (id, bytes) in extensions)
        {
            w.String(id);
            w.Count(bytes.Length);
            w.Bytes(bytes);
        }
        w.Bytes(FooterMagic);
        w.Int32(offset);
        w.Int32(1);
    }

    /// <summary>
    /// A reader over an extension section's bytes, or null when the save has none for the id.
    /// </summary>
    public SaveReader? Extension(string systemId, Registry.Registry? registry) =>
        Extensions.TryGetValue(systemId, out var e) ? new SaveReader(Data, e.Offset, e.Length, registry) : null;

    public override string ToString() =>
        $"save of {Map.Info.Name} after tick {Tick}{(RemakeOffset < 0 ? " (the original's)" : "")}, {Data.Length} bytes";
}
