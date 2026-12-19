using System.Buffers.Binary;
using System.Text;
using Sadk.Engine.Content;
using Sadk.Formats.Container;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A save file read into memory (save-format.md §2.5): the plaintext, its map part parsed with the map loader, where the logic
/// part begins, and the remake's own part. A world is built from it with <see cref="World.Load(SimulationCatalog, Registry.Registry, SaveGame, MapScriptSource)"/>.
/// <para>
/// The layout of the plaintext is the original's up to the end of the logic part: <c>Game File Map</c> v1 with the map file's
/// sections (§3.2), then <c>Game File Logic</c> v6 with the random generator and the subsystems' sections (§3.3). The original
/// reads nothing after its chests, and the remake appends its own part there: the tag <c>Remake Save</c> v4 with the match's
/// identity (<see cref="MatchIdentity"/>: the registry's checksum, the mods with their versions, the systems, the game rules
/// with their layers, the startup settings, the named implementations, the engine's version and the match settings with their
/// values as they were when the save was made; v3 has the identity without the engine's version and the match settings, so
/// its match starts with each match setting's default; v2 has the checksum, the systems and the rules, v1 no rules), the match setup,
/// the session values, the extension sections (<see cref="SavePart.Extension"/>), each under its system's id and with its
/// length, and from v5 on the record tails (<see cref="RecordTails"/>: the remake's own fields of records in the original's
/// layout, so that the map and logic parts are the original's byte for byte; before v5 those fields followed their records
/// inline); from v6 on the flags' search marks are not saved (scratch, <c>Core.Game.Net.Flag.SearchMark</c>; v1 to v5 hold
/// them, and their loads read and drop them); then a 16-byte footer, <c>SADKSAVE</c>,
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
    public const int RemakeVersion = 6;

    /// <summary>
    /// The extension of the original's saves (its map type 110, <c>.aav</c>; save-format.md §2.6), and of the remake's when
    /// no mod changes the simulation (<see cref="FileExtensionFor(World)"/>).
    /// </summary>
    public const string FileExtension = ".aav";

    /// <summary>
    /// The extension of the remake's extended saves: those of a match whose mods change the simulation
    /// (<see cref="SimulationCatalog.ExtendedBy"/>), which the original's game cannot play. The remake's own: the container
    /// is keyed as a <c>.aav</c>'s (<see cref="ContainerName"/>), so such a save can be renamed as well.
    /// </summary>
    public const string ExtendedFileExtension = ".aavx";

    /// <summary>
    /// Both extensions a save is found under, the original's first.
    /// </summary>
    public static IReadOnlyList<string> FileExtensions { get; } = new[] { FileExtension, ExtendedFileExtension };

    /// <summary>
    /// The extension a save of a match of <paramref name="catalog"/> is written with: <see cref="ExtendedFileExtension"/> when a
    /// mod of the match set changes the simulation, <see cref="FileExtension"/> otherwise (the base game alone, or mods of the
    /// presentation only).
    /// </summary>
    public static string FileExtensionFor(SimulationCatalog catalog) =>
        catalog.ExtendedBy.Count > 0 ? ExtendedFileExtension : FileExtension;

    /// <summary>
    /// The extension a save of <paramref name="world"/> is written with: its catalog's (<see cref="FileExtensionFor(SimulationCatalog)"/>),
    /// or <see cref="ExtendedFileExtension"/> when the world runs with a patch on simulation code (<see cref="World.SimulationPatches"/>:
    /// one a mod made after the load is not in the catalog's match set) or was started with the map's C# script
    /// (<see cref="MatchSetup.RunsMapScript"/>).
    /// </summary>
    public static string FileExtensionFor(World world) =>
        world.SimulationPatches.Count > 0 || world.StartSetup.RunsMapScript ? ExtendedFileExtension : FileExtensionFor(world.Catalog);

    /// <summary>
    /// Whether the path names a save by its extension (either).
    /// </summary>
    public static bool IsSaveFile(string path) =>
        FileExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The save of a name in a folder: the file under either extension, the newer one when both are there; null when neither
    /// is.
    /// </summary>
    public static string? Find(string folder, string name) =>
        FileExtensions.Select(e => Path.Combine(folder, name + e)).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    /// <summary>
    /// The save names of a folder: its files under either extension without the extension, each name once.
    /// </summary>
    public static IEnumerable<string> Names(string folder) =>
        Directory.Exists(folder)
            ? FileExtensions.SelectMany(e => Directory.GetFiles(folder, "*" + e))
                .Where(IsSaveFile).Select(Path.GetFileNameWithoutExtension).OfType<string>().Distinct(StringComparer.Ordinal)
            : Enumerable.Empty<string>();

    /// <summary>
    /// Deletes the save of a name in a folder under both extensions.
    /// </summary>
    public static void Delete(string folder, string name)
    {
        foreach (var e in FileExtensions)
            if (Path.Combine(folder, name + e) is var path && File.Exists(path)) File.Delete(path);
    }

    /// <summary>
    /// The name a save file's container is keyed by: the file's own name, a <c>.aavx</c> as the <c>.aav</c> of the same name
    /// (the base key, so the file can be renamed; <c>FileCrypt_DeriveFileKey</c> S 006eeac0 keeps it for <c>.aav</c> only).
    /// </summary>
    public static string ContainerName(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(ExtendedFileExtension, StringComparison.OrdinalIgnoreCase) ? Path.ChangeExtension(name, FileExtension) : name;
    }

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
    /// The version of the remake part (<c>Remake Save</c>) the save was read with; 0 for one of the original's saves.
    /// </summary>
    public int RemakePartVersion { get; private set; }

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
    /// The record tails of a remake part from v5 on (<see cref="RecordTails"/>); null for one of the original's saves and a remake
    /// save before v5 (its records carry their own fields inline).
    /// </summary>
    public RecordTails? Tails { get; private set; }

    /// <summary>
    /// The tick the save was written after (the logic system's tick counter, map-format.md §4.3).
    /// </summary>
    public int Tick => unchecked((int)Map.TickCounter);

    /// <summary>
    /// The setup a world is built from to load the save: the stored one, or for one of the original's saves one made from the
    /// map part's <c>MapInfo</c> (the slots as <c>StartPendingMap</c> S 005d9fd0 sets them up), always with the map type
    /// <see cref="MapTypes.Save"/> (no new players, no <c>onStarted</c>; save-format.md §3.8); with this machine's seats
    /// (<see cref="Seats"/>, <see cref="SeatNames"/>, <see cref="SeatLevels"/>), the local map (<see cref="MapAt"/>) and the
    /// session's mode (<see cref="Network"/>) where they are set.
    /// </summary>
    public MatchSetup LoadSetup => Seated(SavedSetup with { MapType = MapTypes.Save });

    /// <summary>
    /// The stored setup with this machine's seats, map and mode (<see cref="Seats"/>, <see cref="SeatNames"/>,
    /// <see cref="SeatLevels"/>, <see cref="MapAt"/>, <see cref="Network"/>): the loaded world's start setup, which its own saves
    /// store, so each machine's save of a continued network match has its own view and the names of who plays. The stored setup
    /// itself when none is set (a save of a loaded game is then byte for byte the save it was loaded from); null for one of the
    /// original's saves.
    /// </summary>
    public MatchSetup? SeatedSetup => Setup is null ? null : Seated(Setup);

    MatchSetup Seated(MatchSetup setup)
    {
        setup = WithSeats(setup);
        if (MapAt is { } map) setup = setup with { Map = map };
        if (Network is { } network) setup = setup with { Network = network };
        return setup;
    }

    /// <summary>
    /// The setup as the save stored it (<see cref="Setup"/>), or the one made from the map part's <c>MapInfo</c> for one of the
    /// original's saves; without this machine's seats.
    /// </summary>
    public MatchSetup SavedSetup => Setup ?? FromMapInfo(Map);

    /// <summary>
    /// Whose seat each slot is on this machine, null for the save's own. A network match's save loaded on another player's
    /// machine (a resync, docs/remake/multiplayer.md §5) takes that player's local and remote humans, as its world as built had
    /// them; a match started from a save in a room (§9) gives each human of the save the seat of whoever took it, and a human of the
    /// save nobody took becomes a computer player (<see cref="SlotKind.Computer"/>, activated at the first tick,
    /// <see cref="TurnsComputer"/>); an offline load of a network save (<see cref="TakeOffline"/>) makes the other humans computer
    /// players. The kinds of a slot that is no human in the save stay the save's. The checksums do not tell local from remote humans
    /// (<see cref="SlotKinds.Shared"/>), so the worlds go on in step.
    /// </summary>
    public IReadOnlyList<SlotKind>? Seats { get; set; }

    /// <summary>
    /// The names of the humans who took the save's human slots in a room (docs/remake/multiplayer.md §9), by slot, null or an
    /// empty name for the saved one: the loaded setup's slot names, so the next save of the continued match assigns them by name
    /// again. The players' own names in the player table stay the save's.
    /// </summary>
    public IReadOnlyList<string?>? SeatNames { get; set; }

    /// <summary>
    /// The computer level of a slot that becomes a computer player (<see cref="TurnsComputer"/>), by slot, null for the saved one.
    /// </summary>
    public IReadOnlyList<int?>? SeatLevels { get; set; }

    /// <summary>
    /// The map the save was started from as this machine has it (a received copy has another path than the host's), null for the
    /// saved one.
    /// </summary>
    public MapRef? MapAt { get; set; }

    /// <summary>
    /// The session's mode the loaded world runs in (<see cref="MatchSetup.Network"/>), null for the saved one: an offline load of
    /// a network save runs offline, as the original's (its network mode is 0 then, whatever <c>MapInfo +0x1ec</c> says).
    /// </summary>
    public bool? Network { get; set; }

    /// <summary>
    /// The kind a loaded player of the slot takes: <see cref="Seats"/>'s for a human of the save (a human seat, or a computer
    /// player for a human nobody plays), else the saved one.
    /// </summary>
    public SlotKind SeatOf(int slot, SlotKind saved) =>
        Seats is { } seats && slot >= 0 && slot < seats.Count && saved.Shared() == SlotKind.LocalHuman
            && seats[slot] is var seat && (seat.Shared() == SlotKind.LocalHuman || seat == SlotKind.Computer)
            ? seat : saved;

    /// <summary>
    /// Whether the slot's player was a human in the save and is a computer player on this machine (<see cref="Seats"/>): its
    /// computer player is activated at the first tick after the load (core.game's computer players, as <c>NAI::System::ActivatePlayer</c>
    /// S 00581c40 does for the mpsave mod's former humans).
    /// </summary>
    public bool TurnsComputer(int slot) =>
        SavedSetup.Slots is var slots && slot >= 0 && slot < slots.Count && slots[slot].Kind.Shared() == SlotKind.LocalHuman
        && SeatOf(slot, slots[slot].Kind) == SlotKind.Computer;

    /// <summary>
    /// An offline load of a network match's save (docs/remake/multiplayer.md §9; the mpsave mod's <c>FormerHumans = ai</c>, [live] in
    /// the original 2026-10-12): the saving player stays the local human, every other human becomes a computer player of the level
    /// <paramref name="level"/>, and the world runs offline. Nothing for a save of an offline match. Returns whether it applied.
    /// </summary>
    public bool TakeOffline(int level)
    {
        var setup = SavedSetup;
        if (!setup.Network) return false;
        Seats = setup.Slots.Select(s => s.Kind == SlotKind.RemoteHuman ? SlotKind.Computer : s.Kind).ToArray();
        SeatLevels = setup.Slots.Select(s => s.Kind == SlotKind.RemoteHuman ? level : (int?)null).ToArray();
        Network = false;
        return true;
    }

    MatchSetup WithSeats(MatchSetup setup) =>
        Seats is null && SeatNames is null ? setup : setup with
        {
            Slots = setup.Slots.Select((s, i) =>
            {
                var kind = SeatOf(i, s.Kind);
                s = s with { Kind = kind };
                if (SeatNames is { } names && i < names.Count && names[i] is { Length: > 0 } name) s = s with { Name = name };
                if (kind == SlotKind.Computer && SeatLevels is { } levels && i < levels.Count && levels[i] is { } level) s = s with { AiLevel = level };
                return s;
            }).ToArray(),
        };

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
    /// Reads a save file: a container is decrypted under its own name (<see cref="ContainerName"/>: a <c>.aav</c> or <c>.aavx</c>
    /// under any name), a plain file is taken as
    /// the plaintext (the install's one <c>C02.sav</c> is one, save-format.md §2.6).
    /// </summary>
    public static SaveGame ReadFile(string path, Registry.Registry registry)
    {
        var blob = File.ReadAllBytes(path);
        return Parse(SadkContainer.IsEncrypted(blob) ? SadkContainer.Decrypt(blob, ContainerName(path)) : blob, registry);
    }

    /// <summary>
    /// A save file's plaintext: a container decrypted under its own name (<see cref="ContainerName"/>), a plain file as it is.
    /// </summary>
    public static byte[] ReadPlain(string path)
    {
        var blob = File.ReadAllBytes(path);
        return SadkContainer.IsEncrypted(blob) ? SadkContainer.Decrypt(blob, ContainerName(path)) : blob;
    }

    /// <summary>
    /// What a save's plaintext was started with (<see cref="ReadStart"/> over bytes in memory).
    /// </summary>
    public static (MatchSetup? Setup, MatchIdentity? Identity) ReadStartOf(byte[] plain)
    {
        if (RemakePartOf(plain, 0) is not { } offset) return (null, null);
        var (_, identity, setup) = ReadHead(new SaveReader(plain, offset, plain.Length - 16 - offset, new Registry.Registry()));
        return (setup, identity);
    }

    /// <summary>
    /// What a save file was started with, read without its world: the match's setup and the identity of what it ran with
    /// (<see cref="Setup"/>, <see cref="Identity"/>). Both null for one of the original's saves. It needs no mod of the save's, so
    /// it says which map, and with it which mods, the save needs before they are loaded.
    /// </summary>
    public static (MatchSetup? Setup, MatchIdentity? Identity) ReadStart(string path)
    {
        var blob = File.ReadAllBytes(path);
        var d = SadkContainer.IsEncrypted(blob) ? SadkContainer.Decrypt(blob, ContainerName(path)) : blob;
        if (RemakePartOf(d, 0) is not { } offset) return (null, null);
        var (_, identity, setup) = ReadHead(new SaveReader(d, offset, d.Length - 16 - offset, new Registry.Registry()));
        return (setup, identity);
    }

    /// <summary>
    /// Writes a save's plaintext into a container keyed by the file's name (<see cref="ContainerName"/>), through a temporary
    /// file that then replaces the target (the original truncates and writes in place, save-format.md §9).
    /// </summary>
    public static void WriteFile(string path, ReadOnlySpan<byte> plain)
    {
        var blob = SadkContainer.Encrypt(plain, ContainerName(path));
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, blob);
        File.Move(temp, path, overwrite: true);
    }

    internal void SetLogicVersion(int version) => LogicVersion = version;

    /// <summary>
    /// The bytes of the logic part the last load of the save left unread: 0 for a remake save, for one of the original's the
    /// rest of its memory stream's capacity (less than 0x80 bytes, save-format.md §2.5); -1 before a load.
    /// </summary>
    public int LogicUnread { get; internal set; } = -1;

    // where the remake part starts (the footer says it, after the given offset), null for one of the original's saves
    static int? RemakePartOf(byte[] d, int after)
    {
        if (d.Length < 16 || !d.AsSpan(d.Length - 16, 8).SequenceEqual(FooterMagic)) return null;
        int offset = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(d.Length - 8));
        int footer = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(d.Length - 4));
        if (footer != 1) throw new SaveFormatException($"a save footer of version {footer}");
        if (offset < after || offset > d.Length - 16) throw new SaveFormatException($"the remake part at 0x{offset:x} lies outside the save");
        return offset;
    }

    // the remake part's beginning: its version, the identity, the setup
    static (int Version, MatchIdentity Identity, MatchSetup Setup) ReadHead(SaveReader r)
    {
        int version = r.Section("Remake Save", 1, 2, 3, 4, 5, RemakeVersion);
        var identity = version >= 3 ? ReadIdentity(r.Block()) : ReadIdentityV2(r, version);
        var setup = r.Block();
        int setupVersion = setup.Int32();
        var bytes = setup.Bytes(setup.Remaining);
        return (version, identity, MatchSetup.Read(new SimBinaryReader(bytes), setupVersion));
    }

    void ReadRemakePart(Registry.Registry registry)
    {
        var d = Data;
        if (RemakePartOf(d, LogicOffset) is not { } offset) return;
        RemakeOffset = offset;
        var r = new SaveReader(d, offset, d.Length - 16 - offset, registry);
        (int version, Identity, Setup) = ReadHead(r);
        RemakePartVersion = version;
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
        if (version >= 5) Tails = RecordTails.Read(r, d);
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
    internal static void WriteRemakePart(SaveWriter w, World world, IReadOnlyList<(string Id, byte[] Bytes)> extensions, RecordTails? tails)
    {
        int offset = w.Length;
        w.Section("Remake Save", tails is null ? 4 : RemakeVersion);
        w.Block(b =>
        {
            var identity = new SimBinaryWriter();
            world.Identity.Write(identity);
            b.Bytes(identity.Written);
        });
        w.Block(b =>
        {
            b.Int32(world.StartSetup.Form);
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
        tails?.Write(w);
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
