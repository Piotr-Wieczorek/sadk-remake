using Core.Game.AI;
using Core.Game.AI.Save;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// The computer players' section, after the street net's (<c>GameFile_SaveLogic</c> S 005a9ec0 item 8; save-format.md §3.3,
/// ai-player.md §7), in the original's layout: every computer player with its modules, the military maps of the active slots,
/// the AI tick and the two shared resource maps. The state the original does not save (the construction back-off, the street
/// builder's source cell) is the remake's extension (<see cref="AiRemakeStateSystem"/>).
/// <para>
/// A save written by the remake before its AI was saved (a remake part without the extension) holds every computer player
/// inactive and the shared grids in their constructors' form: such a save is repaired at the first tick after the load
/// (<see cref="RepairUnsavedComputers"/>).
/// </para>
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.streetnet")]
public sealed partial class ComputerPlayerSystem : ISaveSection
{
    readonly AiLoad?[] loading = new AiLoad?[PlayerTable.SlotCount];

    /// <summary>
    /// Set by the load of a remake save without the AI's extension (written before the AI was saved), until the first tick
    /// repairs it (<see cref="RepairUnsavedComputers"/>).
    /// </summary>
    public bool RepairPending { get; internal set; }

    /// <summary>
    /// <c>NAI::System::Store</c> S 00581ad0: the tag <c>AI System</c> v2; <c>initialized</c>; per slot 0..7 the AI player
    /// (<see cref="AiPlayer.Save"/>) and, when the slot's player of the player table is active, its military map; the AI tick;
    /// the resource map; the low-resolution resource map; <c>enabled</c>.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("AI System", 2);
        WriteBody(w);
    }

    /// <summary>
    /// <c>NAI::System::StoreBody</c> S 00581b90: <see cref="Save"/> after its tag, the record the checksum hashes.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    void WriteBody(SaveWriter w)
    {
        w.Bool(Initialized);
        var table = World.TryGetSystem<PlayerTable>(out var t) ? t : null;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            players[i].Save(w);
            if (table?.IsActive(i) == true) militaryMaps[i].Save(w);
        }
        w.UInt32(AiTick);
        ResourceMap.Save(w);
        LowResResourceMap.Save(w);
        w.Bool(Enabled);
    }

    /// <summary>
    /// Item 9 of <c>nGame::System::ComputeChecksum</c> S 00784080: <c>NAI::System::StoreBody</c> S 00581b90 on the checksum
    /// stream, so the record of <see cref="WriteBody"/> hashed in the untagged form (<see cref="ChecksumWriter.Record{T}"/>).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w) => w.Record(this, static (s, ai) => ai.WriteBody(s));

    /// <summary>
    /// The lockstep checks the computer players in a piece per slot and one for the shared state (docs/remake/multiplayer.md §6): a
    /// computer player's maps cover the whole map (six on a 1024 x 1024 map: 17 ms to hash whole on a capped processor).
    /// </summary>
    public override int StatePieces => PlayerTable.SlotCount + 1;

    /// <summary>
    /// Piece <c>i</c> below <see cref="PlayerTable.SlotCount"/>: slot <c>i</c>'s computer player and, when the slot's player is
    /// active, its military map; the last piece: <c>initialized</c>, the AI tick, the two resource maps and <c>enabled</c>. Together
    /// the record of <see cref="WriteBody"/> in the same form.
    /// </summary>
    public override void WriteStatePiece(int piece, int pieces, ChecksumWriter w) =>
        w.Record((System: this, Piece: piece), static (s, p) => p.System.WritePiece(s, p.Piece));

    void WritePiece(SaveWriter w, int piece)
    {
        if (piece < PlayerTable.SlotCount)
        {
            players[piece].Save(w);
            if (World.TryGetSystem<PlayerTable>(out var table) && table.IsActive(piece)) militaryMaps[piece].Save(w);
            return;
        }
        w.Bool(Initialized);
        w.UInt32(AiTick);
        ResourceMap.Save(w);
        LowResResourceMap.Save(w);
        w.Bool(Enabled);
    }

    /// <summary>
    /// <c>NAI::System::Load</c> S 005821f0: the players (made anew by <see cref="SimSystem.Start"/>) loaded; the military maps by
    /// the version (none at 0, every slot's at 1, the active slots' from 2; a map not read keeps its constructor's form); the
    /// grid size and the cell data; the AI tick; the two resource maps; <c>enabled</c>.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        int v = r.Section("AI System", 0, 1, 2);
        Initialized = r.Bool();
        var table = World.TryGetSystem<PlayerTable>(out var t) ? t : null;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var ctx = loading[i] = new AiLoad(load);
            players[i].Load(r, ctx);
            if (v >= 1 && (v < 2 || table?.IsActive(i) == true)) militaryMaps[i].Load(r);
        }
        ResizeCellData();
        AiTick = r.UInt32();
        ResourceMap.Load(r);
        LowResResourceMap.Load(r);
        Enabled = r.Bool();
        RepairPending = load.Save.RemakeOffset >= 0 && !load.Save.Extensions.ContainsKey(AiRemakeStateSystem.SystemId);
        formerHumans.Clear();
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (load.Save.TurnsComputer(i) && table?.IsActive(i) == true && !players[i].Active) formerHumans.Add(i);
        if (RepairPending)
            load.Warn("the save was written before the computer players were saved: they are activated anew at the first tick");
    }

    /// <summary>
    /// <c>NAI::Player::PostLoad</c> S 00582e10 per active player: the references of the loaded records resolved, now that the
    /// village's buildings and the street net's flags exist.
    /// </summary>
    public void Relink(SaveLoad load)
    {
        for (int i = 0; i < players.Length; i++)
        {
            if (loading[i] is { } ctx) players[i].Relink(ctx);
            loading[i] = null;
        }
    }

    // the players that were humans in the loaded save and are computer players now (SaveGame.TurnsComputer), until the first tick
    readonly List<int> formerHumans = new();

    /// <summary>
    /// Whether players of the loaded save that were humans wait for their computer player (<see cref="ActivateFormerHumans"/>).
    /// </summary>
    public bool FormerHumansPending => formerHumans.Count > 0;

    /// <summary>
    /// The players a load turned from humans into computer players (<see cref="SaveGame.TurnsComputer"/>: a human of a network save
    /// nobody took in the room, or the other humans of a network save loaded offline): at the first tick after the load each gets its
    /// computer player as at the game's start (<c>NAI::System::ActivatePlayer</c> S 00581c40 with the profile of the slot's level, its
    /// start position), mirroring the buildings and harbours it owns; the mpsave mod does the same for its former humans
    /// (multiplayer-save.md "Loading a network save offline"). At the tick, not in the load: the activation takes ids, which a load
    /// must not. Every machine of a match loads with the same seats, so all activate the same players at the same tick.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ActivateFormerHumans()
    {
        var setup = World.StartSetup;
        var starts = Map.Info.StartPositions;
        foreach (int i in formerHumans)
        {
            var p = Players[i];
            if (!p.Active || p.Kind != SlotKind.Computer || players[i].Active || i >= starts.Count) continue;
            int raw = i < setup.Slots.Count ? setup.Slots[i].AiLevel : 0;
            ActivateComputer(p, starts[i], ProfileFor(i, raw));
        }
        formerHumans.Clear();
    }

    /// <summary>
    /// The repair of a save the remake wrote before it saved its computer players (its section held every player inactive and
    /// the shared grids unsized, so the loaded game had no computer player): at the first tick after the load, when the shared
    /// grids are unsized they are sized and filled as for a new game (<see cref="ResizeForMapSize"/>), then every computer slot
    /// of the start setup whose game player is active and whose computer player is not is activated as at the game's start
    /// (<c>NAI::System::ActivatePlayer</c> S 00581c40 with the profile of the slot's level, its start position), mirroring the
    /// buildings and harbours it owns now. A remake-only repair: the original never writes such a save. Scripts' own
    /// <c>ai_enable</c> profiles of such a save are not restored.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    void RepairUnsavedComputers()
    {
        RepairPending = false;
        if (!ResourceMap.Initialized && Map.Width > 0) ResizeForMapSize();
        var setup = World.StartSetup;
        var starts = Map.Info.StartPositions;
        for (int i = 0; i < players.Length; i++)
        {
            var p = Players[i];
            if (!p.Active || p.Kind != SlotKind.Computer || players[i].Active || i >= starts.Count) continue;
            int raw = i < setup.Slots.Count ? setup.Slots[i].AiLevel : 0;
            ActivateComputer(p, starts[i], ProfileFor(i, raw));
        }
    }
}
