using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// <c>BuildingProperty</c> (0xf8, ctor S 00553cf0; properties-data.md §2.5), <c>bp_*</c>. Field use is specified in
/// village-buildings.md §2.1 and §6; the defaults are the ctor's.
/// </summary>
[ModApi]
public class BuildingDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int size = 1, health;
    bool spawn, depot, gfxBreeding;
    Ref<RemainsDef>? remains;

    /// <summary>
    /// <c>bp_setName</c>: <c>"Castle"</c>, <c>"Bakery"</c>; not unique across tribes.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>bp_setGfxName</c>: the graphics definition (<c>buildings.xml</c>).
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>bp_setSize</c>: bit mask of the plot classes the type fits (§3.6; <c>SizeSmall</c> 7, <c>SizeMedium</c> 6, <c>SizeLarge</c> 4,
    /// <c>SizeMine</c> 8, <c>SizeShip</c> 16, plus <c>SizeMilitary</c> 64); default 1.
    /// </summary>
    public int Size { get => size; set => Set(ref size, value); }

    /// <summary>
    /// <c>bp_setSpawn(b, 0/1)</c>: settlers are created here (castle, storehouses, barracks).
    /// </summary>
    public bool Spawn { get => spawn; set => Set(ref spawn, value); }

    /// <summary>
    /// <c>bp_setDepot(b, 0/1)</c>: stores wares and settlers.
    /// </summary>
    public bool Depot { get => depot; set => Set(ref depot, value); }

    /// <summary>
    /// <c>bp_setHealth</c>: hit points against catapults and attacks.
    /// </summary>
    public int Health { get => health; set => Set(ref health, value); }

    /// <summary>
    /// <c>bp_setRemains</c>: the ruin left when destroyed.
    /// </summary>
    public Ref<RemainsDef>? Remains { get => remains; set => Set(ref remains, value); }

    /// <summary>
    /// <c>bp_setGfxBreeding</c> (<c>BuildingProperty+0xf3</c>, ctor default false): [known] presentation only; its one reader
    /// picks the render class <c>S2CG::FarmBuilding</c> (<c>S2CG::BuildingRenderer::AddBuilding</c> S 006a2bf0, test at 006a2ea6;
    /// <c>FarmBuilding::ctor</c> S 006d59e0), which shows the gfx definition's <c>&lt;Production&gt;</c> models: numModels skinned
    /// instances on the bone links, the idle animation at a random time offset (the shipped data puts the animals there).
    /// Working mode 9 (sacrifice) and the catapult flag are tested before it.
    /// </summary>
    [Presentation]
    public bool GfxBreeding { get => gfxBreeding; set => Set(ref gfxBreeding, value); }

    public ProductionSection Production { get; } = new();

    public ConstructionSection Construction { get; } = new();

    public MilitarySection Military { get; } = new();

    public BuildingAiSection Ai { get; } = new();

    /// <summary>
    /// The remake's placement rules (mods.md §14.1), none for the original's types: left out of the canonical form while
    /// empty, so the base records' checksum is the original data's.
    /// </summary>
    [OmitWhenEmpty]
    public PlacementSection Placement { get; } = new();

    /// <summary>
    /// The produced settler is a good for working mode 4 and an animal for mode 10 (properties-data.md §9); the soldier limit
    /// is 0 or more (the garrison's threat is spread over its places, <c>AI::MilitaryMap</c> S 00586790; 0 is a building
    /// without places).
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (Military.SoldierLimit < 0) ctx.Error($"Military.SoldierLimit (bp_setSoldierLimit) is {Military.SoldierLimit}: it must be 0 or more");
        if (Production.ProducedSettler is { IsResolved: true } s)
        {
            if (Production.WorkingMode == BuildingWorkingMode.AnimalBreeding && s.Definition is not AnimalDef)
                ctx.Error($"working mode AnimalBreeding produces {s.Entry}, which is not an animal");
            if (Production.WorkingMode == BuildingWorkingMode.SettlerBreeding && s.Definition is not GoodDef)
                ctx.Error($"working mode SettlerBreeding produces {s.Entry}, which is not a good");
        }
    }
}

