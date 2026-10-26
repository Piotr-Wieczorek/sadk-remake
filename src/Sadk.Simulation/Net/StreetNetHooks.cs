using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// What the street net asks of the systems that own buildings, settlers, packages and settler orders (streets-transport.md
/// §4): a system of the world that implements it is asked in tick order. Every method has the answer the net gives when
/// nobody implements it (no carrier holds a package, nothing is ordered, no building blocks), so the net runs before the
/// village, settlers and transport are built. The calls are made at the original's points, so their order (and the ids
/// they draw) is the original's.
/// </summary>
public interface IStreetNetHooks
{
    /// <summary>
    /// <c>Carrier::IsCarryingPackage</c> S 0065a770: the carrier's package reference is valid and the package is not lying
    /// on a flag (the ×3 rule of the flag search).
    /// </summary>
    bool IsCarryingPackage(EntityId carrier) => false;

    /// <summary>
    /// A carrier slot was linked (<c>Carrier::AssignToStreet</c> S 0065b150, from <c>StreetLink_LinkCarrierSlot78/98</c>): the
    /// settler's street reference is set and the settler movement callback raised.
    /// </summary>
    void CarrierLinked(Street street, EntityId carrier, int slot) { }

    /// <summary>
    /// A carrier slot was unlinked (<c>StreetLink_UnlinkCarrierSlot78/98</c> S 0053ca80 / S 0053cb40, after the continents):
    /// the settler's street reference is cleared and, with <paramref name="discardPackage"/>, the package in his hands is
    /// discarded (<c>Transport_DiscardHeldPackage</c>; a package he only claimed on a flag is released).
    /// </summary>
    void CarrierUnlinked(Street street, EntityId carrier, int slot, bool discardPackage) { }

    /// <summary>
    /// The street-net side of a split took a carrier over (<c>StreetNet_AssignCarrierToSplitStreet</c> S 00664fb0): the cell
    /// the carrier stands on or steps to (<c>SettlerMovement+0x28</c> while stepping on a street walk, else <c>+0x128</c>);
    /// null when the hook does not know the carrier.
    /// </summary>
    MapPos? CarrierCell(EntityId carrier) => null;

    /// <summary>
    /// A building's anchor cell (<c>Building+0x20</c>), or null when the hook does not know the building.
    /// </summary>
    MapPos? BuildingCell(EntityId building) => null;

    /// <summary>
    /// <c>OrderSystem::CreateOrder(good)</c> linked to the street (<c>Street::Update</c> S 00668e10): a settler order for a
    /// carrier of the street; the order's id, or null when this system does not serve street orders.
    /// </summary>
    EntityId? CreateStreetOrder(Street street, RegistryEntry good) => null;

    /// <summary>
    /// <c>NVillage::OrderSystem::RemoveOrder</c>: a pending order of a removed street or flag goes.
    /// </summary>
    void RemoveOrder(EntityId order) { }

    /// <summary>
    /// <c>NVillage::System::RemoveBuilding(building, true)</c>, the last step of <c>RemoveFlag</c> S 00665c10 for a flag with a
    /// building reference.
    /// </summary>
    void RemoveBuilding(EntityId building) { }

    /// <summary>
    /// The building part of <c>Flag::GetRemoveBlockReason</c> S 00669f70: 3 the building is in a fight, 2 it is the
    /// headquarters type, 4 it is not player-buildable, else 0.
    /// </summary>
    int BuildingRemoveBlockReason(EntityId building) => 0;

    /// <summary>
    /// The flag destructor's work on others (<c>NNet::Flag::dtor</c> S 0066a8d0, after the street links): the packages on the
    /// flag discarded or detached, the pending orders removed, the queued settlers unlinked, the harbour unlinked.
    /// </summary>
    void FlagDestroyed(Flag flag) { }

    /// <summary>
    /// The last step of a sea street's destructor (<c>NNet::Street::dtor</c> S 00669210): the ship route unlinked (the navy's).
    /// </summary>
    void SeaStreetRemoved(Street street) { }

    /// <summary>
    /// The batch-editing mode (<c>NLogic::Edit</c> query, vtable +4): a new street gets its carrier at once and a removed
    /// one removes its carriers. False in a game.
    /// </summary>
    bool BatchEditing => false;
}
