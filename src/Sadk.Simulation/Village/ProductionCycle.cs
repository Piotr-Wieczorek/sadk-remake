using Core.Game.Map;
using Core.Game.Statistics;
using Core.Game.Village.Kernels;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The base game's production cycle, <see cref="VillageNames.Production"/>: the original's <c>NVillage::Production</c> calls
/// (the kernels of <see cref="ProductionRules"/> bound to the building, its owner, the map's resource cells and the statistics),
/// moved here unchanged from the village.
/// <para>
/// A mod that changes a building's production chain derives from it, wraps the cycle before it (a constructor taking
/// <see cref="IProductionCycle"/>, <see cref="StackedPiece{TSelf, TContract}"/>) and overrides the steps it changes, asking the
/// base for the rest: an alternative input asks <c>base.CanStart(c with { Recipe = other })</c>, a second product adds to
/// <see cref="Products"/>. Each step without an override runs the piece below; the base game's <see cref="Finish"/> asks
/// <see cref="Products"/> of the uppermost piece.
/// </para>
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>CanStartProduction</term><description>S 00565bd0, complete (<see cref="CanStart"/>)</description></item>
/// <item><term>StartProductionCycle</term><description>S 005657c0, complete (<see cref="Start"/>)</description></item>
/// <item><term>GetProductionDuration</term><description>S 00565ed0, complete (<see cref="Duration"/>)</description></item>
/// <item><term>OnProductionFinished, DeliverProducts</term><description>S 00565f80, S 00565990, complete without the
/// statistics' good-produced notification beyond <c>AddGoodAmount</c> (<see cref="Finish"/>, <see cref="Products"/>)</description></item>
/// <item><term>RequestAllInputs</term><description>S 00565a70, complete (<see cref="RequestInputs"/>)</description></item>
/// <item><term>RebalanceInputRequests, AdjustInputRequest</term><description>S 00565f00, S 00565620, complete
/// (<see cref="RebalanceInputs"/>)</description></item>
/// </list>
/// </summary>
[ModApi]
[SlotImplementation(VillageNames.Production)]
public class ProductionCycle : StackedPiece<ProductionCycle, IProductionCycle>, IProductionCycle
{
    /// <summary>
    /// The base game's cycle (or a mod's that replaces it).
    /// </summary>
    public ProductionCycle() { }

    /// <summary>
    /// A cycle over the one registered before it.
    /// </summary>
    protected ProductionCycle(IProductionCycle below) : base(below) { }

    /// <summary>
    /// <c>CanStartProduction</c> S 00565bd0 (<c>ProductionRules.CanStart</c>):
    /// production on and a worker; an animal breeder below the animal cap of its block or, when it is not, with fewer than the fallback's animals of its bred type there; a mine with a linked resource cell and,
    /// when it must eat, enough food; any other building with <see cref="ProductionContext.Recipe"/> in the input stock.
    /// </summary>
    public virtual bool CanStart(in ProductionContext c)
    {
        if (Below is { } below) return below.CanStart(c);
        var (v, b) = (c.Village, c.Building);
        var d = b.Definition;
        var work = v.WorkOf(d);
        var animals = v.GameConfig.Animals;
        // the animals are counted only for a building the cap applies to, those of the bred type only when the original's
        // test refuses (a count of one type walks the animals)
        int inBlock = work.LimitsAnimalsInBlock ? v.AnimalsInBlock(b) : 0;
        int bred = inBlock > animals.BreedingBlockLimit ? v.BredInBlock(b) : 0;
        return ProductionRules.CanStart(d, work, b.Production, b.WorkerCount, b.InputStock, v.MineOwnerOf(b), !b.FieldConnection.IsNone,
            inBlock, animals.BreedingBlockLimit, c.Recipe, bred, animals.BreedingFallbackLimit);
    }

    /// <summary>
    /// <c>StartProductionCycle</c> S 005657c0 (<c>ProductionRules.Start</c>):
    /// the cycle runs; <see cref="ProductionContext.Recipe"/> leaves the input stock and is requested again at once (an
    /// either-group input: one alternative per unit, in the owner tribe's goods order). Without an owner tribe only the cycle
    /// runs.
    /// </summary>
    public virtual void Start(in ProductionContext c)
    {
        if (Below is { } below)
        {
            below.Start(c);
            return;
        }
        var (v, b) = (c.Village, c.Building);
        var d = b.Definition;
        if (v.OwnerTribeDef(b) is { } tribe) ProductionRules.Start(d, v.WorkOf(d), b.Production, b.InputStock, b.Requests, tribe, v.MineOwnerOf(b), c.Recipe);
        else b.Production.CycleRunning = true;
    }

    /// <summary>
    /// <c>GetProductionDuration</c> S 00565ed0 (<see cref="ProductionRules.Duration"/>): <c>productionTime</c>, for modes 6 and
    /// 10 (the work behaviour's <see cref="Work.IWorkBehaviour.ScalesWithProductionSpeed"/>) times the owner's production-speed
    /// factor (<see cref="IVillageSacrifices.ProductionSpeedFactor"/>, 1.0 without sacrifices).
    /// </summary>
    public virtual float Duration(in ProductionContext c)
    {
        if (Below is { } below) return below.Duration(c);
        var (v, b) = (c.Village, c.Building);
        return ProductionRules.Duration(b.Definition, v.WorkOf(b), v.Sacrifices?.ProductionSpeedFactor(b.Owner) ?? 1f);
    }

