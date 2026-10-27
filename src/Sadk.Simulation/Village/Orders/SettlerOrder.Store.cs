using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Orders;

/// <remarks>
/// <para>
/// The order's serialisation (village-buildings.md §7): the savegame record (<c>Order::Store</c> S 00568f00, <c>Order::Load</c>
/// S 00568f90), the checksum part and the state hash's remainder, in one place.
/// </para>
/// </remarks>
public sealed partial class SettlerOrder
{
    /// <summary>
    /// <c>Order::Store</c> S 00568f00 (<c>Village Order</c> v2): unique, flag, street, 3 and per soldier slot its building and
    /// old soldier, then the <c>NLogic::Need</c> base (<c>Need::Store</c> S 00775740, <c>Logic Need</c> v0: building, ship, good
    /// id, creation tick).
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Village Order", 2);
        w.Unique(Id);
        w.Unique(Flag);
        w.Unique(Street);
        w.Count(3);
        for (int slot = 0; slot < 3; slot++)
        {
            bool mine = slot == SoldierSlot;
            w.Unique(mine ? SlotBuilding?.Id ?? EntityId.None : EntityId.None);
            w.Unique(mine ? SlotSoldier : EntityId.None);
        }
        w.Section("Logic Need", 0);
        w.Unique(Building?.Id ?? EntityId.None);
        w.Unique(Ship);
        w.Entry(Good);
        w.UInt32(unchecked((uint)Tick));
    }

    /// <summary>
    /// <c>Order::Load</c> S 00568f90: <c>Village Order</c> v1 has one slot without a count, v0 none; the first slot with a
    /// building is the order's. The buildings are resolved through <paramref name="byId"/>; one the save does not hold is
    /// reported.
    /// </summary>
    internal static SettlerOrder Load(SaveReader r, Func<EntityId, Building?> byId, SaveLoad load)
    {
        int v = r.Section("Village Order", 0, 1, 2);
        var id = r.Unique();
        var flag = r.Unique();
        var street = r.Unique();
        int slots = v >= 2 ? r.Count(40) : v == 1 ? 1 : 0;
        int soldierSlot = -1;
        var slotBuilding = EntityId.None;
        var slotSoldier = EntityId.None;
        for (int s = 0; s < slots; s++)
        {
            var building = r.Unique();
            var soldier = r.Unique();
            if (building.IsValid && soldierSlot < 0) (soldierSlot, slotBuilding, slotSoldier) = (s, building, soldier);
        }
        r.Section("Logic Need", 0);
        var needBuilding = r.Unique();
        var ship = r.Unique();
        var good = r.Entry(BaseKinds.Good) ?? throw r.Fail($"the order {id} without a good");
        int tick = unchecked((int)r.UInt32());
        var o = new SettlerOrder(id, good, tick) { Flag = flag, Street = street, Ship = ship };
        if (needBuilding.IsValid && (o.Building = byId(needBuilding)) is null)
            load.Warn($"order {id}: its building {needBuilding} is not in the save");
        if (soldierSlot >= 0)
        {
            o.SoldierSlot = soldierSlot;
            o.SlotSoldier = slotSoldier;
            if ((o.SlotBuilding = byId(slotBuilding)) is null) load.Warn($"order {id}: its military building {slotBuilding} is not in the save");
        }
        return o;
    }

    /// <summary>
    /// The order's checksum part: id, good, tick, the building, the flag, the street, the ship.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w)
    {
        w.Int64(Id.Value);
        GoodOrder.WriteId(w, Good);
        w.Int32(Tick);
        w.Int64(Building?.Id.Value ?? -1);
        w.Int64(Flag.Value);
        w.Int64(Street.Value);
        w.Int64(Ship.Value);
    }

    /// <summary>
    /// What the save keeps (<c>Village Order</c> v2) and the checksum leaves out: the soldier slot, its building and soldier.
    /// </summary>
    internal void WriteState(ChecksumWriter w)
    {
        w.Int32(SoldierSlot);
        w.Int64(SlotBuilding?.Id.Value ?? -1);
        w.Int64(SlotSoldier.Value);
    }
}
