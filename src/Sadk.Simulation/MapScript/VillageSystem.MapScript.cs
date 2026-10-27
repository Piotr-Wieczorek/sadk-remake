using Core.Game.Map;
using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's operations that only map scripts reach directly (lua-runtime.md §3.7: menu.createBuilding S 005d9a30,
/// menu.createBuildingWithSettler S 005d9ac0), kept beside the bindings.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>NVillage::Construction::Complete</c> S 0055ef00 on the building's effective construction, as <c>menu.createBuilding</c>
    /// and <c>menu.createBuildingWithSettler</c> call it right after <see cref="PlaceBuilding"/>: the ware requests cleared, both
    /// remaining values 0, the "completed" event when work was left.
    /// </summary>
    public void CompleteFromScript(Building b) => CompleteConstruction(b);

    /// <summary>
    /// <c>NVillage::TerritoryUpdater::Activate</c> S 00565350, called unconditionally by <c>menu.createBuildingWithSettler</c>: the
    /// territory source of a type with a territory range, the sight, the updater active. No test of an earlier activation, as
    /// in the original.
    /// </summary>
    public void ActivateTerritoryFromScript(Building b) => ActivateTerritory(b, World.System<MapSystem>());

    /// <summary>
    /// <c>NVillage::Workers::SpawnWorker</c> S 0055b6a0: the type's worker (<c>bp_setWorker</c>, property +0x90) created for the
    /// owner at the entrance (<c>Building+0xf8</c>) without leaving a building, linked (<c>VillageLink_LinkWorker</c>), then
    /// <c>Worker::SetInitialStateInBuilding</c> S 0065c710: state <c>Work</c> (0x1d) for a building whose working mode is
    /// <c>Idling</c> (8; <see cref="Work.IWorkBehaviour.StartsInWork"/>), <c>Rest</c> (0x23) for any other. Null when the type has no worker good.
    /// </summary>
    public Settler? SpawnWorker(Building b)
    {
        if (b.Definition.Production.Worker?.Entry is not { } good || SettlerSys is not { } settlers) return null;
        if (settlers.CreateSettler(b.Owner, b.Entrance, good, false) is not { } worker) return null;
        LinkWorker(b, worker.Id);
        worker.State = WorkOf(b).StartsInWork ? SettlerStates.Work : SettlerStates.Rest;
        return worker;
    }
}
