using System.Reflection;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

public sealed partial class World
{
    S2mMap? inputMap;
    SaveGame? loading;
    SaveLoad? loadContext;
    (uint State, uint Seed) loadedRandom;
    MatchSetup? startSetup;

    /// <summary>
    /// The setup the match was started with: for a world loaded from a save the save's stored setup with this machine's seats
    /// (<see cref="SaveGame.SeatedSetup"/>; the world's own <see cref="Setup"/> then carries the map type 110 of a load), else
    /// <see cref="Setup"/>. A save stores this one, so a save of a game loaded without seats is byte for byte the save it was
    /// loaded from.
    /// </summary>
    public MatchSetup StartSetup => startSetup ?? Setup;
    IReadOnlyList<(SimSystem System, SaveSectionAttribute Where)>? saveOrder;

    /// <summary>
    /// Whether the world was built from a save.
    /// </summary>
    public bool LoadedFromSave { get; private set; }

    /// <summary>
    /// The sections of the world's systems in the order they are written: the logic part's (<see cref="SavePart.Logic"/>), then
    /// the extensions. Within a part the order is the tick order with each system's move (<see cref="SaveSectionAttribute"/>
    /// <c>After</c> or <c>Before</c>) applied in turn, in tick order of the moving systems, as a build phase's moves are
    /// (<see cref="BuildOrderAttribute"/>); a move whose anchor has no section in the part is left out. A system that implements
    /// <see cref="ISaveSection"/> without the attribute is an extension, and so is one with <see cref="SavedAttribute"/> members
    /// (<see cref="SavedFields"/>: they follow its own section's bytes).
    /// </summary>
    public IReadOnlyList<(SimSystem System, SaveSectionAttribute Where)> SaveOrder => saveOrder ??= ComputeSaveOrder();

    List<(SimSystem, SaveSectionAttribute)> ComputeSaveOrder()
    {
        var result = new List<(SimSystem, SaveSectionAttribute)>();
        foreach (var part in new[] { SavePart.Logic, SavePart.Extension })
        {
            var list = systems.Where(s => IsSection(s, part)).ToList();
            foreach (var s in list.ToArray())
            {
                var where = Where(s);
                if (where.After is null && where.Before is null) continue;
                string anchor = where.After ?? where.Before!;
                // an anchor without a section of the part (a mod set without that system, or a system that saves nothing yet):
                // the section keeps its tick place
                var target = list.FirstOrDefault(o => o.Id == anchor);
                if (target is null) continue;
                list.Remove(s);
                int at = list.IndexOf(target);
                list.Insert(where.After is not null ? at + 1 : at, s);
            }
            result.AddRange(list.Select(s => (s, Where(s))));
        }
        return result;
    }

    static SaveSectionAttribute Where(SimSystem s) =>
        s.GetType().GetCustomAttribute<SaveSectionAttribute>() ?? new SaveSectionAttribute(SavePart.Extension);

    // a section of the part: the logic part's are the original's (ISaveSection only); an extension is an ISaveSection or a
    // system with [Saved] members
    static bool IsSection(SimSystem s, SavePart part) =>
        Where(s).Part == part && (s is ISaveSection || (part == SavePart.Extension && SavedFields.Has(s.GetType())));

    /// <summary>
    /// Writes the world as a save (<c>GameFile_Save</c> S 005aa260 for map type 110; save-format.md §2.5, §3.1): the map part
    /// in the map file's layout (<see cref="IMapPartSource"/>, <c>S2mWriter</c>), the logic part (<c>Game File Logic</c> v6, the
    /// random generator, every <see cref="SavePart.Logic"/> section, each record as the original's <c>Store</c> writes it), the
    /// remake part with the extensions, the records' tails (<see cref="RecordTails"/>: the remake's own fields of those records)
    /// and the footer (<see cref="SaveGame"/>). The plaintext, without the container (<see cref="SaveGame.WriteFile"/>). Only between two
    /// ticks; it changes nothing. <paramref name="clock"/> is the tick driver's timing, stored in the logic record as the
    /// original stores its own (only when the next tick fires in real time depends on it). <paramref name="messages"/> is the
    /// save adapter of the presentation's message lists (sim-boundary.md §7), read only while the save is written
    /// (<see cref="SavingMessages"/>).
    /// </summary>
    public byte[] Save(LogicClock clock, IMessageArchive? messages = null)
    {
        CheckThread();
        SavingMessages = messages;
        try { return SaveParts(clock); }
        finally { SavingMessages = null; }
    }

