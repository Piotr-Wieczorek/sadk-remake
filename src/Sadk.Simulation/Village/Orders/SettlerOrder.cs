using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Orders;

/// <summary>
/// A settler order (<c>NVillage::Order</c>, 0x160 bytes, derives from <c>NLogic::Need</c>; village-buildings.md §2.6): the
/// settler good wanted, the tick of its creation, its id, and the one target it is linked to (a building, a flag, a street or
/// a ship; the three soldier slots of the military come with it).
/// </summary>
[ModApi]
public sealed partial class SettlerOrder
{
    internal SettlerOrder(EntityId id, RegistryEntry good, int tick)
    {
        Id = id;
        Good = good;
        Tick = tick;
    }

    /// <summary>
    /// +0x50 <c>unique</c>: drawn by <c>Order::ctor</c> S 00568b80.
    /// </summary>
    public EntityId Id { get; }

    /// <summary>
    /// +0x48 <c>goodId</c>: the settler good wanted.
    /// </summary>
    public RegistryEntry Good { get; }

    /// <summary>
    /// +0x4c <c>tick</c>: the logic tick of the creation (<c>Need::Init</c> S 007756f0); lower is older.
    /// </summary>
    public int Tick { get; }

    /// <summary>
    /// +0x08: the requesting building, or null.
    /// </summary>
    public Building? Building { get; internal set; }

    /// <summary>
    /// +0x60: the requesting flag (specialists), or none.
    /// </summary>
    public EntityId Flag { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x80: the requesting street (carriers), or none.
    /// </summary>
    public EntityId Street { get; internal set; } = EntityId.None;

    /// <summary>
    /// The flag of the requesting street (<c>street +0x38</c>), the target of a street order.
    /// </summary>
    public EntityId StreetFlag { get; internal set; } = EntityId.None;

    /// <summary>
    /// The ship whose expedition asked for the settler (<c>OrderLink_LinkShip</c> S 0053cd20); none otherwise.
    /// </summary>
    public EntityId Ship { get; internal set; } = EntityId.None;

    /// <summary>
    /// The category a mod ordered the settler under (<see cref="VillageSystem.CreateBuildingOrder(Building, RegistryEntry,
    /// OrderCategory)"/>), or null: the order's target decides it (<see cref="Category"/>).
    /// </summary>
    public OrderCategory? OwnCategory { get; internal set; }

    // the player whose index block holds the order, and the category it was registered under (both fixed when it was linked)
    internal int IndexPlayer { get; set; } = -1;

    internal OrderCategory? IndexCategory { get; set; }

    /// <summary>
    /// The remake's marks of an order that waits without a supplier (<see cref="OrderUnserved"/>, docs/remake/mod-api.md M5): bit 0
    /// under <see cref="IndexCategory"/>, bit 1 under its <see cref="OrderCategory.AlsoIndexedUnder"/> (an order indexed twice is
    /// visited in both buckets, each with its own supplier search, <c>OrderSystem::Update</c> S 005626c0). Set at the first visit of
    /// the order's node that finds no supplier, cleared at the first that finds one; kept, saved and hashed by the village's list
    /// of such orders (<see cref="VillageSystem.UnservedOrders"/>, the extension section <c>core.game.village.remakestate</c>), not
    /// by the original's record.
    /// </summary>
    internal byte UnservedMarks { get; set; }

    /// <summary>
    /// The order's mark for its visit under <paramref name="category"/>: 1 for <see cref="IndexCategory"/>, 2 for the category it is
    /// also indexed under, 0 for any other.
    /// </summary>
    internal byte UnservedMarkOf(OrderCategory category) =>
        ReferenceEquals(category, IndexCategory) ? (byte)1 : ReferenceEquals(category, IndexCategory?.AlsoIndexedUnder) ? (byte)2 : (byte)0;

    /// <summary>
    /// Whether the order waits without a supplier: the last visit of its node found none (<see cref="OrderUnserved"/>), under any
    /// category it is indexed under, and none has found one since (<see cref="OrderSupplierFound"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsUnserved => UnservedMarks != 0;

    /// <summary>
    /// <see cref="IsUnserved"/> for the visit under <paramref name="category"/> (the order's own, or the one it is also indexed
    /// under); false for any other category.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool IsUnservedUnder(OrderCategory category) => (UnservedMarks & UnservedMarkOf(category)) != 0;

    /// <summary>
    /// <c>+0xa0 + slot × 0x40</c>: the military exchange slot (0 promotion, 1 kind exchange, 2 replacement) the order serves; −1 for
    /// none.
    /// </summary>
    public int SoldierSlot { get; internal set; } = -1;

    /// <summary>
    /// The slot's military building (<c>+0xa0 + slot × 0x40</c>), or null.
    /// </summary>
    public Building? SlotBuilding { get; internal set; }

    /// <summary>
    /// The slot's old soldier (<c>+0xc0 + slot × 0x40</c>), the one the order replaces.
    /// </summary>
    public EntityId SlotSoldier { get; internal set; } = EntityId.None;

    /// <summary>
    /// The id of the order's category (<see cref="IOrderCategory.Id"/>): the mod's (<see cref="OwnCategory"/>), else the
    /// target's by <c>VillageOrder_GetCategory</c> S 005686a0, the original's numbers (<see cref="OrderCategoryNames"/>) tested
    /// in this order: 4 soldier slot 1; 1 soldier slot 0 (also registered under 2); 5 soldier slot 2; 3 a finished building
    /// whose type is <c>depot</c>, or <c>casern</c> with a soldier good; 0 any other building; 6 a ship (an expedition's
    /// soldier); 0 a street or a flag. Computed each time: a building's category changes when it is finished.
    /// </summary>
    public int Category
    {
        get
        {
            if (OwnCategory is { } own) return own.Id;
            switch (SoldierSlot)
            {
                case 1: return 4;
                case 0: return 1;
                case 2: return 5;
            }
            if (Building is { } b)
            {
                var d = b.Definition;
                bool soldier = Good.Definition is GoodDef { SettlerType: SettlerType.Soldier };
                return b.Finished && (d.Depot || (d.Military.Casern && soldier)) ? 3 : 0;
            }
            return Ship.IsValid ? 6 : 0;
        }
    }
}
