using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// Two reference lists of a building that its components keep for others (read in Ghidra 2026-10-16): the packages returning to a
/// depot (ReturningGoodSystem, Depot+0x5c) and the settlers whose home reference names the building (BuildingOrderingComp +0x04).
/// Both are saved with the building (Building.Store.cs) and released when it is destroyed (VillageSystem.Removal.cs).
/// </para>
/// </remarks>
public sealed partial class Building
{
    /// <summary>
    /// <c>Depot+0x5c</c> <c>ReturningGoodSystem</c>: the free packages being returned to this building, in link order
    /// (<c>ReturningGoodSystem::AddPackage</c> S 0055f8a0 appends, <c>RemovePackage</c> S 0055f3e0 erases the first match). Kept
    /// by the transport (<see cref="TransportSystem.ReleaseReturningPackages"/>).
    /// </summary>
    public List<EntityId> ReturningPackages { get; } = new();

    /// <summary>
    /// <c>BuildingOrderingComp+0x04</c> <c>homeSettlers</c>: the settlers whose home reference (<c>settler +0xd8</c>) is this
    /// building, in link order (<c>Settler_LinkDestinationReference</c> S 0053bf50 appends, <c>Settler_UnlinkHomeBuilding</c>
    /// S 0053bf80 erases the first match).
    /// </summary>
    public List<EntityId> HomeSettlers { get; } = new();
}
