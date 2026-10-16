using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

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
    /// <c>Settler_LinkDestinationReference</c> S 0053bf50: the settler's home reference (<c>+0xd8</c>), the store it walks into.
    /// </summary>
    void SetDestination(EntityId settler, EntityId building)
    {
        if (SettlerSys?.ById(settler) is { } s) s.Home = building;
    }

    /// <summary>
    /// The settler's virtual test at vtable +0x24 (slot 9; S 0065c7b0 for workers and constructors): true while it has not
    /// arrived; true for a settler that does not exist.
    /// </summary>
    bool HasNotArrived(EntityId settler) => SettlerSys?.ById(settler)?.HasNotArrived ?? true;
}