/// <summary>
/// What the building's worker does (properties-data.md §2.5; village-buildings.md §3.7).
/// </summary>
[ModApi]
public class ProductionSection : DefSection
{
    GoodAmount product = new(null, 0), secondProduct = new(null, 0);
    BuildingWorkingMode workingMode = BuildingWorkingMode.Producing;
    SlotUse behaviour = new(), cycle = new();
    int workingRadius = 4, workerLimit = 1, stockLimit = -1, restTime;
    Ref<GoodDef>? worker;
    float productionTime, arrangementValue = -1.0f;
    Ref<DepositDef>? plantingDeposit;
    Ref? producedSettler;
    bool ignoreGoodCosts, productivity = true, arrangementLocked;

    /// <summary>
    /// <c>bp_setGoods(b, good, n)</c>: product slot 0 and the units per cycle; its good's <c>Costs</c> is the building's recipe.
    /// Default <c>{-1, 0}</c> (S 00552c00).
    /// </summary>
    public GoodAmount Product { get => product; set => Set(ref product, value); }

    /// <summary>
    /// <c>bp_setSecondGoods(b, good, n)</c>: product slot 1 (only <c>goatBreeder</c>: goat 1 + milk 1).
    /// </summary>
    public GoodAmount SecondProduct { get => secondProduct; set => Set(ref secondProduct, value); }

    /// <summary>
    /// <c>bp_setWorkingMode</c>; default <c>Producing</c> (6).
    /// </summary>
    public BuildingWorkingMode WorkingMode { get => workingMode; set => Set(ref workingMode, value); }

    /// <summary>
    /// The work behaviour the worker runs, by its registered name and with the parameters and children it reads
    /// (docs/remake/mods.md §14.1; core.game's <c>IWorkBehaviour</c>): <c>&lt;Behaviour use="mymod.saltWork" workTicks="3500"/&gt;</c>,
    /// or core.game's step list <c>&lt;Behaviour use="work.steps"&gt;&lt;Find shore="radius"/&gt;…&lt;/Behaviour&gt;</c>. An
    /// empty use: the base behaviour of <see cref="WorkingMode"/> (core.game's data stage writes its name here, <c>WorkBehaviourNames.WriteBaseNames</c>). Not in the
    /// original's data: left out of the registry checksum while empty.
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf(SlotRegistries.WorkBehaviour, What = "work behaviour", Problem = "work behaviour {name}: {problem}")]
    public SlotUse Behaviour { get => behaviour; set => Set(ref behaviour, value); }

    /// <summary>
    /// The production cycle the building runs, by its registered name (core.game's <c>IProductionCycle</c>, registry
    /// <see cref="SlotRegistries.ProductionCycle"/>): whether its worker can start a cycle, what the start takes, how long it
    /// runs and what its end delivers (<c>&lt;Cycle use="mymod.brewery"/&gt;</c>). An empty use (the original's data) runs
    /// the base game's choice: the soldier training (<c>village.training</c>) for a type that trains soldiers
    /// (<see cref="MilitarySection.Casern"/>), the production (<c>village.production</c>) for every other. A remake field: left
    /// out of the registry checksum while empty.
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf(SlotRegistries.ProductionCycle, What = "production cycle")]
    public SlotUse Cycle { get => cycle; set => Set(ref cycle, value); }

    /// <summary>
    /// The building's own recipe, in place of its product's costs (<c>&lt;Recipe&gt;&lt;Item Good="water" Amount="1"/&gt;&lt;/Recipe&gt;</c>):
    /// the goods its input stock asks the carriers for and its panel shows. The original has none (every building's recipe is
    /// its product's <c>gp_addCost</c> list): empty, and then left out of the registry checksum. Read it through
    /// <see cref="Inputs"/>.
    /// </summary>
    [OmitWhenEmpty]
    public GoodAmountList Recipe { get; } = new();

    /// <summary>
    /// The recipe the building works by: <see cref="Recipe"/> when it lists goods, else the costs of the good in product slot 0
    /// (the original's rule); empty without a product.
    /// </summary>
    public IReadOnlyList<GoodAmount> Inputs() =>
        Recipe.Count > 0 ? Recipe : Product.Good?.Entry?.Definition is GoodDef product ? product.Costs : Array.Empty<GoodAmount>();

    /// <summary>
    /// <c>bp_setWorkingRadius</c>: the worker's search radius in cells (the binding truncates a float); default 4.
    /// </summary>
    public int WorkingRadius { get => workingRadius; set => Set(ref workingRadius, value); }

    /// <summary>
    /// <c>bp_setWorker</c>: the profession employed.
    /// </summary>
    public Ref<GoodDef>? Worker { get => worker; set => Set(ref worker, value); }

    /// <summary>
    /// <c>bp_setWorkerLimit</c>: workers employed; default 1.
    /// </summary>
    public int WorkerLimit { get => workerLimit; set => Set(ref workerLimit, value); }

    /// <summary>
    /// <c>bp_setStockLimit</c>: units per input / output good kept; default -1.
    /// </summary>
    public int StockLimit { get => stockLimit; set => Set(ref stockLimit, value); }

    /// <summary>
    /// <c>bp_setProductionTime</c>: work ticks per cycle (single precision).
    /// </summary>
    public float ProductionTime { get => productionTime; set => Set(ref productionTime, value); }

    /// <summary>
    /// <c>bp_setRestTime</c>: base of the pause between cycles, ticks.
    /// </summary>
    public int RestTime { get => restTime; set => Set(ref restTime, value); }

    /// <summary>
    /// <c>bp_setPlantingDeposit</c>: what a forester or farmer plants.
    /// </summary>
    public Ref<DepositDef>? PlantingDeposit { get => plantingDeposit; set => Set(ref plantingDeposit, value); }

    /// <summary>
    /// <c>bp_setProducedSettler</c>: a good (mode 4) or an animal (mode 10); a tagged reference.
    /// </summary>
    public Ref? ProducedSettler { get => producedSettler; set => Set(ref producedSettler, value); }

    /// <summary>
    /// <c>bp_setIgnoreGoodCosts</c>: the product's recipe is not requested as input.
    /// </summary>
    public bool IgnoreGoodCosts { get => ignoreGoodCosts; set => Set(ref ignoreGoodCosts, value); }

    /// <summary>
    /// <c>productivity</c>: cleared by <c>bp_setNoProductivity(b)</c>; no productivity statistic when false.
    /// </summary>
    public bool Productivity { get => productivity; set => Set(ref productivity, value); }

    /// <summary>
    /// <c>bp_setArrangementValue</c>: default goods-distribution weight; -1 = not in the distribution.
    /// </summary>
    public float ArrangementValue { get => arrangementValue; set => Set(ref arrangementValue, value); }

    /// <summary>
    /// <c>bp_setArrangementLocked</c> (<c>BuildingProperty+0xf2</c>, ctor default false): [known] UI only. A locked building type
    /// gets no row (icon and slider) in the goods-distribution panel (<c>GoodArrangementGroup::IsEntryUnlocked</c> S 005c0fd0 ←
    /// <c>GoodArrangementPanel::ShowGoodDistribution</c> S 006413c0) and does not count towards the "more than one adjustable
    /// consumer" rule that shows a ware-group button (<c>CountUnlockedEntries</c> S 005c1000 ←
    /// <c>RefreshWaregroupButtons</c> S 006410e0). Its weight stays in the distribution; no simulation code reads it.
    /// </summary>
    public bool ArrangementLocked { get => arrangementLocked; set => Set(ref arrangementLocked, value); }
}

