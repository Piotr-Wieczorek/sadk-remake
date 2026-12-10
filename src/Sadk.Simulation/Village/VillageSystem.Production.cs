using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Statistics;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The production of a finished building (NVillage::Production; village-buildings.md §3.7, §3.8): the calls the worker's movies
/// make (CanStartProduction S 00565bd0, StartProductionCycle S 005657c0, GetProductionDuration S 00565ed0, OnProductionFinished S
/// 00565f80), the input requests and the switch. The rules are the kernels' (ProductionRules, MineRules); this file binds them to
/// the building, its owner, the map's resource cells and the statistics. Barracks hand all of it to the soldier-training
/// component (Military/Barracks/VillageSystem.Training.cs).
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// What the mine food rule asks of the owner: the player kind (<c>Player+0x08</c>, 1 = computer), the match's
    /// start-resources level (<c>Player+0xec</c>) and the sacrifice flag 7.
    /// </summary>
    public MineOwner MineOwnerOf(Building b)
    {
        var p = PlayerTable.IsSlot(b.Owner) ? World.System<PlayerTable>()[b.Owner] : null;
        return new MineOwner(p is null ? 0 : (int)p.Kind, p?.State ?? 0, Sacrifices?.MinerNeedNoFoodFlag(b.Owner) ?? 0);
    }

    /// <summary>
    /// <c>Production::RequestAllInputs</c> S 00565a70 through the match's production cycle
    /// (<see cref="IProductionCycle.RequestInputs"/>); barracks hand over to the soldier training (<see cref="RequestTrainingInputs"/>).
    /// </summary>
    public void RequestAllInputs(Building b)
    {
        var d = b.Definition;
        if (d.Military.Casern)
        {
            RequestTrainingInputs(b);
            return;
        }
        Production.RequestInputs(ProductionOf(b));
    }

    IProductionCycle? production;

    /// <summary>
    /// The match's production cycle, <see cref="VillageNames.Production"/> (core.game's <see cref="ProductionCycle"/>, the
    /// original's; a mod's over it): every production call of the village goes through it.
    /// </summary>
    public IProductionCycle Production => production ??=
        World.Named.TryGet<IProductionCycle>(VillageNames.ProductionRegistry, VillageNames.Production, out var cycle) ? cycle
            : throw new InvalidOperationException($"the village asks for {VillageNames.Production}, which no mod of the set registers");

    /// <summary>
    /// The question the village asks the production cycle about the building: the building and its type's recipe
    /// (<see cref="ProductionRules.RecipeOf"/>).
    /// </summary>
    public ProductionContext ProductionOf(Building b) => new(this, b, ProductionRules.RecipeOf(b.Definition));

    /// <summary>
    /// <c>Production::CanStartProduction</c> S 00565bd0, asked by the worker, through the match's production cycle
    /// (<see cref="IProductionCycle.CanStart"/>; core.game's <see cref="ProductionCycle.CanStart"/>): production
    /// on and a worker; an animal breeder below the animal cap of its block; a mine with a linked resource cell and, when it must
    /// eat, enough food; any other building with its recipe in the input stock. Barracks: the soldier training
    /// (<see cref="CanStartTraining"/>).
    /// </summary>
    public bool CanStartProduction(Building b)
    {
        var d = b.Definition;
        if (d.Military.Casern) return CanStartTraining(b);
        return Production.CanStart(ProductionOf(b));
    }

    internal int AnimalsInBlock(Building b) => ResourceSys?.AnimalsInBlock(b.Cell) ?? 0;

    /// <summary>
    /// <c>NVillage::Production::ProducesGoods</c> S 00565550: product slot 0 is set and the type is not a catapult (whose slot 0
    /// is its ammunition).
    /// </summary>
    public static bool ProducesGoods(BuildingDef d) => d.Production.Product.Good is not null && !d.Military.Catapult;

    /// <summary>
    /// The mining good of the type's product (<c>GoodProperty +0xbc</c>, S 00553070): the ground resource or deposit good its
    /// gatherer or mine takes.
    /// </summary>
    public static RegistryEntry? ProductMiningGood(BuildingDef d) => MiningGoodOf(d);

    /// <summary>
    /// <c>Production::StartProductionCycle</c> S 005657c0 through the match's production cycle
    /// (<see cref="IProductionCycle.Start"/>): the cycle runs; the recipe
    /// leaves the input stock and is requested again at once (an either-group input: one alternative per unit, in the owner
    /// tribe's goods order). Barracks start the training's next slot instead (<see cref="StartTraining"/>).
    /// </summary>
    public void StartProductionCycle(Building b)
    {
        var d = b.Definition;
        if (d.Military.Casern) StartTraining(b);
        else Production.Start(ProductionOf(b));
        World.Emit(new ProductionChanged(b.Id, b.ProductionEnabled, b.Production.CycleRunning));
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>Production::GetProductionDuration</c> S 00565ed0 through the match's production cycle
    /// (<see cref="IProductionCycle.Duration"/>, asked for the barracks too): <c>productionTime</c>, for
    /// modes 6 and 10 (the work behaviour's <see cref="Work.IWorkBehaviour.ScalesWithProductionSpeed"/>) times the owner's
    /// production-speed factor (<see cref="IVillageSacrifices.ProductionSpeedFactor"/>, 1.0 without sacrifices).
    /// </summary>
    public float ProductionDuration(Building b) => Production.Duration(ProductionOf(b));

    IProductAmountRule? productAmount;

    /// <summary>
    /// The match's rule <c>production.productAmount</c> (<see cref="IProductAmountRule"/>, docs/remake/mods.md §14), taken from
    /// the world's rule set once: how many units a product slot yields (core.game's: a farm's product and corn doubled while the
    /// blessing of the fields runs, <see cref="Rules.CoreGameProductAmount"/>).
    /// </summary>
    public IProductAmountRule ProductAmount => productAmount ??= World.Rules.Get<IProductAmountRule>();

    /// <summary>
    /// <c>Production::OnProductionFinished</c> S 00565f80 through the match's production cycle
    /// (<see cref="IProductionCycle.Finish"/>), announced (<see cref="ProductionChanged"/>, and <see cref="ProductsDelivered"/>
    /// when it delivered): a mine first takes one unit of its linked cell
    /// (<see cref="ConsumeFieldResource"/>) and, when that fails, drops the link and delivers nothing; otherwise
    /// <c>DeliverProducts</c> S 00565990: the production event of the productivity statistic, then the products (slot 0 and 1,
    /// each its amount as the rule <c>production.productAmount</c> gives it, <see cref="ProductAmount"/>) into the
    /// output stock, each counted in the owner's good statistics (<see cref="StatisticsSystem.AddGoodAmount"/>). Then the cycle
    /// ends. Barracks finish the training instead (<see cref="FinishTraining"/>).
    /// </summary>
    public IReadOnlyList<(RegistryEntry Good, int Amount)> OnProductionFinished(Building b)
    {
        var d = b.Definition;
        IReadOnlyList<(RegistryEntry Good, int Amount)> delivered = Array.Empty<(RegistryEntry, int)>();
        if (d.Military.Casern) FinishTraining(b);
        else delivered = Production.Finish(ProductionOf(b));
        World.Emit(new ProductionChanged(b.Id, b.ProductionEnabled, b.Production.CycleRunning));
        if (delivered.Count > 0)
        {
            World.Emit(new BuildingStockChanged(b.Id));
            World.Emit(new ProductsDelivered(b.Id, delivered));
        }
        return delivered;
    }

    /// <summary>
    /// <c>FieldConnection::ConsumeFieldResource</c> S 0055c860 → <c>MapModifier::ConsumeAnyResourceAtCell</c> S 00674e70 on the
    /// linked cell (<see cref="GroundResources.ConsumeAnyResourceAt"/>): true when the cell had a type and is not empty
    /// afterwards (1000 never runs out); a cell of amount <c>n</c> gives <c>min(n, 8) − 1</c> products.
    /// </summary>
    internal bool ConsumeFieldResource(Building b)
    {
        var map = World.System<MapSystem>();
        return map.InMap(b.FieldConnection) && map.ConsumeAnyResourceAt(b.FieldConnection);
    }

    /// <summary>
    /// <c>Production::SetEnabled</c> S 00565ff0 (command 0x2000a toggles): off, every ware request cleared and the whole input
    /// stock moved to the output stock (the worker carries it away); on, the recipe goods of both product slots moved back from
    /// the output to the input stock (<c>ReclaimSurplusInputs</c>), then <see cref="RequestAllInputs"/>.
    /// </summary>
    public void SetProductionEnabled(Building b, bool enabled)
    {
        b.Production.Enabled = enabled;
        if (!enabled)
        {
            b.Requests.ClearAll();
            b.InputStock.MoveAllTo(b.OutputStock);
        }
        else
        {
            var production = b.Definition.Production;
            foreach (var slot in new[] { production.Product, production.SecondProduct })
                if (slot.Good?.Entry?.Definition is GoodDef product)
                    // slot 0's inputs are the type's recipe (its product's costs unless it names its own, ProductionSection.Inputs)
                    foreach (var entry in ReferenceEquals(slot, production.Product) ? production.Inputs() : product.Costs)
                        if (entry.Good?.Entry is { } good) b.OutputStock.TransferEntry(b.InputStock, good, b.OutputStock.GetCount(good));
            RequestAllInputs(b);
        }
        World.Emit(new ProductionChanged(b.Id, b.ProductionEnabled, b.Production.CycleRunning));
        World.Emit(new BuildingStockChanged(b.Id));
    }
}