    /// <summary>
    /// The message lists of the save being written (<see cref="Save(LogicClock, IMessageArchive)"/>), null otherwise and while
    /// no presentation gave any. Read by the player table's section only; the simulation's ticks never see it.
    /// </summary>
    public IMessageArchive? SavingMessages { get; private set; }

    /// <summary>
    /// The save in the layout of the remake part's version 4: the remake's own fields inline behind the original's records
    /// (no <see cref="RecordTails"/>), the remake part without tails, as builds before v5 wrote them (the extension sections
    /// as now: their own versions tell their forms apart), for the tests of those saves' loads; the game writes <see cref="Save(LogicClock, IMessageArchive)"/>.
    /// </summary>
    public byte[] SaveInlineForm(LogicClock clock, IMessageArchive? messages = null)
    {
        CheckThread();
        SavingMessages = messages;
        try { return SaveParts(clock, inline: true); }
        finally { SavingMessages = null; }
    }

    byte[] SaveParts(LogicClock clock, bool inline = false)
    {
        var tails = inline ? null : new RecordTails();
        var w = new SaveWriter(saveCapacity) { Tails = tails, RemakeVersion = inline ? 4 : SaveGame.RemakeVersion };
        S2mWriter.Write(w, ExportMapPart(clock), save: true);
        SaveLogicPart(w);
        var extensions = new List<(string, byte[])>();
        foreach (var (s, where) in SaveOrder)
        {
            if (where.Part != SavePart.Extension) continue;
            var ext = new SaveWriter(0x400);
            if (s is ISaveSection section) section.Save(ext);
            if (SavedFields.Has(s.GetType())) SavedFields.Save(s, ext);
            extensions.Add((s.Id, ext.ToArray()));
        }
        // the components no system owns, only while there is one (ComponentStore)
        if (Components.HasOwn)
        {
            var ext = new SaveWriter(0x400);
            Components.Save(ext);
            extensions.Add((ComponentStore.SectionId, ext.ToArray()));
        }
        // the declared grid layers' planes, only while one is held (GridLayerStore)
        if (GridLayers.HasHeld)
        {
            var ext = new SaveWriter(0x400);
            GridLayers.Save(ext);
            extensions.Add((GridLayerStore.SectionId, ext.ToArray()));
        }
        SaveGame.WriteRemakePart(w, this, extensions, tails);
        saveCapacity = SaveCapacityAfter(w.Length);
        return w.ToArray();
    }

    // the capacity the next save's writer starts with: this world's last save (or the save it was loaded from) and a sixteenth
    // more, so the save of a big world does not grow its buffer through every power of two below its size; the writer's own
    // bookkeeping, neither saved nor hashed
    int saveCapacity = MinSaveCapacity;
    const int MinSaveCapacity = 0x40000;

    static int SaveCapacityAfter(int length) => (int)Math.Clamp(length + (long)length / 16, MinSaveCapacity, Array.MaxLength);

    /// <summary>
    /// <see cref="Save(LogicClock, IMessageArchive)"/> into a stream.
    /// </summary>
    public void Save(Stream stream, LogicClock clock, IMessageArchive? messages = null) => stream.Write(Save(clock, messages));

