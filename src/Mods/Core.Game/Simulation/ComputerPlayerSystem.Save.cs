using Core.Game.AI;
using Sadk.Engine.Simulation;

namespace Core.Game;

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

    /// <summary>
    /// The repair of a save the remake wrote before it saved its computer players (its section held every player inactive and
    /// the shared grids unsized, so the loaded game had no computer player): at the first tick after the load, when the shared
    /// grids are unsized they are sized and filled as for a new game (<see cref="ResizeForMapSize"/>), then every computer slot
    /// of the start setup whose game player is active and whose computer player is not is activated as at the game's start
    /// (<c>NAI::System::ActivatePlayer</c> S 00581c40 with the profile of the slot's level, its start position), mirroring the
    /// buildings and harbours it owns now. A remake-only repair: the original never writes such a save. Scripts' own
    /// <c>ai_enable</c> profiles of such a save are not restored.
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
            ActivateComputer(p, starts[i], raw switch { 1 => 2, 2 => 3, _ => 1 });
        }
    }
}

/// <summary>
/// The computer players' state that the original does not save, as an extension section of the remake (save-format.md §3.8):
/// per active computer player the construction back-off pair (<c>ConstructionSystem</c> +0x26c / +0x270, which a load of the
/// original leaves at the constructor's 0) and the street builder's source cell (<c>StreetConstruction</c> +0x18), so that a
/// loaded game continues as the uninterrupted one; and the repair flag of <see cref="ComputerPlayerSystem.RepairPending"/>. A save
/// without it (the original's) keeps the original's values after a load. The system has no tick of its own.
/// </summary>
[SimSystem(SystemId, After = "core.game.ai", Before = "core.game.sacrifices")]
[SaveSection(SavePart.Extension)]
public sealed class AiRemakeStateSystem : SimSystem, ISaveSection
{
    /// <summary>
    /// The system's id, also the key of its extension section.
    /// </summary>
    public const string SystemId = "core.game.ai.remakestate";

    ComputerPlayerSystem? Ai => World.TryGetSystem<ComputerPlayerSystem>(out var ai) ? ai : null;

    /// <summary>
    /// The remake's record (tag <c>Remake AI</c> v0): the repair flag; per slot 0..7 active and, when active, the back-off counter
    /// and limit and the street builder's source cell.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Remake AI", 0);
        var ai = Ai;
        w.Bool(ai?.RepairPending ?? false);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var p = ai is not null && i < ai.AiPlayers.Count ? ai.AiPlayers[i] : null;
            bool active = p?.Active ?? false;
            w.Bool(active);
            if (!active) continue;
            w.Int32(p!.Construction.BackoffCounter);
            w.Int32(p.Construction.BackoffLimit);
            w.Cell(p.Construction.Streets.SourceCell);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Remake AI", 0);
        var ai = Ai;
        bool repair = r.Bool();
        if (ai is not null) ai.RepairPending = repair;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            if (!r.Bool()) continue;
            int counter = r.Int32(), limit = r.Int32();
            var cell = r.Cell();
            if (ai is null || i >= ai.AiPlayers.Count || !ai.AiPlayers[i].Active) continue;
            ai.AiPlayers[i].Construction.SetBackoff(counter, limit);
            ai.AiPlayers[i].Construction.Streets.SetSourceCell(cell);
        }
    }
}