/// <summary>
/// Construction and the settlers' standing points (properties-data.md §2.5).
/// </summary>
[ModApi]
public class ConstructionSection : DefSection
{
    int constructionTime = 500;

    /// <summary>
    /// <c>bp_addFrameCost</c>: materials of construction phase 1 (scaffold); merging append.
    /// </summary>
    public GoodAmountList FrameCost { get; } = new();

    /// <summary>
    /// <c>bp_addCost</c>: materials of phase 2; merging append. <c>GetAllCosts</c> S 00553460 = frame cost + cost.
    /// </summary>
    public GoodAmountList Cost { get; } = new();

    /// <summary>
    /// <c>bp_setConstructionTime</c>; default 500; -1 = cannot be built by the player (<c>&gt; 0</c> = constructible, S 00534f40).
    /// </summary>
    public int ConstructionTime { get => constructionTime; set => Set(ref constructionTime, value); }

    /// <summary>
    /// <c>bp_setConstructionPosition(b, tribe, i, x, y)</c>: builder standing points per tribe; the vector grows to <c>i + 1</c>
    /// (S 00553a50), coordinates are whole numbers.
    /// </summary>
    public RefMap<TribeDef, DefList<Position>> ConstructionPositions { get; } = new();

    /// <summary>
    /// <c>bp_setIdlePosition(b, tribe, i, x, y)</c>: idle spots per tribe (S 00553af0).
    /// </summary>
    public RefMap<TribeDef, DefList<Position>> IdlePositions { get; } = new();