    /// <summary>
    /// <c>OnProductionFinished</c> S 00565f80: a mine first takes one unit of its linked cell and, when that fails, drops the
    /// link and delivers nothing; otherwise <c>DeliverProducts</c> S 00565990: the production event of the productivity
    /// statistic, then <see cref="Products"/> of the uppermost piece into the output stock, each counted in the owner's good
    /// statistics (<see cref="StatisticsSystem.AddGoodAmount"/>). Then the cycle ends.
    /// </summary>
    public virtual IReadOnlyList<(RegistryEntry Good, int Amount)> Finish(in ProductionContext c)
    {
        if (Below is { } below) return below.Finish(c);
        var (v, b) = (c.Village, c.Building);
        var d = b.Definition;
        bool deliver = true;
        if (v.WorkOf(d).IsMine(d) && !v.ConsumeFieldResource(b))
        {
            b.FieldConnection = MapPos.None;
            deliver = false;
        }
        var statistics = v.World.TryGetSystem<StatisticsSystem>(out var s) ? s : null;
        if (deliver) statistics?.Productivity.RegisterEvent(VillageSystem.Unique(b));
        var delivered = deliver ? Top.Products(c) : Array.Empty<(RegistryEntry, int)>();
        for (int i = 0; i < delivered.Count; i++) b.OutputStock.AddEntry(delivered[i].Good, delivered[i].Amount);
        b.Production.CycleRunning = false;
        for (int i = 0; i < delivered.Count; i++) statistics?.AddGoodAmount(b.Owner, delivered[i].Good, delivered[i].Amount);
        return delivered;
    }

    /// <summary>
    /// What a finished cycle delivers (<c>DeliverProducts</c> S 00565990): product slots 0 and 1 that are set, each its amount
    /// as the rule <c>production.productAmount</c> gives it (<see cref="VillageSystem.ProductAmount"/>) with the owner's corn
    /// doubling flag. Asked once per cycle that delivers, by <see cref="Finish"/>; a mod's second product is added here.
    /// </summary>
    protected virtual IReadOnlyList<(RegistryEntry Good, int Amount)> Products(in ProductionContext c)
    {
        if (Lower is { } lower) return lower.Products(c);
        var (v, b) = (c.Village, c.Building);
        var delivered = new List<(RegistryEntry, int)>(2);
        int doubling = v.Sacrifices?.CornDoublingFlag(b.Owner) ?? 0;
        for (int slot = 0; slot < 2; slot++)
            if (ProductionRules.ProductOutput(b.Definition, slot, b.Owner, doubling, v.ProductAmount) is { } p) delivered.Add(p);
        return delivered;
    }

    /// <summary>
    /// <c>RequestAllInputs</c> S 00565a70 (<c>ProductionRules.RequestAllInputs</c>):
    /// every entry of <see cref="ProductionContext.Recipe"/> up to the hit-point-scaled stock limit (an either-group input:
    /// every alternative up to the stock limit); nothing without an owner tribe.
    /// </summary>
    public virtual void RequestInputs(in ProductionContext c)
    {
        if (Below is { } below)
        {
            below.RequestInputs(c);
            return;
        }
        var (v, b) = (c.Village, c.Building);
        var d = b.Definition;
        if (v.OwnerTribeDef(b) is not { } tribe) return;
        ProductionRules.RequestAllInputs(d, v.WorkOf(d), b.InputStock, b.Requests, tribe, v.MineOwnerOf(b), b.Hitpoints, c.Recipe);
    }

    /// <summary>
    /// <c>Production::RebalanceInputRequests</c> S 00565f00: for every entry of <see cref="ProductionContext.Recipe"/>,
    /// <c>AdjustInputRequest</c> S 00565620: above the hit-point-scaled limit the surplus is cancelled from the open requests,
    /// then moved from the input to the output stock; below it the difference is requested. The original asks it for any
    /// type with a good in product slot 0 (a barracks and an <c>ignoreGoodCosts</c> type are rebalanced too).
    /// </summary>
    public virtual void RebalanceInputs(in ProductionContext c)
    {
        if (Below is { } below)
        {
            below.RebalanceInputs(c);
            return;
        }
        var b = c.Building;
        int limit = ProductionRules.HpScaledStockLimit(b.Definition, b.Hitpoints);
        foreach (var entry in c.Recipe)
        {
            if (entry.Good?.Entry is not { } good) continue;
            int have = b.InputStock.GetCount(good) + b.Requests.CountRequested(good);
            if (have > limit)
            {
                int surplus = have - limit;
                while (surplus > 0 && b.Requests.CancelRequest(good)) surplus--;
                if (surplus > 0) b.InputStock.TransferEntry(b.OutputStock, good, surplus);
            }
            else if (have < limit)
                for (int i = have; i < limit; i++) b.Requests.AddRequest(good);
        }
    }
}
