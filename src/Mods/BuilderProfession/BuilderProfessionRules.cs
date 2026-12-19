using Core.Game;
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
/// builderprofession's dispatch: a builder leaves the depot as the worker he is to become, as the original's order system makes
/// every settler what it is when it leaves (<c>SettlerSpawn::ConsumeSettlerGood</c> S 00564360: the profession paid at the
/// supplier, settlers-jobs.md §3.1, "Training"). When a builder is made for a new site (<see cref="GameSystem.OnSettlerSpawned"/>:
/// the order system has made him at the supplier's entrance and linked him to his site, before his first update) and the site's
/// building has a worker slot no other builder of it is promised:
/// <list type="bullet">
/// <item>the worker good's cost list less the builder's own (<see cref="BuilderCosts.Missing"/>: a tool for a tool, normally
/// nothing) is taken from the supplier's output stock, the depot he leaves; a supplier that cannot pay sends a plain builder;</item>
/// <item>he is drawn as that worker (<see cref="SettlerSystem.SetLook"/>, <c>Settler.Look</c>): the worker's model with the
/// builder's work and tool, on his way and on the site. The look is the promise: at the end of the construction
/// <see cref="BuilderBecomesWorker"/> takes the job for him.</item>
/// </list>
/// A promised builder who goes home instead (the site removed, the slot taken at the end) gives back what was paid for him when
/// he enters a depot, as the original's <c>OnSettlerEntered</c> S 00564eb0 gives back a settler's cost list: the base game
/// returns the builder's own, this system the rest (<see cref="GameSystem.OnSettlerRemoved"/>, the look in
/// <see cref="EntityRemoved.Look"/>). One who dies loses it, as any settler's tool is lost with him. An upgrade's builder and a
/// ship's are never promised: the building keeps its workers through an upgrade, a shipyard's site builds a ship.
/// <para>
/// No state of its own: the promise is the builder's look, which the settler saves and hashes. With the mod's switch off it
/// subscribes nothing, so the match is core.game's.
/// </para>
/// </summary>
[SimSystem("builderprofession.dispatch", After = "core.game.village", Before = "core.game.village.remakestate")]
public sealed class BuilderSentAsWorker : GameSystem
{
    public override void Start(MatchSetup setup)
    {
        if (!BuilderProfessionSettings.IsOn(World)) return;
        OnSettlerSpawned(s =>
        {
            if (s is Constructor builder) Promise(builder);
        });
        OnSettlerRemoved(e =>
        {
            if (e.Reason == RemoveReason.Entered && e.Look is { } look && e.Type is { } profession && e.Into.IsValid) Refund(e.Into, look, profession);
        });
    }

    /// <summary>
    /// Promises <paramref name="builder"/>, just made for his site, as its building's worker when a slot is free and the depot
    /// he leaves pays the difference; nothing when not.
    /// </summary>
    void Promise(Constructor builder)
    {
        var village = World.System<VillageSystem>();
        if (village.ById(builder.Site) is not { } site || !site.UnderConstruction || site.Upgrade.Active) return;
        if (site.Definition.Size == VillageConstructorJobs.ShipSiteSize || site.Owner != builder.Player) return;
        if (BuilderCosts.WorkerOf(site) is not { } worker) return;
        var settlers = World.System<SettlerSystem>();
        int promised = settlers.Of(SettlerType.Constructor)
            .Count(c => c != builder && c is Constructor other && other.Site == site.Id && ReferenceEquals(other.Look, worker));
        if (site.WorkerCount + promised >= site.Definition.Production.WorkerLimit) return;
        // the depot he was made at (SpawnSettlerOfGood S 00564e00: at the supplier's entrance)
        if (Supplier(village, builder) is not { } supplier) return;
        var missing = BuilderCosts.Missing(worker, builder.Profession);
        if (missing.Count > 0)
        {
            if (!supplier.OutputStock.HasAll(missing)) return;
            supplier.OutputStock.RemoveList(missing);
            World.Emit(new BuildingStockChanged(supplier.Id));
        }
        settlers.SetLook(builder, worker);
    }

    // the owner's building whose entrance the new builder stands on
    static Building? Supplier(VillageSystem village, Constructor builder)
    {
        foreach (var b in village.Buildings)
            if (b.Owner == builder.Player && b.Entrance == builder.Cell && b.Finished) return b;
        return null;
    }

    // a promised builder entered a depot: what was paid for him beyond his own cost list goes back into it
    void Refund(EntityId into, RegistryEntry look, RegistryEntry profession)
    {
        if (World.System<VillageSystem>().ById(into) is not { } depot) return;
        var missing = BuilderCosts.Missing(look, profession);
        if (missing.Count == 0) return;
        depot.OutputStock.AddList(missing);
        World.Emit(new BuildingStockChanged(depot.Id));
    }
}

