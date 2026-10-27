using Core.Game.AI;
using Sadk.Engine.Simulation;

namespace Core.Game;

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

    /// <summary>
    /// The state hash of the record (the checksum leaves it out): what <see cref="Save"/> writes.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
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
            var cell = p.Construction.Streets.SourceCell;
            w.Int32(cell.X);
            w.Int32(cell.Y);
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
