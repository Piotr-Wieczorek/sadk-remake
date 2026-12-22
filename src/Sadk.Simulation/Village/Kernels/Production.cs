using Core.Game.Logic;
using Core.Game.Work;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The open ware requests of one building (<c>NTransport::NeedGoods</c>, <c>Depot+0x44</c>), as far as the production
/// rules use them. Transport implements it.
/// </summary>
[ModApi]
public interface IWareRequests
{
    /// <summary>
    /// <c>NeedGoods::AddRequest</c> S 0064eb80: one request for one unit.
    /// </summary>
    void AddRequest(RegistryEntry good);

    /// <summary>
    /// <c>NeedGoods::CountRequested</c> S 0064e210: the requests for the good, assigned to a package or not.
    /// </summary>
    int CountRequested(RegistryEntry good);
}

/// <summary>
/// The owner's two answers for a mine's food (village-buildings.md §3.8): whether its mines need food (<see cref="MinesNeedFood"/>,
/// <c>Player::IsStateNotDefault</c> S 005be330: <c>players.startLevel</c>'s answer) and whether the mine must eat
/// (<see cref="MustEat"/>, <c>production.mustEat</c>'s: the first answer and the owner's sacrifice flag 7,
/// <c>Effect_MinerNeedNoFood</c>, not 1). <see cref="VillageSystem.MineOwnerOf"/> asks both for a building.
/// </summary>
/// <param name="MinesNeedFood">the owner's mines need food: only then a mine files its food requests (S 00565a70)</param>
/// <param name="MustEat">the mine must eat: it starts a cycle only with its food in stock and takes it at the start
/// (S 00565bd0, S 005657c0)</param>
[ModApi(Since = "0.4")]
public readonly record struct MineOwner(bool MinesNeedFood, bool MustEat)
{
    /// <summary>
    /// The original's answers for an owner of the player kind (<c>Player+0x08</c>, 1 = computer), the match's
    /// start-resources level (<c>Player+0xec</c>) and the sacrifice flag 7: <see cref="MineRules.IsStateNotDefault"/> and
    /// <see cref="MineRules.MustEat"/>.
    /// </summary>
    public static MineOwner Original(int playerKind, int startResourcesLevel, int minerNeedNoFoodFlag) =>
        new(MineRules.IsStateNotDefault(playerKind, startResourcesLevel), MineRules.MustEat(playerKind, startResourcesLevel, minerNeedNoFoodFlag));
}

/// <summary>
/// The cycle state of a finished building's production component (<c>NVillage::Production</c>: <c>bEnabled</c> +0x08,
/// <c>bCycleRunning</c> +0x09) and the building's one-shot latch <c>initialInputsRequested</c> (<c>Building+0xe8</c>).
/// </summary>
public sealed class ProductionState
{
    /// <summary>
    /// Production switched on (+0x08; initially true; command 0x2000a toggles it).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// A cycle is running (+0x09): set by the start, cleared at the end.
    /// </summary>
    public bool CycleRunning { get; set; }

    /// <summary>
    /// The first-occupancy latch (<c>Building+0xe8</c>).
    /// </summary>
    public bool InitialInputsRequested { get; set; }

    /// <summary>
    /// Step 3 of <c>Building::Update</c> S 0055e2f0 for a finished building: once, when <c>workerLimit &gt; 0</c> and the
    /// building is occupied, the latch is set; the answer says whether <c>RequestAllInputs</c> runs now (production is
    /// enabled).
    /// </summary>
    public bool LatchFirstOccupancy(int workerLimit, bool occupied) => LatchFirstOccupancy(workerLimit, occupied, Enabled);

    /// <summary>
    /// <see cref="LatchFirstOccupancy(int, bool)"/> with the switch as the building answers it (<c>Production::IsEnabled</c>
    /// S 00565580: a barracks asks its soldier training).
    /// </summary>
    public bool LatchFirstOccupancy(int workerLimit, bool occupied, bool enabled)
    {
        if (InitialInputsRequested || workerLimit <= 0 || !occupied) return false;
        InitialInputsRequested = true;
        return enabled;
    }
}

/// <summary>
/// The production cycle of a finished building (village-buildings.md §3.7, §3.8) as functions of the building type, its
/// stocks and requests, and the owner. Barracks (<c>casern</c>) hand all of it to the soldier-training component; these
/// rules refuse them.
/// <para>
/// The recipe is not on the building: it is the cost list (<c>gp_addCost</c>) of the good in product slot 0. An input of
/// type <c>EitherGroup</c> is a set of alternatives, enumerated in the owner tribe's goods-list order
/// (<see cref="GroupMembers"/>).
/// </para>
/// </summary>
public static class ProductionRules
{
    /// <summary>
    /// The recipe: the cost list of the good in product slot 0, or the type's own (<see cref="ProductionSection.Recipe"/>, a
    /// mod's; <see cref="ProductionSection.Inputs"/>); empty without a product.
    /// </summary>
    [ModApi]
    public static IReadOnlyList<GoodAmount> RecipeOf(BuildingDef type) =>
        type.Production.Product.Good is null ? GoodLists.Empty : type.Production.Inputs();