/// <summary>
/// builderprofession's <c>construction.builderFinished</c> (<see cref="IBuilderFinishedRule"/>), over core.game's (the original's:
/// the builder walks back to a depot). A builder who left the depot as the building's worker (<see cref="BuilderSentAsWorker"/>:
/// his look is the site's worker good) takes his slot (<see cref="VillageSystem.TakeAsWorker"/>); what he was paid for came from
/// the depot when he left, and a unit of the builder's cost list the worker does not need (<see cref="BuilderCosts.Spare"/>) is
/// put down at the building's flag as a package and carried off, as a cancelled upgrade's goods are (<c>SpillGoodsOntoFlag</c>
/// S 0064d9d0, <see cref="TransportSystem.PutPackageOnFlag"/>). Every other builder walks back: one sent as a plain builder
/// (no free slot or no payment when he left), an upgrade's, one whose building changed its worker since, and a promised one
/// whose slot is taken or whose flag cannot take the spare goods; a promised one gives back what was paid for him when he
/// enters a depot.
/// </summary>
[SlotImplementation(Setting = BuilderProfessionSettings.Switch)]
public sealed class BuilderBecomesWorker(IBuilderFinishedRule below) : BuilderFinishedLayer(below)
{
    public override void Finish(in BuilderFinishedQuery query)
    {
        if (query.Site.Upgrade.Active || !Convert(query.Site, query.Builder, query.Village)) base.Finish(query);
    }

    /// <summary>
    /// Takes <paramref name="builder"/>, promised as the worker of <paramref name="b"/>, as its worker and puts his spare goods
    /// at its flag; false and nothing changed when he was not promised as this building's worker, the building has no free
    /// slot, or the flag cannot take the spare goods.
    /// </summary>
    public static bool Convert(Building b, Constructor builder, VillageSystem village)
    {
        if (BuilderCosts.WorkerOf(b) is not { } worker || !ReferenceEquals(builder.Look, worker)) return false;
        if (!village.CanTakeAsWorker(b, builder)) return false;
        var spare = BuilderCosts.Spare(worker, builder.Profession);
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
        if (village.TakeAsWorker(b, builder) is null) return false;
        if (flag is not null) RemovalSpill.Spill(spare, g => flag.Stacks.IsFullForGood(g), g => transport!.PutPackageOnFlag(flag, g));
        return true;
    }
}

/// <summary>
/// What a builder who becomes a worker costs: the two professions' cost lists (<c>gp_addCost</c>) compared per good.
/// </summary>
public static class BuilderCosts
{
    /// <summary>
    /// The worker good of <paramref name="b"/> (<c>bp_setWorker</c>, a good of the worker settler type) when it has a worker
    /// slot (<c>bp_setWorkerLimit</c>); null for a building without one (the castle, the depots, the military buildings, the
    /// shipyards).
    /// </summary>
    public static RegistryEntry? WorkerOf(Building b)
    {
        var production = b.Definition.Production;
        return production.WorkerLimit > 0 && production.Worker?.Entry is { Definition: GoodDef { SettlerType: SettlerType.Worker } } worker ? worker : null;
    }

    /// <summary>
    /// What <paramref name="worker"/> costs beyond what <paramref name="builder"/> brings (per good the worker's count less the
    /// builder's, where that is more than none), in good order.
    /// </summary>
    public static List<GoodAmount> Missing(RegistryEntry worker, RegistryEntry builder) =>
        Difference(Tally(worker), Tally(builder)).Select(m => new GoodAmount(Ref<GoodDef>.To(m.Key), m.Value)).ToList();

    /// <summary>
    /// What <paramref name="builder"/> brings that <paramref name="worker"/> does not need (per good), in good order.
    /// </summary>
    public static SortedDictionary<RegistryEntry, int> Spare(RegistryEntry worker, RegistryEntry builder) => Difference(Tally(builder), Tally(worker));

    // per good a − b where that is more than none, in good order
    static SortedDictionary<RegistryEntry, int> Difference(Dictionary<RegistryEntry, int> a, Dictionary<RegistryEntry, int> b)
    {
        var result = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        foreach (var (good, count) in a)
            if (count - b.GetValueOrDefault(good) is var d and > 0) result[good] = d;
        return result;
    }

    // a profession's cost list summed per good
    static Dictionary<RegistryEntry, int> Tally(RegistryEntry profession)
    {
        var sum = new Dictionary<RegistryEntry, int>();
        if ((profession.Definition as GoodDef)?.Costs is not { } list) return sum;
        foreach (var e in list)
            if (GoodLists.GoodOf(e) is { } g && e.Amount > 0) sum[g] = sum.GetValueOrDefault(g) + e.Amount;
        return sum;
    }
}
