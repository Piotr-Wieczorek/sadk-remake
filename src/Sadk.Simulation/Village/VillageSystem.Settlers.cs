using Core.Game.Settlers;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

// The village's links to the settlers (core.game's SettlerSystem): making a settler at a building's entrance and the
// references that make it a worker, a builder or a stored settler (VillageLink_* S 0053c410..S 0053c460,
// Settler_LinkDestinationReference S 0053bf50).
public sealed partial class VillageSystem : ISettlerWorkplaces
{
    /// <summary>
    /// The worker's destructor (<c>VillageLink_UnlinkWorker</c> S 0053c440: its slot cleared, the count down) and the builder's
    /// (the site's builder reference cleared, so the next tick orders another).
    /// </summary>
    public void SettlerDestroyed(Settler settler)
    {
        switch (settler)
        {
            case Worker w when ById(w.WorkplaceBuilding) is { } b:
                b.RemoveWorker(w.Id);
                break;
            case Constructor c when ById(c.Site) is { } site:
                UnlinkBuilder(site, c.Id);
                break;
        }
    }

    SettlerSystem? SettlerSys => World.TryGetSystem<SettlerSystem>(out var s) ? s : null;

    /// <summary>
    /// <c>NSettlers::System::CreateSettler(player, cell, good, leaveBuilding)</c> S 00656500: the new settler's id, none when
    /// the good is no settler or there is no settler system.
    /// </summary>
    EntityId CreateSettler(int player, MapPos cell, RegistryEntry good, bool leaveBuilding) =>
        SettlerSys?.CreateSettler(player, cell, good, leaveBuilding)?.Id ?? EntityId.None;

    /// <summary>
    /// The worker's workplace reference (<c>+0x120</c>), set by <c>VillageLink_LinkWorker</c> and cleared by its unlink; the
    /// presentation learns it (<see cref="WorkplaceChanged"/>).
    /// </summary>
    void SetWorkplace(EntityId settler, EntityId building)
    {
        if (SettlerSys?.ById(settler) is not Worker w) return;
        w.WorkplaceBuilding = building;
        World.Emit(new WorkplaceChanged(settler, building));
    }

    /// <summary>
    /// The builder's site (<c>Constructor+0x188</c>), set by <c>VillageLink_LinkBuilder</c> and cleared by its unlink.
    /// </summary>
    void SetSite(EntityId settler, EntityId building)
    {
        if (SettlerSys?.ById(settler) is Constructor c) c.Site = building;
    }

    /// <summary>
    /// <c>Settler_LinkDestinationReference</c> S 0053bf50: the settler's home reference (<c>+0xd8</c>), the store it walks into,
    /// set, and the settler appended to the building's home settlers (<c>ReferencesSettler::Add</c> on
    /// <c>BuildingOrderingComp+0x04</c>, <see cref="Building.HomeSettlers"/>). A previous home keeps its entry, as in the original
    /// (the reference is overwritten, not unlinked). [known] The only caller is <c>VillageOrder_LinkSettlerToDestination</c>
    /// S 00561e20, in its category-3 branch (<c>VillageOrder_GetCategory</c> S 005686a0: a target building not under construction
    /// with def+0x54, the depot flag, or def+0xf1 and a soldier good); nothing else writes settler+0xd8 but the reference's load
    /// and clear.
    /// </summary>
    void SetDestination(EntityId settler, EntityId building)
    {
        if (SettlerSys?.ById(settler) is not { } s || ById(building) is not { } b) return;
        s.Home = building;
        b.HomeSettlers.Add(settler);
    }

    /// <summary>
    /// <c>Settler_UnlinkHomeBuilding(settler, building)</c> S 0053bf80: the settler's home reference cleared
    /// (<c>NLogicReference_ClearIds</c> on <c>+0xd8</c>) and the first entry of the settler erased from the building's home
    /// settlers (<c>AiReferences_RemoveByUniqueId</c>).
    /// </summary>
    static void UnlinkHomeBuilding(Settler? settler, EntityId settlerId, Building b)
    {
        if (settler is not null) settler.Home = EntityId.None;
        b.HomeSettlers.Remove(settlerId);
    }

    /// <summary>
    /// <c>BuildingOrderingComp::Destroy</c> S 00563c10 (from <c>Building::dtor</c> S 0055ce70): while the building has home
    /// settlers, the last one is unlinked (<see cref="UnlinkHomeBuilding"/>), so every settler walking to the torn-down store
    /// loses its home reference and <see cref="MoveToHome"/> takes the no-home branch. An id whose settler no longer exists is
    /// erased as well, a guard for an unreachable state: [known] home links are made only by <c>Settler_LinkDestinationReference</c>
    /// S 0053bf50 ← <c>VillageOrder_LinkSettlerToDestination</c> S 00561e20 ← <c>AssignOrderToSettler</c> S 00562580 (from
    /// <c>OrderSystem::Update</c> S 005626c0 with a freshly spawned settler, S 005624f0, or from
    /// <c>Soldier::TryCompleteOrderAtCurrentPos</c> S 0065a340 only when the home is invalid, S 00777700), so a settler never holds
    /// two home links; with <c>Settler::dtor</c> S 006568b0 and this destroy, home lists never hold dead settlers.
    /// </summary>
    void ReleaseHomeSettlers(Building b)
    {
        while (b.HomeSettlers.Count > 0)
        {
            var id = b.HomeSettlers[^1];
            UnlinkHomeBuilding(SettlerSys?.ById(id), id, b);
        }
    }

    /// <summary>
    /// The home half of <c>NSettlers::Settler::dtor</c> S 006568b0 (after the carried package's discard): a valid home reference
    /// is unlinked from its building (<see cref="UnlinkHomeBuilding"/>). A building that no longer exists leaves only the
    /// reference to clear, a guard for an unreachable state: [known] <c>BuildingOrderingComp::Destroy</c> S 00563c10 unlinks every
    /// listed settler (<c>Settler_UnlinkHomeBuilding</c> S 0053bf80 clears +0xd8), so no home reference outlives its building.
    /// </summary>
    public void UnlinkHome(Settler settler)
    {
        if (!settler.Home.IsValid) return;
        if (ById(settler.Home) is { } b) UnlinkHomeBuilding(settler, settler.Id, b);
        else settler.Home = EntityId.None;
    }

    /// <summary>
    /// The settler's virtual test at vtable +0x24 (slot 9; S 0065c7b0 for workers and constructors): true while it has not
    /// arrived; true for a settler that does not exist.
    /// </summary>
    bool HasNotArrived(EntityId settler) => SettlerSys?.ById(settler)?.HasNotArrived ?? true;
}