    /// <summary>
    /// <c>PropertyGroupIter</c> (<c>Init</c> S 007767c0, <c>Next</c> S 00776690): the owner tribe's goods
    /// (<c>tp_addGood</c>) in script order that have a positive amount in the group good's own cost list. A member that is
    /// not in the tribe's list is never requested or consumed.
    /// </summary>
    [ModApi]
    public static IEnumerable<RegistryEntry> GroupMembers(RegistryEntry group, TribeDef tribe)
    {
        if (group.Definition is not GoodDef g) yield break;
        foreach (var r in tribe.Goods)
            if (r.Entry is { } member && g.Costs.Any(c => ReferenceEquals(GoodLists.GoodOf(c), member) && c.Amount > 0))
                yield return member;
    }

    static bool IsEitherGroup(RegistryEntry? good) => good?.Definition is GoodDef { Type: GoodType.EitherGroup };

    static void ThrowIfCasern(BuildingDef type)
    {
        if (type.Military.Casern)
            throw new InvalidOperationException($"{type} is a barracks: its cycle is the soldier-training component's");
    }

    /// <summary>
    /// <c>CanStartProduction</c> S 00565bd0, asked by the worker: production enabled and a worker; mode 10
    /// (<see cref="IWorkBehaviour.LimitsAnimalsInBlock"/>): no more than <paramref name="animalBreedingLimit"/> animals in the
    /// anchor's block (<c>animalsInBlock</c>, every animal counted by home cell; <c>0x13 &lt; count</c> in the original, the game
    /// configuration's <see cref="AnimalScheduleSection.BreedingBlockLimit"/>) or, when there are more, fewer than
    /// <paramref name="bredFallbackLimit"/> animals of the bred type there (<paramref name="bredInBlock"/>; [original-bug]
    /// S 00565bd0, core.game's fallback <see cref="AnimalScheduleSection.BreedingFallbackLimit"/>; 0: none, the original's test
    /// alone); a mine (<see cref="IWorkBehaviour.IsMine"/>): <see cref="MineRules.CanStart"/>;
    /// otherwise the recipe is empty or the input stock holds all of it (<c>Stock::HasAll</c>). <paramref name="work"/> is the
    /// type's work behaviour.
    /// </summary>
    public static bool CanStart(BuildingDef type, IWorkBehaviour work, ProductionState state, int workerCount, Stock input, MineOwner owner,
        bool resourceCellLinked, int animalsInBlock, int animalBreedingLimit, int bredInBlock = 0, int bredFallbackLimit = 0) =>
        CanStart(type, work, state, workerCount, input, owner, resourceCellLinked, animalsInBlock, animalBreedingLimit, RecipeOf(type),
            bredInBlock, bredFallbackLimit);

    /// <summary>
    /// <see cref="CanStart(BuildingDef, IWorkBehaviour, ProductionState, int, Stock, MineOwner, bool, int, int, int, int)"/> with the recipe
    /// given (<see cref="ProductionContext.Recipe"/>: a production cycle asks it with another recipe, the type's by default).
    /// </summary>
    public static bool CanStart(BuildingDef type, IWorkBehaviour work, ProductionState state, int workerCount, Stock input, MineOwner owner,
        bool resourceCellLinked, int animalsInBlock, int animalBreedingLimit, IReadOnlyList<GoodAmount> recipe,
        int bredInBlock = 0, int bredFallbackLimit = 0)
    {
        ThrowIfCasern(type);
        if (!state.Enabled || workerCount == 0) return false;
        if (work.LimitsAnimalsInBlock && animalsInBlock > animalBreedingLimit && bredInBlock >= bredFallbackLimit) return false;
        if (work.IsMine(type))
            return MineRules.CanStart(resourceCellLinked, input.TotalUnits, recipe.Count > 0 ? recipe[0].Amount : 0, owner.MustEat);
        return recipe.Count == 0 || input.HasAll(recipe);
    }

