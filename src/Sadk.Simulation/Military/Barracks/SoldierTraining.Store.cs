using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

/// <remarks>
/// <para>
/// The soldier training's serialisation (military.md §7): the save and load of <c>VillageCasern</c> and its checksum part, in
/// one place; the slots' and the upgrade's parts are theirs (<see cref="TrainingSlot"/>, <see cref="SoldierUpgrade"/>).
/// </para>
/// </remarks>
public sealed partial class SoldierTraining
{
    /// <summary>
    /// <c>SoldierTraining::Store</c> S 00566a90 (<c>VillageCasern</c> v1, military.md §7): the two training slots
    /// (<see cref="TrainingSlot.Save"/>), the upgrade (<see cref="SoldierUpgrade.Save"/>), the required and the unrequired goods,
    /// <c>running</c>, <c>currentSlotIndex</c>.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("VillageCasern", 1);
        foreach (var slot in slots) slot.Save(w);
        Upgrade.Save(w);
        RequiredGoods.Save(w);
        UnrequiredGoods.Save(w);
        w.Bool(Running);
        w.Int32(CurrentSlotIndex);
    }

    /// <summary>
    /// The load (S 00566a90's mirror): <c>currentSlotIndex</c> from v1 (the constructor's 1 before).
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("VillageCasern", 0, 1);
        foreach (var slot in slots) slot.Load(r);
        Upgrade.Load(r);
        RequiredGoods.LoadFrom(r);
        UnrequiredGoods.LoadFrom(r);
        Running = r.Bool();
        CurrentSlotIndex = v >= 1 ? r.Int32() : 1;
    }

    /// <summary>
    /// <c>"VillageCasern"</c> (S 00566a90): the two slots, the upgrade, the two good lists, running, the slot index. The
    /// building's checksum writes it for <c>casern</c> types only (village-buildings.md §7, place 10).
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        foreach (var slot in slots) slot.WriteChecksum(w);
        Upgrade.WriteChecksum(w);
        RequiredGoods.WriteChecksum(w);
        UnrequiredGoods.WriteChecksum(w);
        w.Bool(Running);
        w.Int32(CurrentSlotIndex);
    }
}
