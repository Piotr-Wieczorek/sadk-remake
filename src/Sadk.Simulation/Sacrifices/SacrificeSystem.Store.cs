using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// The sacrifices' section of the logic part (save-format.md §3.3 item 12, quests-sacrifices-stats.md §7):
/// <c>NSacrifice::System::Store</c> S 0065f500, <c>Load</c> S 0065f650, <c>PostLoad</c> S 0065f540 (step 14 of
/// <c>NLogic::System::PostLoad</c> S 005273d0). The building's part (<c>VillageSacrifice</c>, the research reference) is saved with
/// the building. The modifier tables are not saved, as in the original: the load rebuilds them (<c>LoadSacrifices</c> S 00662390 →
/// <c>RecomputeModifiers</c> S 00662fb0).
/// <para>
/// [original-bug] S 0065f500: the original does not save the pause and its start tick, the cinematic flag and the lock maps (kept in its player entry and set
/// again by the map script's <c>onLoaded</c>, players-victory.md §3.10), so a game saved during a cinematic loads without its pause and
/// never shifts its running sacrifices by it (<c>ResumeAfterCinematic</c> S 0065f610). core.game saves them in the record's tail
/// (<see cref="TailKind"/>; docs/known-bugs.md, "Bugs of the original that core.game fixes"), so a loaded or resynced world is the
/// saved one; a save without the tail (the original's, one from before it) loads them as the original does.
/// </para>
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.mapscript")]
public sealed partial class SacrificeSystem : ISaveSection
{
    /// <summary>
    /// <c>NSacrifice::System::Store</c> S 0065f500: the tag <c>Sacrifice System</c> v4, the initialised bool, then the eight
    /// player records (<c>SacrificePlayerTable::StoreAll</c> S 00662ef0).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Sacrifice System", 4);
        w.Bool(Initialized);
        foreach (var p in players) SavePlayer(w, p);
        if (w.Tails is not null) SaveTail(w.Tail(TailKind, 0));
    }

    /// <summary>
    /// The kind of the record's tail (<see cref="RecordTails"/>): the pause, its start tick, the cinematic flag, and per player
    /// the lock map (definition id, locked) and the offers (definition ids), each in ascending id.
    /// </summary>
    public const string TailKind = "sacrifices";

    void SaveTail(SaveWriter t)
    {
        t.Bool(Paused);
        t.Int32(PauseStartTick);
        t.Bool(CinematicActive);
        foreach (var p in players)
        {
            t.Count(p.Locks.Count);
            foreach (var (id, locked) in p.Locks)
            {
                t.Int32(id);
                t.Bool(locked);
            }
            t.Count(p.AddedOffers.Count);
            foreach (int id in p.AddedOffers.Keys) t.Int32(id);
        }
    }

    void LoadTail(SaveReader t)
    {
        Paused = t.Bool();
        PauseStartTick = t.Int32();
        CinematicActive = t.Bool();
        foreach (var p in players)
        {
            p.Locks.Clear();
            for (int n = t.Count(5); n > 0; n--)
            {
                int id = t.Int32();
                p.Locks[id] = t.Bool();
            }
            p.AddedOffers.Clear();
            for (int n = t.Count(4); n > 0; n--) p.AddedOffers[t.Int32()] = true;
        }
    }

    /// <summary>
    /// <c>SacrificePlayerData::Store</c> S 00662b40: the tag <c>Sacrifices Player Data</c> v4; the running sacrifices
    /// (<c>StoreSacrifices</c> S 00661dd0: u32 count, per sacrifice the i32 owner index, the i32 definition id and its record);
    /// the cool-downs (<c>Sacrifice DataRegenerations</c> v1 S 006625b0: u32 count, per entry in ascending definition id the
    /// i32 id and the u32 start tick); the research (<c>Sacrifice DataResearch</c> v3 S 0065fc10); the dependencies
    /// (<c>Sacrifice DataDependencies</c> v2 S 006628b0: bool <c>+0x0d</c>, i32 count, per entry the i32 id and a bool); the free
    /// tickets (<c>Sacrifices Free Tickets</c> v0 S 00663670: i32).
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    static void SavePlayer(SaveWriter w, SacrificePlayerData p)
    {
        w.Section("Sacrifices Player Data", 4);
        w.Count(p.Sacrifices.Count);
        foreach (var s in p.Sacrifices)
        {
            w.Int32(s.Owner);
            w.Entry(s.Definition);
            SaveSacrifice(w, s);
        }
        w.Section("Sacrifice DataRegenerations", 1);
        w.Count(p.Regenerations.Count);
        foreach (var (id, start) in p.Regenerations)
        {
            w.Int32(id);
            w.UInt32(unchecked((uint)start));
        }
        var r = p.Research;
        w.Section("Sacrifice DataResearch", 3);
        w.Bool(r.Running);
        if (r.Running)
        {
            w.UInt32(unchecked((uint)r.StartTick));
            w.Unique(r.Building);
            w.Entry(r.Definition);
        }
        w.Count(r.Researched.Count);
        foreach (int id in r.Researched.Keys) w.Int32(id);
        w.Int32(r.PlayerIndex);
        w.Section("Sacrifice DataDependencies", 2);
        w.Bool(p.DependenciesFlag0D);
        w.Int32(p.Dependencies.Count);
        foreach (var (id, flag) in p.Dependencies)
        {
            w.Int32(id);
            w.Bool(flag);
        }
        w.Section("Sacrifices Free Tickets", 0);
        w.Int32(p.FreeTickets);
    }

    /// <summary>
    /// <c>Sacrifice::Store</c> S 00661050: the tag <c>Sacrifice Sacrifice</c> v2, unique, u32 start tick, the building
    /// reference, u32 bit count and one bool per effect (the fired bits), i32 target player.
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    static void SaveSacrifice(SaveWriter w, RunningSacrifice s)
    {
        w.Section("Sacrifice Sacrifice", 2);
        w.Unique(s.Id);
        w.UInt32(unchecked((uint)s.StartTick));
        w.Unique(s.Building);
        w.Count(s.Fired.Length);
        foreach (bool f in s.Fired) w.Bool(f);
        w.Int32(s.Target);
    }

    /// <summary>
    /// <c>NSacrifice::System::Load</c> S 0065f650: the table reset and initialised again (<c>ResetAll</c>, <c>InitAll</c>: every
    /// record emptied, the indices bound as <see cref="Start"/> binds them), then the initialised bool and, from v4, the eight
    /// player records; below v4 a flat list <c>{count; count × {i32 player; i32 definition id; sacrifice}}</c>, each appended to
    /// the record of its stored player. Last the modifier tables are rebuilt from the running sacrifices, as
    /// <c>LoadSacrifices</c> S 00662390 does after each record (<see cref="RecomputeModifiers"/>, which also hands the village's
    /// buildings their owner's territory bonus again; the village's section is read before this one).
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        foreach (var p in players) ResetPlayer(p);
        int v = r.Section("Sacrifice System", 0, 1, 2, 3, 4);
        Initialized = r.Bool();
        if (v < 4)
        {
            int n = r.Count(28);
            for (int i = 0; i < n; i++)
            {
                int owner = r.Int32();
                if (!PlayerTable.IsSlot(owner)) throw r.Fail($"a sacrifice of the player {owner}");
                players[owner].Sacrifices.Add(LoadSacrifice(r, owner, SacrificeEntry(r), load));
            }
        }
        else
            foreach (var p in players) LoadPlayer(r, p, load);
        if (r.Tails is not null && r.Tail(TailKind, 0) is { } tail) LoadTail(tail);
        RecomputeModifiers();
    }

    static RegistryEntry SacrificeEntry(SaveReader r) =>
        r.Entry(BaseKinds.Sacrifice) is { Definition: SacrificeDef } e ? e : throw r.Fail("a running sacrifice without a sacrifice definition");

    /// <summary>
    /// <c>SacrificePlayerTable::ResetAll</c> and <c>InitAll</c> on one record: empty, then bound to its index.
    /// </summary>
    static void ResetPlayer(SacrificePlayerData p)
    {
        p.Sacrifices.Clear();
        p.Regenerations.Clear();
        p.Dependencies.Clear();
        p.DependenciesFlag0D = false;
        p.FreeTickets = 0;
        var research = p.Research;
        research.Researched.Clear();
        research.Definition = null;
        research.StartTick = 0;
        research.Running = false;
        research.Building = EntityId.None;
        p.HasPlayer = true;
        p.PlayerHandle = p.PlayerIndex;
        research.HasPlayer = true;
        research.PlayerIndex = p.PlayerIndex;
        p.DependenciesHasPlayer = true;
        p.DependenciesPlayer = p.PlayerIndex;
        p.Initialized = true;
    }

    /// <summary>
    /// <c>SacrificePlayerData::Load</c> S 00662ba0 with its gates (quests-sacrifices-stats.md §7): the running sacrifices (each
    /// made in loading mode with the stored owner and definition and appended to this record), the cool-downs from v2 (their
    /// tag read without a version test), the research and the dependencies from v3, the free tickets from v4.
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    void LoadPlayer(SaveReader r, SacrificePlayerData p, SaveLoad load)
    {
        int v = r.Section("Sacrifices Player Data", 0, 1, 2, 3, 4);
        int n = r.Count(28);
        for (int i = 0; i < n; i++)
        {
            int owner = r.Int32();
            if (!PlayerTable.IsSlot(owner)) throw r.Fail($"a sacrifice of the player {owner}");
            p.Sacrifices.Add(LoadSacrifice(r, owner, SacrificeEntry(r), load));
        }
        if (v >= 2)
        {
            r.Section("Sacrifice DataRegenerations");
            int m = r.Count(8);
            for (int i = 0; i < m; i++)
            {
                int id = r.Int32();
                p.Regenerations[id] = unchecked((int)r.UInt32());
            }
        }
        if (v >= 3)
        {
            LoadResearch(r, p.Research);
            int dv = r.Section("Sacrifice DataDependencies", 0, 1, 2);
            if (dv >= 2)
            {
                p.DependenciesFlag0D = r.Bool();
                int m = r.Int32();
                if (m < 0 || (long)m * 8 > r.Remaining) throw r.Fail($"{m} dependencies");
                for (int i = 0; i < m; i++)
                {
                    int id = r.Int32();
                    p.Dependencies[id] = r.Bool();
                }
            }
        }
        if (v >= 4)
        {
            r.Section("Sacrifices Free Tickets", 0);
            p.FreeTickets = r.Int32();
        }
    }

    /// <summary>
    /// <c>Sacrifice::Load</c> S 00661990: unique, start tick, the building reference, the fired bits from v1 (a definition with
    /// another number of effects keeps the bits it has room for), the target player from v2 (−1 before).
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    static RunningSacrifice LoadSacrifice(SaveReader r, int owner, RegistryEntry definition, SaveLoad load)
    {
        int v = r.Section("Sacrifice Sacrifice", 0, 1, 2);
        var id = r.Unique();
        int start = unchecked((int)r.UInt32());
        var building = r.Unique();
        bool[] bits = Array.Empty<bool>();
        if (v >= 1)
        {
            bits = new bool[r.Count(4)];
            for (int i = 0; i < bits.Length; i++) bits[i] = r.Bool();
        }
        int target = v >= 2 ? r.Int32() : -1;
        var s = new RunningSacrifice(id, owner, target, definition, start) { Building = building };
        Array.Copy(bits, s.Fired, Math.Min(bits.Length, s.Fired.Length));
        if (v >= 1 && bits.Length != s.Fired.Length)
            load.Warn($"the sacrifice {id} has {bits.Length} fired bits for the {s.Fired.Length} effects of {definition.Key}");
        return s;
    }

    /// <summary>
    /// <c>SacrificeResearch::Load</c> S 0065fcf0: from v2 the running bool, and when running the start tick, the building
    /// reference and the definition; the researched ids (each inserted with the completion tick 0: the original inserts a value
    /// it does not read from the file, and no code reads it back); from v3 the player index.
    /// [decision: closed — format: the original's record, written and read in its layout]
    /// </summary>
    static void LoadResearch(SaveReader r, SacrificeResearch research)
    {
        int v = r.Section("Sacrifice DataResearch", 0, 1, 2, 3);
        if (v < 2) return;
        research.Running = r.Bool();
        if (research.Running)
        {
            research.StartTick = unchecked((int)r.UInt32());
            research.Building = r.Unique();
            research.Definition = r.Entry(BaseKinds.Sacrifice);
        }
        int n = r.Count(4);
        for (int i = 0; i < n; i++) research.Researched[r.Int32()] = 0;
        if (v >= 3) research.PlayerIndex = r.Int32();
    }

    /// <summary>
    /// The building references of the running sacrifices and the running researches are ids in the remake; a building the
    /// village does not have is reported (the original's reference would resolve to none).
    /// </summary>
    public void Relink(SaveLoad load)
    {
        foreach (var p in players)
        {
            foreach (var s in p.Sacrifices)
                if (s.Building.IsValid && BuildingOf(s.Building) is null)
                    load.Warn($"the running sacrifice {s.Id} names the building {s.Building}, which the village does not have");
            if (p.Research.Running && BuildingOf(p.Research.Building) is null)
                load.Warn($"the research of player {p.PlayerIndex} names the building {p.Research.Building}, which the village does not have");
        }
    }

    /// <summary>
    /// <c>NSacrifice::System::PostLoad</c> S 0065f540 → <c>SacrificePlayerTable::PostLoadAll</c> S 00662f50, players 0..7
    /// (<c>SacrificePlayerData::PostLoad</c> S 00662c10): every running sacrifice in list order is announced again as started
    /// (<c>ReattachSacrifices</c> S 00661e60, slot +0xa0), then a running research as started (<c>SacrificeResearch::PostLoad</c>
    /// S 0065fab0, slot +0xa8). The territory toggle is not replayed: the territory grid is in the map part.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        foreach (var p in players)
        {
            foreach (var s in p.Sacrifices)
                World.Emit(new SacrificeState(s.Building, SacrificeStateKind.Started)
                {
                    Sacrifice = s.Id, Definition = s.Definition, Owner = s.Owner, Target = s.Target,
                    RemainingTicks = s.RemainingTicks(World.Tick),
                });
            var research = p.Research;
            if (research.Running)
                World.Emit(new SacrificeState(research.Building, SacrificeStateKind.ResearchStarted)
                    { Definition = research.Definition, Owner = BuildingOf(research.Building)?.Owner ?? p.PlayerIndex });
        }
    }

    /// <summary>
    /// The state in the save's order (<c>NSacrifice::System::Store</c> S 0065f500, <c>SacrificePlayerData::Store</c> S 00662b40,
    /// <c>Sacrifice::Store</c> S 00661050, <c>SacrificeResearch::Store</c> S 0065fc10; §7): <c>initialized</c>; per player the running
    /// sacrifices <c>{owner, definition id, id, start tick, building, fired bits, target}</c>, the cool-downs, the research
    /// (<c>running</c>, then start tick, building and definition when running; the researched ids; the player index), the
    /// dependencies, the free tickets. Then the record's tail (the pause, its start tick, the cinematic flag), the modifier tables
    /// the load rebuilds, and the tail's lock maps. The original's net checksum takes none of it (logic-core.md §3.6): the
    /// building's part is in the village's checksum (<see cref="Village.Building.WriteChecksumRecord"/>).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        _ = ModifierKinds;                                  // a mod's modifiers in the tables before they are hashed
        w.Bool(Initialized);
        foreach (var p in players)
        {
            w.Int32(p.Sacrifices.Count);
            foreach (var s in p.Sacrifices)
            {
                w.Int32(s.Owner);
                w.Int32(s.DefinitionId);
                w.Int64(s.Id.Value);
                w.Int32(s.StartTick);
                w.Int64(s.Building.Value);
                w.Int32(s.Fired.Length);
                foreach (bool f in s.Fired) w.Bool(f);
                w.Int32(s.Target);
            }
            w.Int32(p.Regenerations.Count);
            // a sorted map's enumerator allocates even when the map is empty: the loops over them only when they hold something
            if (p.Regenerations.Count > 0)
                foreach (var (id, start) in p.Regenerations)
                {
                    w.Int32(id);
                    w.Int32(start);
                }
            var r = p.Research;
            w.Bool(r.Running);
            if (r.Running)
            {
                w.Int32(r.StartTick);
                w.Int64(r.Building.Value);
                w.Int32(r.Definition?.Id ?? -1);
            }
            w.Int32(r.Researched.Count);
            if (r.Researched.Count > 0)
                foreach (int id in r.Researched.Keys) w.Int32(id);
            w.Int32(r.PlayerIndex);
            w.Bool(p.DependenciesFlag0D);
            w.Int32(p.Dependencies.Count);
            if (p.Dependencies.Count > 0)
                foreach (var (id, flag) in p.Dependencies)
                {
                    w.Int32(id);
                    w.Bool(flag);
                }
            w.Int32(p.FreeTickets);
        }
        w.Bool(Paused);
        w.Int32(PauseStartTick);
        w.Bool(CinematicActive);
        foreach (var p in players)
        {
            p.Modifiers.WriteState(w);
            w.Int32(p.Locks.Count);
            if (p.Locks.Count > 0)
                foreach (var (id, locked) in p.Locks)
                {
                    w.Int32(id);
                    w.Bool(locked);
                }
            w.Int32(p.AddedOffers.Count);
            if (p.AddedOffers.Count > 0)
                foreach (int id in p.AddedOffers.Keys) w.Int32(id);
        }
    }
}
