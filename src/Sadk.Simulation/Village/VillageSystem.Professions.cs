using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Village;

public sealed partial class VillageSystem
{
    /// <summary>
    /// Whether <see cref="TakeAsWorker"/> would take <paramref name="settler"/> as a worker of <paramref name="b"/>: the building
    /// is finished, of the settler's owner, and has a free worker slot (its <c>WorkerCount</c> below <c>bp_setWorkerLimit</c>,
    /// BuildingProperty <c>+0x7c</c>) and a worker good (<c>bp_setWorker</c>, <c>+0x90</c>) whose settlers are workers; the
    /// settler is held by the settler system, not dying, carries no package and is on land
    /// (<see cref="SettlerSystem.ChangeProfession"/>). Asks; changes nothing.
    /// </summary>
    [ModApi]
    public bool CanTakeAsWorker(Building b, Settler settler)
    {
        var production = b.Definition.Production;
        return SettlerSys is { } settlers && ReferenceEquals(settlers.ById(settler.Id), settler) && !settler.IsDying
            && !settler.Package.IsValid && !settler.Ship.IsValid && !settler.Movement.IsAboard
            && b.Finished && b.Owner == settler.Player && b.WorkerCount < production.WorkerLimit
            && production.Worker?.Entry is { Definition: GoodDef { SettlerType: SettlerType.Worker } };
    }

    /// <summary>
    /// A remake addition: <paramref name="settler"/> becomes a worker of <paramref name="b"/> in place, with the same id, where
    /// it stands (the original makes every worker new at a depot: <c>OrderSystem_SpawnSettlerForOrder</c> S 005624f0; the base
    /// game never calls this). When <see cref="CanTakeAsWorker"/> holds:
    /// <list type="number">
    /// <item>a builder leaves its site first, as the original's finished builder does (<c>VillageLink_UnlinkBuilder</c>, the
    /// <c>ConstructBuilding</c> end of S 0065e1d0); every other link of the settler goes with its old object
    /// (<see cref="SettlerSystem.ChangeProfession"/>);</item>
    /// <item>the settler changes to the building's worker good (<c>bp_setWorker</c>) in place
    /// (<see cref="SettlerSystem.ChangeProfession"/>);</item>
    /// <item>it is linked as the building's worker (<see cref="LinkWorker"/>: <c>VillageLink_LinkWorker</c> S 0053c410,
    /// <c>Workers::AddWorker</c> S 0055b420 and the workplace reference <c>+0x120</c>);</item>
    /// <item>it stands on the building's flag, where a worker from a depot arrives (a builder's <c>ConstructBuilding</c> ends
    /// beside the site, off the street net, where no street walk starts), and in state 1 its job starts as any worker's:
    /// <c>GoToWorkingPlace</c> into the building, then <c>ChooseNextWork</c> on the work cell (<c>Worker::Update</c>
    /// S 0065d7f0);</item>
    /// <item>when that fills the building's last slot its open orders for the worker good are cancelled
    /// (<see cref="CancelOrdersForGood"/>, S 0055bcd0), so no second worker comes for the slot it took; with slots left, the
    /// building's own request (<c>Building::Update</c> S 0055e2f0 → S 0055ccd0) fills them as usual.</item>
    /// </list>
    /// Pays nothing: what the change costs (the worker good's <c>gp_addCost</c>) is the caller's rule. Returns the worker, or
    /// null and nothing changed.
    /// </summary>
    [ModApi]
    public Worker? TakeAsWorker(Building b, Settler settler)
    {
        if (!CanTakeAsWorker(b, settler)) return null;
        var good = b.Definition.Production.Worker!.Entry!;
        if (settler is Constructor builder && ById(builder.Site) is { } site)
        {
            UnlinkBuilder(site, builder.Id);
            builder.Site = EntityId.None;
        }
        if (SettlerSys!.ChangeProfession(settler, good, EntranceFlagCell(b)) is not Worker worker) return null;
        LinkWorker(b, worker.Id);
        if (b.WorkerCount >= b.Definition.Production.WorkerLimit) CancelOrdersForGood(b, good);
        return worker;
    }
}
