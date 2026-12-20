using Core.Game.Settlers;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The village's links to the settlers (<see cref="ISettlerWorkplaces"/>; core.game's <see cref="SettlerSystem"/>), owned by the
/// <see cref="VillageSystem"/>: making a settler at a building's entrance and the references that make it a worker or a
/// builder (<c>VillageLink_*</c> S 0053c410..S 0053c460), and their release when the settler goes.
/// </summary>
/// <param name="village">The village: the workplaces and the sites.</param>
/// <param name="settlers">The settlers; null without a settler system (no settler is made, no reference set).</param>
public sealed class VillageWorkplaces(VillageSystem village, SettlerSystem? settlers) : ISettlerWorkplaces
{
    /// <summary>
    /// The worker's destructor (<c>VillageLink_UnlinkWorker</c> S 0053c440: its slot cleared, the count down) and the builder's
    /// (the site's builder reference cleared, so the next tick orders another).
    /// </summary>
    public void SettlerDestroyed(Settler settler)
    {
        switch (settler)
        {
            case Worker w when village.ById(w.WorkplaceBuilding) is { } b:
                b.RemoveWorker(w.Id);
                break;
            case Constructor c when village.ById(c.Site) is { } site:
                village.UnlinkBuilder(site, c.Id);
                break;
        }
    }

    /// <summary>
    /// <c>NSettlers::System::CreateSettler(player, cell, good, leaveBuilding)</c> S 00656500: the new settler's id, none when
    /// the good is no settler or there is no settler system.
    /// [decision: closed — the village's door to SettlerSystem.CreateSettler, which a mod calls]
    /// </summary>
    internal EntityId CreateSettler(int player, MapPos cell, RegistryEntry good, bool leaveBuilding) =>
        settlers?.CreateSettler(player, cell, good, leaveBuilding)?.Id ?? EntityId.None;

    /// <summary>
    /// The worker's workplace reference (<c>+0x120</c>), set by <c>VillageLink_LinkWorker</c> and cleared by its unlink; the
    /// presentation learns it (<see cref="WorkplaceChanged"/>).
    /// </summary>
    internal void SetWorkplace(EntityId settler, EntityId building)
    {
        if (settlers?.ById(settler) is not Worker w) return;
        w.WorkplaceBuilding = building;
        village.World.Emit(new WorkplaceChanged(settler, building));
    }

    /// <summary>
    /// The builder's site (<c>Constructor+0x188</c>), set by <c>VillageLink_LinkBuilder</c> and cleared by its unlink.
    /// </summary>
    internal void SetSite(EntityId settler, EntityId building)
    {
        if (settlers?.ById(settler) is Constructor c) c.Site = building;
    }

    /// <summary>
    /// The settler's virtual test at vtable +0x24 (slot 9; S 0065c7b0 for workers and constructors): true while it has not
    /// arrived; true for a settler that does not exist.
    /// [decision: closed — the village's door to Settler.HasNotArrived, which is public]
    /// </summary>
    internal bool HasNotArrived(EntityId settler) => settlers?.ById(settler)?.HasNotArrived ?? true;
}
