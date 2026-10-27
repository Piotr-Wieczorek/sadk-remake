using Core.Game.AI.Save;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The cell system's serialisation (ai-player.md §7), the save record and its checksum part in one place:
/// CellSystem::Store S 0058acd0 and Load S 0058b360 with the records of its sub-steps (CellDepotCreation S 0059e340 / S
/// 0059e380, CellExpansion S 0059e050 / S 0059e090, CellValidator S 0059d830 / S 0059d870, CellClearing S 0059d630 / S
/// 0059d680) and of the cells (Cell::Store S 00594d80, Load S 00596130).
/// </para>
/// </remarks>
public sealed partial class CellSystem
{
    /// <summary>
    /// <c>CellSystem::Store</c> S 0058acd0: the tag <c>Ai CellSystem</c> v0; active; CellDepotCreation; CellExpansion (the tag
    /// <c>Ai CellExpansion</c> v0, active, the request); the cell count and every cell in vector order; CellValidator (the tag
    /// <c>AI CellValidator</c> v0, active, the cursor); CellClearing. The remake keeps one active byte for the system and its
    /// validator (both set by <c>CellSystem::Activate</c> and cleared together); it is written for both.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai CellSystem", 0);
        w.Bool(Active);
        DepotCreation.Save(w);
        w.Section("Ai CellExpansion", 0);
        w.Bool(CellExpansionActive);
        AiSave.Target(w, CellExpansionTarget);
        w.Count(cells.Count);
        foreach (var c in cells) c.Save(w);
        w.Section("AI CellValidator", 0);
        w.Bool(Active);
        AiSave.Iterator(w, Validator);
        Clearing.Save(w);
    }

    /// <summary>
    /// <c>CellSystem::Load</c> S 0058b360: the fields of <see cref="Save"/>; each cell is made (<c>Cell::ctor</c>), loaded, filed by
    /// Unique and appended to the vector. The territory map is not stamped here: its own record holds the cell ids. The
    /// validator's active byte is read and, as the remake keeps one byte, dropped.
    /// </summary>
    internal void Load(SaveReader r, AiLoad ctx)
    {
        foreach (var c in cells.ToList()) RemoveCellQuietly(c);
        r.Section("Ai CellSystem", 0);
        Active = r.Bool();
        DepotCreation.Load(r);
        r.Section("Ai CellExpansion", 0);
        CellExpansionActive = r.Bool();
        AiSave.Target(r, CellExpansionTarget);
        int n = r.Count(12);
        for (int i = 0; i < n; i++)
        {
            var c = new AiCell(Player);
            c.Load(r, ctx);
            cells.Add(c);
            byPos[c.Pos] = c;
        }
        r.Section("AI CellValidator", 0);
        r.Bool();
        AiSave.Iterator(r, Validator);
        Clearing.Load(r);
    }

    void RemoveCellQuietly(AiCell c)
    {
        cells.Remove(c);
        byPos.Remove(c.Pos);
    }

    /// <summary>
    /// The cell system's checksum part, <c>CellSystem::Store</c> S 0058acd0 without the tags (ai-player.md §7): active;
    /// CellDepotCreation; CellExpansion (<c>CellExpansion::Store</c> S 0059e050: active, the request); the cell count and every
    /// cell; CellValidator; CellClearing.
    /// </summary>
    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        DepotCreation.Write(w);
        w.Bool(CellExpansionActive);
        CellExpansionTarget.Write(w);
        w.UInt32((uint)cells.Count);
        foreach (var c in cells) c.Write(w);
        w.Bool(Active);
        Validator.Write(w);
        Clearing.Write(w);
    }
}
