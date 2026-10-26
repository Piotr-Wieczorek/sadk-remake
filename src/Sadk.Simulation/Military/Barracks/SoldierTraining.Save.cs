using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

public sealed partial class SoldierTraining
{
    /// <summary>
    /// <c>SoldierTraining::Store</c> S 00566a90 (<c>VillageCasern</c> v1, military.md §7): the two training slots
    /// (<c>SoldierTrainingSlot::Store</c> S 00569db0, <c>VillageTraining</c> v0: enabled, good id, running), the upgrade
    /// (<c>SoldierUpgrade::Store</c> S 00569ac0, <c>VillageUpgrading</c> v0: enabled, soldier type, active), the required and the
    /// unrequired goods, <c>running</c>, <c>currentSlotIndex</c>.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("VillageCasern", 1);
        foreach (var slot in slots)
        {
            w.Section("VillageTraining", 0);
            w.Bool(slot.Enabled);
            w.Entry(slot.Good);
            w.Bool(slot.Running);
        }
        w.Section("VillageUpgrading", 0);
        w.Bool(Upgrade.Enabled);
        w.Int32(Upgrade.SoldierType);
        w.Bool(Upgrade.Active);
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
        foreach (var slot in slots)
        {
            r.Section("VillageTraining", 0);
            slot.Enabled = r.Bool();
            slot.Good = r.Entry(BaseKinds.Good);
            slot.Running = r.Bool();
        }
        r.Section("VillageUpgrading", 0);
        Upgrade.Enabled = r.Bool();
        Upgrade.SoldierType = r.Int32();
        Upgrade.Active = r.Bool();
        RequiredGoods.LoadFrom(r);
        UnrequiredGoods.LoadFrom(r);
        Running = r.Bool();
        CurrentSlotIndex = v >= 1 ? r.Int32() : 1;
    }
}