    /// <summary>
    /// <c>StartProductionCycle</c> S 005657c0: <c>CycleRunning = true</c>; then, when the recipe is not empty (and for a
    /// mine, <see cref="IWorkBehaviour.IsMine"/> of <paramref name="work"/>, only when it must eat):
    /// <list type="bullet">
    /// <item>first input not an <c>EitherGroup</c>: the whole recipe leaves the input stock (<c>RemoveList</c>, its
    /// failure ignored) and one request per unit of every entry is filed at once (<c>AddRequests</c> S 0064ea00);</item>
    /// <item>first input an <c>EitherGroup</c>: for each of its <c>amount</c> units the first alternative in group order
    /// (<see cref="GroupMembers"/>) that the input stock holds is taken and requested again; further entries are neither
    /// consumed nor requested.</item>
    /// </list>
    /// </summary>
    public static void Start(BuildingDef type, IWorkBehaviour work, ProductionState state, Stock input, IWareRequests requests,
        TribeDef ownerTribe, MineOwner owner) => Start(type, work, state, input, requests, ownerTribe, owner, RecipeOf(type));

    /// <summary>
    /// <see cref="Start(BuildingDef, IWorkBehaviour, ProductionState, Stock, IWareRequests, TribeDef, MineOwner)"/> with the
    /// recipe given (<see cref="ProductionContext.Recipe"/>).
    /// </summary>
    public static void Start(BuildingDef type, IWorkBehaviour work, ProductionState state, Stock input, IWareRequests requests,
        TribeDef ownerTribe, MineOwner owner, IReadOnlyList<GoodAmount> recipe)
    {
        ThrowIfCasern(type);
        state.CycleRunning = true;
        if (work.IsMine(type) && !owner.MustEat) return;
        if (recipe.Count == 0) return;
        var firstGood = GoodLists.GoodOf(recipe[0]);
        if (!IsEitherGroup(firstGood))
        {
            input.RemoveList(recipe);
            foreach (var entry in recipe)
                if (GoodLists.GoodOf(entry) is { } good)
                    for (int i = 0; i < entry.Amount; i++) requests.AddRequest(good);
            return;
        }
        for (int unit = 0; unit < recipe[0].Amount; unit++)
            foreach (var alternative in GroupMembers(firstGood!, ownerTribe))
                if (input.HasGood(alternative))
                {
                    input.RemoveOne(alternative);
                    requests.AddRequest(alternative);
                    break;
                }
    }

    /// <summary>
    /// <c>GetProductionDuration</c> S 00565ed0: <c>productionTime</c>, for working modes 6 and 10
    /// (<see cref="IWorkBehaviour.ScalesWithProductionSpeed"/> of the type's <paramref name="work"/>) multiplied in float32 by
    /// the owner's production-speed factor (sacrifice modifier <c>effective[4]</c>, 1.0 by default; S 00663390).
    /// </summary>
    public static float Duration(BuildingDef type, IWorkBehaviour work, float productionSpeedFactor) =>
        work.ScalesWithProductionSpeed ? type.Production.ProductionTime * productionSpeedFactor : type.Production.ProductionTime;

    /// <summary>
    /// <c>SacrificePlayerTableRef::GetEntryWithModifiers</c> S 00661c50: the <c>{good, amount}</c> of product slot
    /// <paramref name="slot"/> (0 or 1, <c>BuildingProperty::GetGoods</c> S 00552f30) of a building of <paramref name="type"/>
    /// owned by <paramref name="player"/>, the amount as the match's rule <c>production.productAmount</c> gives it
    /// (<see cref="IProductAmountRule"/>; core.game's: a farm's product and corn doubled while the blessing of the fields runs,
    /// <see cref="Rules.CoreGameProductAmount"/>)
    /// with the owner's sacrifice flag 12 (<paramref name="doublingFlag"/>). Null for an empty slot.
    /// </summary>
    public static (RegistryEntry Good, int Amount)? ProductOutput(BuildingDef type, int slot, int player, int doublingFlag,
        IProductAmountRule rule)
    {
        var goods = slot == 0 ? type.Production.Product : type.Production.SecondProduct;
        if (GoodLists.GoodOf(goods) is not { } good) return null;
        return (good, rule.Amount(new ProductAmountQuery(type, slot, good, goods.Amount, player, doublingFlag)));
    }

    /// <summary>
    /// <c>DeliverProducts</c> S 00565990 without the statistics calls: for product slots 0 and 1 that are set,
    /// <see cref="ProductOutput"/> is added to the <b>output</b> stock. The caller registers the production event first
    /// (<see cref="ProductivityTable.RegisterEvent"/>) and adds each delivered amount to the player's good statistics.
    /// Returns what was added, in slot order.
    /// </summary>
    public static IReadOnlyList<(RegistryEntry Good, int Amount)> DeliverProducts(BuildingDef type, Stock output, int player, int doublingFlag,
        IProductAmountRule rule)
    {
        var delivered = new List<(RegistryEntry, int)>(2);
        for (int slot = 0; slot < 2; slot++)
            if (ProductOutput(type, slot, player, doublingFlag, rule) is { } p)
            {
                output.AddEntry(p.Good, p.Amount);
                delivered.Add(p);
            }
        return delivered;
    }

