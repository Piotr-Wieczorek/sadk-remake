using Core.Game.AI;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The computer players' state that the original does not save, as an extension section of the remake (save-format.md §3.8):
/// per active computer player the construction back-off pair (<c>ConstructionSystem</c> +0x26c / +0x270, which a load of the
/// original leaves at the constructor's 0), the street builder's source cell (<c>StreetConstruction</c> +0x18) and the casern
/// placement's best cell and score of the running sweep (<c>Casern</c> +0x58 / +0x5c / +0x50, which <c>Casern::Load</c>
/// S 00597da0 leaves at the constructor's (−1, −1) and an unset score), so that a loaded game continues as the uninterrupted
/// one; and the repair flag of <see cref="ComputerPlayerSystem.RepairPending"/>. A save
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
    /// The remake's record (tag <c>Remake AI</c> v1): the repair flag; per slot 0..7 active and, when active, the back-off counter
    /// and limit, the street builder's source cell and (from v1) the casern placement's best cell and score.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Remake AI", 1);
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
            w.Int32(p.Military.Casern.BestPos.X);
            w.Int32(p.Military.Casern.BestPos.Y);
            w.Single(p.Military.Casern.BestScore);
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
            w.Int32(p.Military.Casern.BestPos.X);
            w.Int32(p.Military.Casern.BestPos.Y);
            w.Single(p.Military.Casern.BestScore);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        int version = r.Section("Remake AI", 0, 1);
        var ai = Ai;
        bool repair = r.Bool();
        if (ai is not null) ai.RepairPending = repair;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            if (!r.Bool()) continue;
            int counter = r.Int32(), limit = r.Int32();
            var cell = r.Cell();
            GridPos? best = version >= 1 ? new GridPos(r.Int32(), r.Int32()) : null;
            float bestScore = version >= 1 ? r.Single() : 0f;
            if (ai is null || i >= ai.AiPlayers.Count || !ai.AiPlayers[i].Active) continue;
            ai.AiPlayers[i].Construction.SetBackoff(counter, limit);
            ai.AiPlayers[i].Construction.Streets.SetSourceCell(cell);
            if (best is { } pos)
            {
                ai.AiPlayers[i].Military.Casern.BestPos = pos;
                ai.AiPlayers[i].Military.Casern.BestScore = bestScore;
            }
        }
    }
}
