using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The open ware requests of one building (<c>NTransport::NeedGoods</c>, <c>Depot+0x44</c>), as far as the production
/// rules use them. Transport implements it.
/// </summary>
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
/// What the mine food rule asks of the owner (village-buildings.md §3.8): the player kind (<c>Player+0x08</c>), the
/// match's start-resources level (<c>Player+0xec</c>) and the sacrifice modifier flag 7 (<c>Effect_MinerNeedNoFood</c>).
/// </summary>
public readonly record struct MineOwner(int PlayerKind, int StartResourcesLevel, int MinerNeedNoFoodFlag)
{
    /// <summary>
    /// <see cref="MineRules.MustEat"/> of this owner.
    /// </summary>
    public bool MustEat => MineRules.MustEat(PlayerKind, StartResourcesLevel, MinerNeedNoFoodFlag);

    /// <summary>
    /// <see cref="MineRules.IsStateNotDefault"/> of this owner.
    /// </summary>
    public bool IsStateNotDefault => MineRules.IsStateNotDefault(PlayerKind, StartResourcesLevel);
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
    /// The animals of the 16 × 16-cell block above which an animal-breeding building (mode 10) cannot start
    /// (<c>0x13 &lt; count</c>, S 00565bd0).
    /// </summary>
    public static int AnimalBreedingLimit => 19;

    /// <summary>
    /// The recipe: the cost list of the good in product slot 0; empty without a product.
    /// </summary>
    public static IReadOnlyList<GoodAmount> RecipeOf(BuildingDef type) =>
        type.Production.Product.Good?.Entry?.Definition is GoodDef product ? product.Costs : GoodLists.Empty;

    /// <summary>
    /// A mine: <c>size == 8 &amp;&amp; workingMode == 6</c>.
    /// </summary>
    public static bool IsMine(BuildingDef type) =>
        type.Size == MineRules.MineSize && type.Production.WorkingMode == BuildingWorkingMode.Producing;

    /// <summary>
    /// <c>PropertyGroupIter</c> (<c>Init</c> S 007767c0, <c>Next</c> S 00776690): the owner tribe's goods
    /// (<c>tp_addGood</c>) in script order that have a positive amount in the group good's own cost list. A member that is
    /// not in the tribe's list is never requested or consumed.
    /// </summary>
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
    /// <c>CanStartProduction</c> S 00565bd0, asked by the worker: production enabled and a worker; mode 10: no more than
    /// 19 animals in the anchor's block (<c>animalsInBlock</c>, counted by home cell); a mine: <see cref="MineRules.CanStart"/>;
    /// otherwise the recipe is empty or the input stock holds all of it (<c>Stock::HasAll</c>).
    /// </summary>
    public static bool CanStart(BuildingDef type, ProductionState state, int workerCount, Stock input, MineOwner owner,
        bool resourceCellLinked, int animalsInBlock)
    {
        ThrowIfCasern(type);
        if (!state.Enabled || workerCount == 0) return false;
        if (type.Production.WorkingMode == BuildingWorkingMode.AnimalBreeding && animalsInBlock > AnimalBreedingLimit) return false;
        var recipe = RecipeOf(type);
        if (IsMine(type))
            return MineRules.CanStart(resourceCellLinked, input.TotalUnits, recipe.Count > 0 ? recipe[0].Amount : 0, owner.MustEat);
        return recipe.Count == 0 || input.HasAll(recipe);
    }

    /// <summary>
    /// <c>StartProductionCycle</c> S 005657c0: <c>CycleRunning = true</c>; then, when the recipe is not empty (and for a
    /// mine only when it must eat):
    /// <list type="bullet">
    /// <item>first input not an <c>EitherGroup</c>: the whole recipe leaves the input stock (<c>RemoveList</c>, its
    /// failure ignored) and one request per unit of every entry is filed at once (<c>AddRequests</c> S 0064ea00);</item>
    /// <item>first input an <c>EitherGroup</c>: for each of its <c>amount</c> units the first alternative in group order
    /// (<see cref="GroupMembers"/>) that the input stock holds is taken and requested again; further entries are neither
    /// consumed nor requested.</item>
    /// </list>
    /// </summary>
    public static void Start(BuildingDef type, ProductionState state, Stock input, IWareRequests requests, TribeDef ownerTribe, MineOwner owner)
    {
        ThrowIfCasern(type);
        state.CycleRunning = true;
        var recipe = RecipeOf(type);
        if (IsMine(type) && !owner.MustEat) return;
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
    /// <c>GetProductionDuration</c> S 00565ed0: <c>productionTime</c>, for working modes 6 and 10 multiplied in float32
    /// by the owner's production-speed factor (sacrifice modifier <c>effective[4]</c>, 1.0 by default; S 00663390).
    /// </summary>
    public static float Duration(BuildingDef type, float productionSpeedFactor)
    {
        var mode = type.Production.WorkingMode;
        return mode is BuildingWorkingMode.Producing or BuildingWorkingMode.AnimalBreeding
            ? type.Production.ProductionTime * productionSpeedFactor
            : type.Production.ProductionTime;
    }

    /// <summary>
    /// <c>GetEntryWithModifiers</c> S 00661c50 / S 00663450: the <c>{good, amount}</c> of a product slot, the amount doubled when
    /// <c>doubles</c> answers true for the good (the owner's sacrifice modifiers, <see cref="SacrificeModifiers.DoublesProduct"/>;
    /// in the original: flag 12 above 0 and the literal <c>corn</c>). Null for an empty slot; a null <c>doubles</c> doubles nothing.
    /// </summary>
    public static (RegistryEntry Good, int Amount)? ProductOutput(GoodAmount slot, Func<RegistryEntry, bool>? doubles)
    {
        if (GoodLists.GoodOf(slot) is not { } good) return null;
        bool doubled = doubles?.Invoke(good) == true;
        return (good, doubled ? slot.Amount * 2 : slot.Amount);
    }

    /// <summary>
    /// The original's doubling test alone (S 00663450): flag 12 (<c>Effect_CornDoubleProduction</c>) above 0 and the good carries
    /// <see cref="GoodRulesDef.DoubledByCornSacrifice"/>. For a reader that has only the flag; the simulation asks the modifier
    /// table (<see cref="SacrificeModifiers.DoublesProduct"/>), which also knows a sacrifice's own goods (<see cref="DoubledGoodsDef"/>).
    /// </summary>
    public static Func<RegistryEntry, bool> OriginalDoubling(int cornDoublingFlag) =>
        good => cornDoublingFlag > 0 && GoodRulesDef.Of(good)?.DoubledByCornSacrifice == true;

    /// <summary>
    /// <c>DeliverProducts</c> S 00565990 without the statistics calls: for product slots 0 and 1 that are set,
    /// <see cref="ProductOutput"/> is added to the <b>output</b> stock. The caller registers the production event first
    /// (<see cref="ProductivityTable.RegisterEvent"/>) and adds each delivered amount to the player's good statistics.
    /// Returns what was added, in slot order.
    /// </summary>
    public static IReadOnlyList<(RegistryEntry Good, int Amount)> DeliverProducts(BuildingDef type, Stock output, Func<RegistryEntry, bool>? doubles)
    {
        var delivered = new List<(RegistryEntry, int)>(2);
        foreach (var slot in new[] { type.Production.Product, type.Production.SecondProduct })
            if (ProductOutput(slot, doubles) is { } p)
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
    public static IReadOnlyList<(RegistryEntry Good, int Amount)> Finish(BuildingDef type, ProductionState state, Stock output,
        Func<RegistryEntry, bool>? doubles, bool deliver = true)
    {
        ThrowIfCasern(type);
        var delivered = deliver ? DeliverProducts(type, output, doubles) : Array.Empty<(RegistryEntry, int)>();
        state.CycleRunning = false;
        return delivered;
    }

    /// <summary>
    /// <c>GetHpScaledStockLimit</c> S 0055c200: <c>stockLimit</c> for a type without hit points (<c>health &lt;= 0</c>);
    /// otherwise <c>max(1, trunc(hitpoints / health × stockLimit))</c> in float32 (<c>Hitpoints::GetRatio</c> S 0055b850).
    /// </summary>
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
    public static int RequestMissingInput(RegistryEntry good, int target, Stock input, IWareRequests requests)
    {
        int missing = target - input.GetCount(good) - requests.CountRequested(good);
        for (int i = 0; i < missing; i++) requests.AddRequest(good);
        return Math.Max(0, missing);
    }

    /// <summary>
    /// <c>RequestAllInputs</c> S 00565a70: nothing without a product in slot 0, for a mine whose owner fails
    /// <see cref="MineRules.IsStateNotDefault"/>, with <c>ignoreGoodCosts</c> or an empty recipe. First input an
    /// <c>EitherGroup</c>: every alternative up to the unscaled <c>stockLimit</c>, further entries not looked at. Otherwise
    /// every recipe entry up to <see cref="HpScaledStockLimit"/>.
    /// </summary>
    public static void RequestAllInputs(BuildingDef type, Stock input, IWareRequests requests, TribeDef ownerTribe, MineOwner owner, int hitpoints)
    {
        if (IsMine(type) && !owner.IsStateNotDefault) return;
        if (type.Production.Product.Good is null) return;
        ThrowIfCasern(type);
        if (type.Production.IgnoreGoodCosts) return;
        var recipe = RecipeOf(type);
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