    /// <summary>
    /// The end of a cycle of a building that is neither barracks nor mine (<c>OnProductionFinished</c> S 00565f80):
    /// <see cref="DeliverProducts"/>, then <c>CycleRunning = false</c>. A mine first consumes one unit of its linked cell
    /// (<see cref="MineRules.ConsumeAnyResourceAtCell"/>) and delivers only when that answers true (otherwise the caller
    /// drops the link); pass <c>deliver = false</c> then.
    /// </summary>
    public static IReadOnlyList<(RegistryEntry Good, int Amount)> Finish(BuildingDef type, ProductionState state, Stock output, int player,
        int doublingFlag, IProductAmountRule rule, bool deliver = true)
    {
        ThrowIfCasern(type);
        var delivered = deliver ? DeliverProducts(type, output, player, doublingFlag, rule) : Array.Empty<(RegistryEntry, int)>();
        state.CycleRunning = false;
        return delivered;
    }

    /// <summary>
    /// <c>GetHpScaledStockLimit</c> S 0055c200: <c>stockLimit</c> for a type without hit points (<c>health &lt;= 0</c>);
    /// otherwise <c>max(1, trunc(hitpoints / health × stockLimit))</c> in float32 (<c>Hitpoints::GetRatio</c> S 0055b850).
    /// </summary>
    [ModApi]
    public static int HpScaledStockLimit(BuildingDef type, int hitpoints)
    {
        int limit = type.Production.StockLimit;
        if (type.Health <= 0) return limit;
        float ratio = (float)hitpoints / type.Health;
        int scaled = (int)(ratio * limit);
        return scaled > 1 ? scaled : 1;
    }

    /// <summary>
    /// <c>RequestMissingInput</c> S 005654f0: <c>missing = target - inputStock[good] - requested[good]</c> single-unit
    /// requests. Returns the requests filed.
    /// </summary>
    [ModApi]
    public static int RequestMissingInput(RegistryEntry good, int target, Stock input, IWareRequests requests)
    {
        int missing = target - input.GetCount(good) - requests.CountRequested(good);
        for (int i = 0; i < missing; i++) requests.AddRequest(good);
        return Math.Max(0, missing);
    }

    /// <summary>
    /// <c>RequestAllInputs</c> S 00565a70: nothing without a product in slot 0, for a mine (<see cref="IWorkBehaviour.IsMine"/>
    /// of the type's <paramref name="work"/>) whose owner fails
    /// <see cref="MineOwner.MinesNeedFood"/> (<c>players.startLevel</c>; the original's <see cref="MineRules.IsStateNotDefault"/>), with <c>ignoreGoodCosts</c> or an empty recipe. First input an
    /// <c>EitherGroup</c>: every alternative up to the unscaled <c>stockLimit</c>, further entries not looked at. Otherwise
    /// every recipe entry up to <see cref="HpScaledStockLimit"/>.
    /// </summary>
    public static void RequestAllInputs(BuildingDef type, IWorkBehaviour work, Stock input, IWareRequests requests, TribeDef ownerTribe,
        MineOwner owner, int hitpoints) => RequestAllInputs(type, work, input, requests, ownerTribe, owner, hitpoints, RecipeOf(type));

    /// <summary>
    /// <see cref="RequestAllInputs(BuildingDef, IWorkBehaviour, Stock, IWareRequests, TribeDef, MineOwner, int)"/> with the
    /// recipe given (<see cref="ProductionContext.Recipe"/>).
    /// </summary>
    public static void RequestAllInputs(BuildingDef type, IWorkBehaviour work, Stock input, IWareRequests requests, TribeDef ownerTribe,
        MineOwner owner, int hitpoints, IReadOnlyList<GoodAmount> recipe)
    {
        if (work.IsMine(type) && !owner.MinesNeedFood) return;
        if (type.Production.Product.Good is null) return;
        ThrowIfCasern(type);
        if (type.Production.IgnoreGoodCosts) return;
        if (recipe.Count == 0) return;
        var first = GoodLists.GoodOf(recipe[0]);
        if (IsEitherGroup(first))
        {
            foreach (var alternative in GroupMembers(first!, ownerTribe))
                RequestMissingInput(alternative, type.Production.StockLimit, input, requests);
            return;
        }
        foreach (var entry in recipe)
            if (GoodLists.GoodOf(entry) is { } good)
                RequestMissingInput(good, HpScaledStockLimit(type, hitpoints), input, requests);
    }
}
