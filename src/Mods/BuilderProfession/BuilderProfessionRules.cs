using Core.Game.Logic;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace BuilderProfession;

/// <summary>
/// builderprofession's <c>construction.builderFinished</c> (<see cref="IBuilderFinishedRule"/>), over core.game's (the original's:
/// the builder walks back to a depot). A finished building with a free worker slot takes its builder as its first worker
/// (<see cref="VillageSystem.TakeAsWorker"/>); the building's own worker request fills any further slot as usual. The rule is the
/// worker limit alone (<c>bp_setWorkerLimit</c>): a building without a slot (the castle, the depots, the guard houses, towers
/// and fortresses, the shipyards) and one whose slots are taken send the builder back. An upgrade's builder always walks back:
/// the building keeps its workers through the upgrade, and when its builder finishes it still has its old type (the upgrade
/// completes in the next tick, <c>NVillage::Upgrade::Complete</c> S 005672c0).
/// <para>
/// The change pays the worker good's cost list (<c>gp_addCost</c>) less the builder's own, which the builder brings (a tool for
/// a tool, normally nothing): a unit the worker needs beyond the builder's comes from the owner's nearest finished depot (by
/// hex distance, the first in the depot list on a tie) on the site's street net that holds all of them, and a unit of the
/// builder's that the worker does not need is put down at the building's flag as a package and carried off, as a cancelled
/// upgrade's goods are (<c>SpillGoodsOntoFlag</c> S 0064d9d0, <see cref="TransportSystem.PutPackageOnFlag"/>). When no depot
/// can pay, or the flag is full for a good to put down, the builder walks back as without the mod.
/// </para>
/// </summary>
[Rule(Setting = BuilderProfessionSettings.Switch)]
public sealed class BuilderBecomesWorker(IBuilderFinishedRule below) : IBuilderFinishedRule
{
    public void Finish(in BuilderFinishedQuery query)
    {
        if (query.Site.Upgrade.Active || !Convert(query.Site, query.Builder, query.Village)) below.Finish(query);
    }

    /// <summary>
    /// Takes <paramref name="builder"/> as the first worker of <paramref name="b"/> and settles the cost; false and nothing
    /// changed when the building has no free slot, no depot can pay the difference, or the flag cannot take the builder's
    /// spare goods.
    /// </summary>
    public static bool Convert(Building b, Constructor builder, VillageSystem village)
    {
        if (!village.CanTakeAsWorker(b, builder)) return false;
        var worker = b.Definition.Production.Worker!.Entry!;
        var missing = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        var spare = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        var need = Tally((worker.Definition as GoodDef)?.Costs);
        var brought = Tally((builder.Profession.Definition as GoodDef)?.Costs);
        foreach (var good in need.Keys.Union(brought.Keys))
        {
            int d = need.GetValueOrDefault(good) - brought.GetValueOrDefault(good);
            if (d > 0) missing[good] = d;
            else if (d < 0) spare[good] = -d;
        }
        Flag? flag = null;
        TransportSystem? transport = null;
        if (spare.Count > 0)
        {
            if (!village.World.TryGetSystem<TransportSystem>(out var t) || village.EntranceFlagOf(b) is not { } f) return false;
            transport = t;
            foreach (var good in spare.Keys)
                if (f.Stacks.IsFullForGood(good)) return false;
            flag = f;
        }
        var cost = missing.Select(m => new GoodAmount(Ref<GoodDef>.To(m.Key), m.Value)).ToList();
        Building? payer = null;
        if (cost.Count > 0 && (payer = Payer(village, b, cost)) is null) return false;
        if (village.TakeAsWorker(b, builder) is null) return false;
        if (payer is not null)
        {
            payer.OutputStock.RemoveList(cost);
            village.World.Emit(new BuildingStockChanged(payer.Id));
        }
        if (flag is not null) RemovalSpill.Spill(spare, g => flag.Stacks.IsFullForGood(g), g => transport!.PutPackageOnFlag(flag, g));
        return true;
    }

    // a cost list summed per good
    static Dictionary<RegistryEntry, int> Tally(IReadOnlyList<GoodAmount>? list)
    {
        var sum = new Dictionary<RegistryEntry, int>();
        if (list is null) return sum;
        foreach (var e in list)
            if (GoodLists.GoodOf(e) is { } g && e.Amount > 0) sum[g] = sum.GetValueOrDefault(g) + e.Amount;
        return sum;
    }

    // the owner's nearest finished depot on the site's street net that holds the whole cost
    static Building? Payer(VillageSystem village, Building b, IReadOnlyList<GoodAmount> cost)
    {
        var at = village.EntranceFlagOf(b);
        Building? best = null;
        int bestDistance = int.MaxValue;
        foreach (var depot in village.DepotBuildings)
        {
            if (depot.Owner != b.Owner || !depot.Finished || !depot.OutputStock.HasAll(cost)) continue;
            if (at is not null && (village.EntranceFlagOf(depot) is not { } df || df.NetContinent(1) != at.NetContinent(1))) continue;
            int distance = HexGrid.Distance(depot.Cell, b.Cell);
            if (distance < bestDistance)
            {
                best = depot;
                bestDistance = distance;
            }
        }
        return best;
    }
}
