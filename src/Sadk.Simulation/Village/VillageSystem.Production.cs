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
/// 00565f80), the input requests and the switch, each through the cycle the building's type runs (CycleOf: the type's named
/// cycle, village.production or, for a barracks, village.training). The rules are the kernels' (ProductionRules, MineRules);
/// the base cycles bind them to the building, its owner, the map's resource cells and the statistics. The training hands all
/// of it to the soldier-training component (Military/Barracks/VillageSystem.Training.cs).
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// The owner's answers for the building's food as a mine (<see cref="MineOwner"/>): whether the owner's mines need food
    /// (<see cref="Player.MinesNeedFood"/>, <c>players.startLevel</c>; false for no player) and whether the mine must eat
    /// (<c>production.mustEat</c>, <see cref="IMustEatRule"/>, with the owner's sacrifice flag 7). The rule is asked only while
    /// a mod layers it and only for a mine; else the answer is the original's <see cref="CoreGameMustEat.Original"/>.
    /// </summary>
    public MineOwner MineOwnerOf(Building b)
    {
        bool needFood = PlayerTable.IsSlot(b.Owner) && World.System<PlayerTable>()[b.Owner].MinesNeedFood;
        int flag = Sacrifices?.MinerNeedNoFoodFlag(b.Owner) ?? 0;
        var d = b.Definition;
        bool mustEat = MustEatRule is { } rule && WorkOf(d).IsMine(d)
            ? rule.MustEat(new MustEatQuery(b, d, b.Owner, needFood, flag))
            : CoreGameMustEat.Original(needFood, flag);
        return new MineOwner(needFood, mustEat);
    }

    IMustEatRule? mustEatRule;
    bool mustEatResolved;

    /// <summary>
    /// The match's <c>production.mustEat</c> while a mod layers it (<see cref="IMustEatRule"/>), null with core.game's alone
    /// (the village computes the original's answer then).
    /// </summary>
    public IMustEatRule? MustEatRule
    {
        get
        {
            if (!mustEatResolved)
            {
                var slot = World.Rules.Slot<IMustEatRule>();
                mustEatRule = slot.IsBase ? null : slot.Top;
                mustEatResolved = true;
            }
            return mustEatRule;
        }
    }

    /// <summary>
    /// <c>Production::RequestAllInputs</c> S 00565a70 through the building's production cycle
    /// (<see cref="IProductionCycle.RequestInputs"/> of <see cref="CycleOf(Building)"/>; a barracks' resynchronises its
    /// training's requests, <see cref="RequestTrainingInputs"/>).
    /// </summary>
    public void RequestAllInputs(Building b) => CycleOf(b).RequestInputs(ProductionOf(b));

    IProductionCycle? production;
    readonly Dictionary<BuildingDef, IProductionCycle> cycles = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The match's <see cref="VillageNames.Production"/> (core.game's <see cref="ProductionCycle"/>, the original's; a mod's
    /// over it): the cycle of every type that names none and trains no soldiers, and the one the training asks for its
    /// duration and its input rebalance. A building's own cycle is <see cref="CycleOf(Building)"/>.
    /// </summary>
    public IProductionCycle Production => production ??= NamedCycle(VillageNames.Production, null);

    /// <summary>
    /// The production cycle the building's type runs (<see cref="CycleOf(BuildingDef)"/>).
    /// </summary>
    public IProductionCycle CycleOf(Building b) => CycleOf(b.Definition);

    /// <summary>
    /// The production cycle a building type runs in the world's mod set, resolved once per type: the piece its
    /// <see cref="ProductionSection.Cycle"/> names, else <see cref="VillageNames.Training"/> for a type that trains soldiers
    /// (<see cref="MilitarySection.Casern"/>: the casern branches of the original's production calls) and
    /// <see cref="VillageNames.Production"/> for every other. A name no mod registers is an
    /// <c>InvalidOperationException</c> naming the type (a mod set checks its types when it loads,
    /// <see cref="SlotUses.Check"/>).
    /// </summary>
    public IProductionCycle CycleOf(BuildingDef type)
    {
        if (cycles.TryGetValue(type, out var cycle)) return cycle;
        cycle = NamedCycle(CycleNameOf(type), type);
        cycles[type] = cycle;
        return cycle;
    }

    /// <summary>
    /// The name of the production cycle a building type runs: its <see cref="ProductionSection.Cycle"/>, else the base game's
    /// choice (<see cref="VillageNames.Training"/> for a <see cref="MilitarySection.Casern"/>, else
    /// <see cref="VillageNames.Production"/>).
    /// </summary>
    public static string CycleNameOf(BuildingDef type) =>
        type.Production.Cycle.Use is { Length: > 0 } use ? use : type.Military.Casern ? VillageNames.Training : VillageNames.Production;

    IProductionCycle NamedCycle(string name, BuildingDef? type) =>
        World.Named.TryGet<IProductionCycle>(VillageNames.ProductionRegistry, name, out var cycle) ? cycle
            : throw new InvalidOperationException(type is null
                ? $"the village asks for {name}, which no mod of the set registers"
                : $"the building {type.Name} runs the production cycle {name}, which no mod of the set registers");

    /// <summary>
    /// The question the village asks the production cycle about the building: the building and its type's recipe
    /// (<see cref="ProductionRules.RecipeOf"/>).
    /// </summary>
    public ProductionContext ProductionOf(Building b) => new(this, b, ProductionRules.RecipeOf(b.Definition));

    /// <summary>
    /// <c>Production::CanStartProduction</c> S 00565bd0, asked by the worker, through the building's production cycle
    /// (<see cref="IProductionCycle.CanStart"/> of <see cref="CycleOf(Building)"/>; core.game's <see cref="ProductionCycle.CanStart"/>):
    /// production on and a worker; an animal breeder below the animal cap of its block; a mine with a linked resource cell and,
    /// when it must eat, enough food; any other building with its recipe in the input stock. A barracks: the soldier training
    /// (<see cref="TrainingCycle.CanStart"/>, <see cref="CanStartTraining"/>).
    /// </summary>
    public bool CanStartProduction(Building b) => CycleOf(b).CanStart(ProductionOf(b));

    internal int AnimalsInBlock(Building b) => ResourceSys?.AnimalsInBlock(b.Cell) ?? 0;

    // the breeding test's fallback (ResourceSystem.BreedingAllowedAt): the animals of the type the building breeds (its
    // producedSettler when that is an animal) with their home in its anchor's block; 0 when it breeds none
    internal int BredInBlock(Building b) =>
        ResourceSys is { } r && b.Definition.Production.ProducedSettler?.Entry is { Definition: AnimalDef } bred
            ? r.AnimalsInBlock(b.Cell, bred) : 0;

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
    /// <c>Production::StartProductionCycle</c> S 005657c0 through the building's production cycle
    /// (<see cref="IProductionCycle.Start"/> of <see cref="CycleOf(Building)"/>): the cycle runs; the recipe leaves the input
    /// stock and is requested again at once (an either-group input: one alternative per unit, in the owner tribe's goods order).
    /// A barracks starts the training's next slot instead (<see cref="StartTraining"/>).
    /// </summary>
    public void StartProductionCycle(Building b)
    {
        CycleOf(b).Start(ProductionOf(b));
        World.Emit(new ProductionChanged(b.Id, b.ProductionEnabled, b.Production.CycleRunning));
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>Production::GetProductionDuration</c> S 00565ed0 through the building's production cycle
    /// (<see cref="IProductionCycle.Duration"/> of <see cref="CycleOf(Building)"/>; the training asks the production's):
    /// <c>productionTime</c>, for modes 6 and 10 (the work behaviour's <see cref="Work.IWorkBehaviour.ScalesWithProductionSpeed"/>)
    /// times the owner's production-speed factor (<see cref="IVillageSacrifices.ProductionSpeedFactor"/>, 1.0 without
    /// sacrifices).
    /// </summary>
    public float ProductionDuration(Building b) => CycleOf(b).Duration(ProductionOf(b));

    IProductAmountRule? productAmount;

    /// <summary>
    /// The match's rule <c>production.productAmount</c> (<see cref="IProductAmountRule"/>, docs/remake/mods.md §14), taken from
    /// the world's rule set once: how many units a product slot yields (core.game's: a farm's product and corn doubled while the
    /// blessing of the fields runs, <see cref="Rules.CoreGameProductAmount"/>).
    /// </summary>
    public IProductAmountRule ProductAmount => productAmount ??= World.Rules.Get<IProductAmountRule>();

    /// <summary>
    /// <c>Production::OnProductionFinished</c> S 00565f80 through the building's production cycle
    /// (<see cref="IProductionCycle.Finish"/> of <see cref="CycleOf(Building)"/>), announced (<see cref="ProductionChanged"/>,
    /// and <see cref="ProductsDelivered"/> when it delivered): a mine first takes one unit of its linked cell
    /// (<see cref="ConsumeFieldResource"/>) and, when that fails, drops the link and delivers nothing; otherwise
    /// <c>DeliverProducts</c> S 00565990: the production event of the productivity statistic, then the products (slot 0 and 1,
    /// each its amount as the rule <c>production.productAmount</c> gives it, <see cref="ProductAmount"/>) into the
    /// output stock, each counted in the owner's good statistics (<see cref="StatisticsSystem.AddGoodAmount"/>). Then the cycle
    /// ends. A barracks finishes the training instead (<see cref="FinishTraining"/>) and delivers nothing through the answer.
    /// </summary>
    public IReadOnlyList<(RegistryEntry Good, int Amount)> OnProductionFinished(Building b)
    {
        var delivered = CycleOf(b).Finish(ProductionOf(b));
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
    public bool ConsumeFieldResource(Building b)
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
