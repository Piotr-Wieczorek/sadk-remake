using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The NPC's serialisation: its save record, its load, its checksum record (<see cref="WriteUntagged"/>) and its part
/// of the state hash, in one place; the base's are <see cref="Settler"/>'s (Settler.Store.cs).
/// </para>
/// </remarks>
public partial class Npc
{
    /// <summary>
    /// <c>NPC::Store</c> S 0065dc60: the tag <c>SettlersNPC</c> v0, the target cell, the target vertex, byte active, then the
    /// base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        w.Section("SettlersNPC", 0);
        w.Cell(TargetCell);
        w.Fine(TargetFine);
        w.Bool(ActiveFlag);
        SaveDerived(w, typeof(Npc));
        SaveBase(w);
    }

    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersNPC", 0);
        TargetCell = r.Cell();
        TargetFine = r.Fine();
        ActiveFlag = r.Bool();
        LoadDerived(r, load, typeof(Npc));
        LoadBase(r);
    }

    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Int32(TargetCell.X); w.Int32(TargetCell.Y);
        w.Int32(TargetFine.X); w.Int32(TargetFine.Y);
        w.Bool(ActiveFlag);
        WriteDerivedChecksum(w, typeof(Npc));
        WriteBaseUntagged(w);
    }
}