    /// <summary>
    /// The map part's record: the logic system's record (<c>NLogic::System::Save</c> S 005275c0: the next unique id,
    /// <c>running</c>, the three timing floats, the tick counter), then every <see cref="IMapPartSource"/> in tick order; the
    /// sections none of them names (<see cref="IMapPartSource.MapSections"/>) are the ones the world was built with
    /// (<see cref="MapPartSections"/>).
    /// </summary>
    public S2mMap ExportMapPart(LogicClock clock)
    {
        var m = new S2mMap
        {
            GameFileVersion = 1,
            UidCounter = unchecked((long)Ids.Next),
            Running = Running,
            FrameDelta = clock.FrameDelta,
            NextTickTime = clock.NextTickTime,
            AccumulatedTime = clock.AccumulatedTime,
            TickCounter = unchecked((uint)Tick),
        };
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in systems)
            if (s is IMapPartSource source)
            {
                source.ExportMap(m);
                claimed.UnionWith(source.MapSections);
            }
        if (inputMap is not null)
            foreach (var (name, copy) in MapPartSections.All)
                if (!claimed.Contains(name)) copy(inputMap, m);
        return m;
    }

    /// <summary>
    /// <c>GameFile_SaveLogic</c> S 005a9ec0: the tag, <c>LogicRandom_Save</c> S 005389c0 (tag <c>Logic Random</c> v0, the
    /// initialised bool, the generator's 8 bytes: state, seed), then the logic sections in order.
    /// </summary>
    void SaveLogicPart(SaveWriter w)
    {
        w.Section("Game File Logic", 6);
        w.Section("Logic Random", 0);
        w.Bool(true);
        w.UInt32(Random.State);
        w.UInt32(Random.Seed);
        foreach (var (s, where) in SaveOrder)
            if (where.Part == SavePart.Logic) ((ISaveSection)s).Save(w);
    }

    /// <summary>
    /// A world built from a save (save-format.md §3.8 with §3.4 and §3.6): the save's setup with the map type 110, the map part
    /// read as a map's (<see cref="WorldBuildPhase.LoadMap"/>), then the logic part, the extensions, the relinks, the post-load
    /// phase with each section's <see cref="ISaveSection.PostLoad"/>; no new players, no <c>onStarted</c>. A save of a map with a
    /// script needs <paramref name="script"/> (the package's, <see cref="MatchMaps.ForSave"/>): its top-level chunk runs again
    /// before the logic part, then <c>onLoaded</c>; without it the loaded match runs no script at all (no quests, no cinematics).
    /// </summary>
    public static World Load(SimulationCatalog catalog, Registry.Registry registry, SaveGame save, MapScriptSource? script) =>
        new(catalog, save.LoadSetup, new WorldInputs(registry, save.Map, script) { Save = save });

    /// <summary>
    /// <see cref="Load(SimulationCatalog, Registry.Registry, SaveGame, MapScriptSource?)"/> without a map script: a save of a map
    /// without one, or a load that leaves the script out on purpose.
    /// </summary>
    public static World Load(SimulationCatalog catalog, Registry.Registry registry, SaveGame save) => Load(catalog, registry, save, null);

    /// <summary>
    /// The mods of a loaded save's match set (<see cref="MatchIdentity.Mods"/>) that this mod set does not have, in the save's
    /// order: the match runs on without what they did. Empty for a new match, a save that records no mods, and when every mod
    /// is there.
    /// </summary>
    public IReadOnlyList<string> MissingMods { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The mods of a loaded save's match set that this mod set has in another version or with other files
    /// (<see cref="MatchIdentity.ChangedMods"/>): the match goes on by the present ones. Empty for a new match.
    /// </summary>
    public IReadOnlyList<string> ChangedMods { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The mods of this set that kept state in a loaded save in a form nothing reads any more (a system of an older version, and
    /// no <see cref="ISaveUpgrade"/> for it): that state is dropped, the match runs on without it. Empty for a new match.
    /// </summary>
    public IReadOnlyList<string> DroppedMods { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// The mods of this set that a loaded save's match set does not have (<see cref="MatchIdentity.Mods"/>): they act in the
    /// match from here on. Empty for a new match and a save that records no mods.
    /// </summary>
    public IReadOnlyList<string> AddedMods { get; private set; } = Array.Empty<string>();

    // the mods the save ran with that this mod set lacks
    List<string> ModsMissingFrom(SaveGame save) =>
        save.Identity?.Mods is { } saved && Identity.Mods is { } now
            ? saved.Select(m => m.Id).Except(now.Select(m => m.Id)).ToList() : new List<string>();

    /// <summary>
    /// <c>GameFile_LoadLogic</c> S 005a9db0, between the map part (and its map script) and the post-load: the random generator,
    /// the logic sections, the extensions, the session values, then every section's relink.
    /// </summary>
    void LoadSaveLogic(WorldBuild build)
    {
        if (loading is not { } save) return;
        startSetup = save.SeatedSetup;
        var load = loadContext = new SaveLoad(this, build, save);
        var tails = save.Tails?.ForLoad();
        var r = new SaveReader(save.Data, save.LogicOffset, (save.RemakeOffset >= 0 ? save.RemakeOffset : save.Data.Length) - save.LogicOffset, Registry)
        {
            OriginalSave = save.RemakeOffset < 0,
            Tails = tails,
            RemakeVersion = save.RemakePartVersion,
        };
        int version = r.Section("Game File Logic", 6);
        save.SetLogicVersion(version);
        if (version > 0)
        {
            r.Section("Logic Random", 0);                           // LogicRandom_Load S 00538a20
            r.Bool();
            var bytes = r.Bytes(8);
            Random.Read(new SimBinaryReader(bytes));
        }
        loadedRandom = (Random.State, Random.Seed);
        try
        {
            foreach (var (s, where) in SaveOrder)
                if (where.Part == SavePart.Logic) ((ISaveSection)s).Load(r, load);
            save.LogicUnread = r.Remaining;
            if (save.RemakeOffset >= 0)
            {
                r.ExpectEnd("the logic part");
                tails?.ExpectAllRead();
            }
            else
            {
                // one of the original's saves ends with its logic part and the rest of its memory stream's capacity, less than one
                // growth step of 0x80 bytes, not cleared (zeros, or the Windows heap's 0xBAADF00D fill; save-format.md §2.5)
                if (r.Remaining >= 0x80) throw r.Fail($"{r.Remaining} bytes of the logic part were not read");
            }
        }
        catch (Exception e) when (e is SaveFormatException or InvalidDataException && save.RemakeOffset >= 0
                                  && (ModsMissingFrom(save).Count > 0 || save.Identity?.Mods is null))
        {
            // a mod's state inside the original's records (a building's components) is read by the mod: without it the
            // records do not line up, and the reader fails somewhere behind the first such record
            var missing = ModsMissingFrom(save);
            throw new SaveFormatException(missing.Count > 0
                ? $"the save was made with the mod{(missing.Count > 1 ? "s" : "")} {string.Join(", ", missing)}, not loaded now: " +
                  $"switch {(missing.Count > 1 ? "them" : "it")} on to load it ({e.Message})"
                : $"the save does not read with this mod set; it is from before saves recorded their mods: it may need mods " +
                  $"that are off now, or be from a build of the remake whose saves this one does not read ({e.Message})");
        }
        MissingMods = ModsMissingFrom(save);
        var dropped = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (s, where) in SaveOrder)
        {
            if (where.Part != SavePart.Extension) continue;
            if (save.Extension(s.Id, Registry) is { } ext)
            {
                if (s is ISaveSection section) section.Load(ext, load);
                if (SavedFields.Has(s.GetType())) SavedFields.Load(s, ext, load);
                ext.ExpectEnd($"the extension section of {s.Id}");
            }
            else load.Warn($"the save has no section of {s.Id}: its state is the one the map part gave it");
        }
        if (save.Extension(ComponentStore.SectionId, Registry) is { } components)
        {
            Components.Load(components, load);
            components.ExpectEnd($"the extension section {ComponentStore.SectionId}");
        }
        if (save.Extension(GridLayerStore.SectionId, Registry) is { } grids)
        {
            GridLayers.Load(grids, load);
            grids.ExpectEnd($"the extension section {GridLayerStore.SectionId}");
        }
        // what older versions of the mods saved in another form
        foreach (var (mod, type) in Catalog.SaveUpgrades)
            try { Components.Quietly(() => ((ISaveUpgrade)Activator.CreateInstance(type)!).Upgrade(load)); }
            catch (SaveFormatException e)
            {
                load.Warn($"{type.FullName} could not read what an older version of {mod} saved: {e.Message}");
                dropped.Add(mod);
            }
        foreach (var id in save.Extensions.Keys)
            if (id != ComponentStore.SectionId && id != GridLayerStore.SectionId && !load.FormerRead.Contains(id)
                && (SystemById(id) is not { } owner || !IsSection(owner, SavePart.Extension)))
            {
                load.Warn($"the save's section of {id} has no reader in this mod set: skipped");
                dropped.Add(save.Identity?.Systems?.FirstOrDefault(s => s.Id == id).Owner ?? id.Split('.')[0]);
            }
        DroppedMods = dropped.Except(MissingMods).ToList();
        if (save.Identity?.Mods is { } savedMods)
            AddedMods = Catalog.MatchSet.Select(m => m.Id).Where(id => !Catalog.BaseOwners.Contains(id)).Except(savedMods.Select(m => m.Id)).ToList();
        // what the save ran with (its mods, systems, rules, startup settings): a mod set that differs plays on by its own,
        // which differs from the saved match from here on (docs/remake/mods.md §10, §14 item 7)
        ChangedMods = save.Identity?.ChangedMods(Identity) ?? Array.Empty<string>();
        if (save.Identity is { } saved)
            foreach (var warning in saved.Compare(Identity, "the save", Catalog.BaseOwners)) load.Warn(warning);
        // the net tick length is the session's; the game speed is not restored: the original's is a profile value that every
        // game entered starts at 1.0 (save-format.md §7, a game saved at speed 3 ran at speed 1 after the load, live
        // 2026-10-12), so a game saved at another speed continues at 1 (and its checksums differ by the speed)
        if (save.Setup is not null && save.NetTickLength != Session.NetTickLength) Session.SetNetTickLength(save.NetTickLength);
        foreach (var (s, _) in SaveOrder)
            if (s is ISaveSection section) section.Relink(load);
        Emit(new LoadRebuildBegin(Tick));
    }

    /// <summary>
    /// A section's post-load, right before its system's own build step of the post-load phase.
    /// </summary>
    void PostLoadSection(SimSystem system, WorldBuildPhase phase)
    {
        if (phase == WorldBuildPhase.PostLoad && loadContext is { } load && system is ISaveSection section) section.PostLoad(load);
    }

    /// <summary>
    /// A section's step after its system's own build step of the post-load phase (<see cref="ISaveSection.AfterPostLoad"/>).
    /// </summary>
    void AfterPostLoadSection(SimSystem system, WorldBuildPhase phase)
    {
        if (phase == WorldBuildPhase.PostLoad && loadContext is { } load && system is ISaveSection section) section.AfterPostLoad(load);
    }

    /// <summary>
    /// The end of a load: <see cref="LoadRebuildEnd"/> (after the map layers' notices of <see cref="WorldBuildPhase.InitAfterMapLoad"/>),
    /// then the check that the load took no id and drew no random number (the map part's counter and the logic part's
    /// generator are the saved ones).
    /// </summary>
    void EndLoad()
    {
        if (loading is not { } save) return;
        Emit(new LoadRebuildEnd());
        LoadedFromSave = true;
        saveCapacity = SaveCapacityAfter(save.Data.Length);
        if (Ids.Next != unchecked((ulong)save.Map.UidCounter))
            throw new SaveFormatException($"the load took {Ids.Next - unchecked((ulong)save.Map.UidCounter)} unique ids: a section's Load or PostLoad assigned new ids");
        if ((Random.State, Random.Seed) != loadedRandom)
            throw new SaveFormatException("the load drew from the simulation's random generator after the logic part restored it");
        loading = null;
        loadContext = null;
    }

    /// <summary>
    /// The state hash of the world's own values (<see cref="HeadPart"/>: the tick, the random generator, the session's values and the
    /// unique id counter; not what the match's mods and settings add, which the first part of the lockstep's check holds besides), then
    /// of each system's whole state (<see cref="SimSystem.WriteState"/> with its <c>[Saved]</c> members) in tick order, then, in a match
    /// that declares grid layers, theirs (<see cref="GridLayerStore.CheckPart"/>): where two worlds that should be equal differ, also two
    /// of different rule layers that walk alike.
    /// </summary>
    public IReadOnlyList<(string Id, uint Hash)> ComputeStateHashes()
    {
        var result = new (string, uint)[systems.Length + 1];
        var w = new ChecksumWriter();
        w.Int32(Tick);
        Random.WriteChecksum(w);
        Session.WriteChecksum(w);
        Ids.WriteChecksum(w);
        Components.Write(w, state: true);
        result[0] = (HeadPart, w.Value);
        for (int i = 0; i < systems.Length; i++)
        {
            w.Reset();
            WriteSystemState(systems[i], w);
            result[i + 1] = (systems[i].Id, w.Value);
        }
        if (!GridLayers.Active) return result;
        // the declared grid layers' part, after the systems': a match without one has the parts it had
        w.Reset();
        GridLayers.Write(w);
        return [.. result, (GridLayerStore.CheckPart, w.Value)];
    }
}