    /// <summary>
    /// <c>bp_setDoorOffsetDirection(b, tribe, dir)</c>: extra step direction to the door per tribe (<c>DoorOffsetWest</c> 3,
    /// <c>NorthWest</c> 4, <c>NorthEast</c> 5; readers S 0055cdd0, S 0055ce20).
    /// </summary>
    public RefMap<TribeDef, int> DoorOffsetDirection { get; } = new();
}

/// <summary>
/// Territory, garrison and catapult fields (properties-data.md §2.5; military.md).
/// </summary>
[ModApi]
public class MilitarySection : DefSection
{
    int territoryRange, soldierLimit, exploreRadius, catapultDamage;
    bool catapult, casern, territoryBuilding;
    Ref<BuildingDef>? upgrade;
    SlotUse garrison = new();

    /// <summary>
    /// <c>bp_setTerritoryRange</c>: cells of territory (9 / 10 / 11 guard house / tower / fortress).
    /// </summary>
    public int TerritoryRange { get => territoryRange; set => Set(ref territoryRange, value); }

    /// <summary>
    /// <c>bp_setSoldierLimit</c>: garrison size.
    /// </summary>
    public int SoldierLimit { get => soldierLimit; set => Set(ref soldierLimit, value); }

    /// <summary>
    /// <c>bp_setExploreRadius</c>: fog-of-war radius in cells.
    /// </summary>
    public int ExploreRadius { get => exploreRadius; set => Set(ref exploreRadius, value); }

    /// <summary>
    /// <c>bp_setCatapult</c>.
    /// </summary>
    public bool Catapult { get => catapult; set => Set(ref catapult, value); }

    /// <summary>
    /// <c>bp_setCatapultDamage</c>: copied into the projectile (<c>SetSourceCatapult</c> S 00572de0).
    /// </summary>
    public int CatapultDamage { get => catapultDamage; set => Set(ref catapultDamage, value); }

    /// <summary>
    /// <c>bp_setCasern</c>: trains soldiers (castle, barracks).
    /// </summary>
    public bool Casern { get => casern; set => Set(ref casern, value); }

    /// <summary>
    /// <c>bp_setTerritoryBuilding</c>: owns territory; listed with the military buildings.
    /// </summary>
    public bool TerritoryBuilding { get => territoryBuilding; set => Set(ref territoryBuilding, value); }

    /// <summary>
    /// <c>bp_setUpgrade</c>: guard house → tower → fortress.
    /// </summary>
    public Ref<BuildingDef>? Upgrade { get => upgrade; set => Set(ref upgrade, value); }

    /// <summary>
    /// The garrison policy the type runs (core.game's <c>IGarrisonPolicy</c>, registry <c>garrisonPolicy</c>), with its
    /// parameters: <c>&lt;Garrison use="garrisonslots.slots"/&gt;</c>. Empty (the original's data) runs
    /// <c>garrison.original</c>. A remake field: the original has one garrison model.
    /// </summary>
    [OmitWhenEmpty]
    public SlotUse Garrison { get => garrison; set => Set(ref garrison, value); }
}

/// <summary>
/// The computer player's fields of a building (properties-data.md §2.5).
/// </summary>
[ModApi]
public class BuildingAiSection : DefSection
{
    int threat, score = 20;

    /// <summary>
    /// <c>bp_setAiThreat</c>: military threat value.
    /// </summary>
    public int Threat { get => threat; set => Set(ref threat, value); }

    /// <summary>
    /// <c>bp_setAiScore</c>: value of owning one; default 20.
    /// </summary>
    public int Score { get => score; set => Set(ref score, value); }
}

/// <summary>
/// Where a type may be placed beyond the original's site check (mods.md §14.1): rules by name with parameters, each an
/// <c>IPlacementRule</c> registered under <see cref="SlotUse.Use"/>, run by the site check after the original's tests
/// (<c>GameQuery.CanPlaceBuildingTypeAt</c>) and shown by build mode. The original has none.
/// </summary>
[ModApi]
public class PlacementSection : DefSection
{
    /// <summary>
    /// The rules, all of which must allow a site: <c>&lt;Rule use="placement.nearWater" distance="6"/&gt;</c>.
    /// </summary>
    [SlotOf(Simulation.PlacementRules.Registry, What = "placement rule")]
    public DefList<SlotUse> Rules { get; } = new();
}
