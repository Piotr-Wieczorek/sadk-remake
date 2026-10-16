using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A settler order (<c>NVillage::Order</c>, 0x160 bytes, derives from <c>NLogic::Need</c>; village-buildings.md §2.6): the
/// settler good wanted, the tick of its creation, its id, and the one target it is linked to (a building, a flag, a street or
/// a ship; the three soldier slots of the military come with it).
/// </summary>
public sealed class SettlerOrder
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
    /// The player whose index block holds the order, and the category it was registered under (both fixed when it was
    /// linked).
    /// </summary>
    internal int IndexPlayer { get; set; } = -1;

    internal int IndexCategory { get; set; } = -1;

    /// <summary>
    /// <c>VillageOrder_GetCategory</c> S 005686a0 for the targets that exist: 3 for a finished building whose type is
    /// <c>depot</c>, or <c>casern</c> with a soldier good; 0 for any other building and for a street or a flag. (The soldier
    /// slots, categories 1, 2, 4 and 5, and the ship, category 6, come with the military and the navy.)
    /// </summary>
    public int Category
    {
        get
        {
            if (Building is { } b)
            {
                var d = b.Definition;
                bool soldier = Good.Definition is GoodDef { SettlerType: SettlerType.Soldier };
                return b.Finished && (d.Depot || (d.Military.Casern && soldier)) ? 3 : 0;
            }
            return 0;
        }
    }
}
