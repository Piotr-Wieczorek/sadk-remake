using Sadk.Engine.Registry;

namespace Sadk.Base.Defs;

/// `BuildingProperty` (0xf8, ctor S 00553cf0; properties-data.md §2.5), `bp_*`. Field use is specified in
/// village-buildings.md §2.1 and §6; the defaults are the ctor's.
public class BuildingDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int size = 1, health;
    bool spawn, depot, gfxBreeding;
    Ref<RemainsDef>? remains;

    /// `bp_setName`: `"Castle"`, `"Bakery"`; not unique across tribes.
    public string Name { get => name; set => Set(ref name, value); }

    /// `bp_setGfxName`: the graphics definition (`buildings.xml`).
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `bp_setSize`: bit mask of the plot classes the type fits (§3.6; `SizeSmall` 7, `SizeMedium` 6, `SizeLarge` 4,
    /// `SizeMine` 8, `SizeShip` 16, plus `SizeMilitary` 64); default 1.
    public int Size { get => size; set => Set(ref size, value); }

    /// `bp_setSpawn(b, 0/1)`: settlers are created here (castle, storehouses, barracks).
    public bool Spawn { get => spawn; set => Set(ref spawn, value); }

    /// `bp_setDepot(b, 0/1)`: stores wares and settlers.
    public bool Depot { get => depot; set => Set(ref depot, value); }

    /// `bp_setHealth`: hit points against catapults and attacks.
    public int Health { get => health; set => Set(ref health, value); }

    /// `bp_setRemains`: the ruin left when destroyed.
    public Ref<RemainsDef>? Remains { get => remains; set => Set(ref remains, value); }

    /// `bp_setGfxBreeding`: show breeding animals [inferred].
    [Presentation]
    public bool GfxBreeding { get => gfxBreeding; set => Set(ref gfxBreeding, value); }

    public ProductionSection Production { get; } = new();

    public ConstructionSection Construction { get; } = new();

    public MilitarySection Military { get; } = new();

    public BuildingAiSection Ai { get; } = new();

    /// The produced settler is a good for working mode 4 and an animal for mode 10 (properties-data.md §9).
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (Production.ProducedSettler is { IsResolved: true } s)
        {
            if (Production.WorkingMode == BuildingWorkingMode.AnimalBreeding && s.Definition is not AnimalDef)
                ctx.Error($"working mode AnimalBreeding produces {s.Entry}, which is not an animal");
            if (Production.WorkingMode == BuildingWorkingMode.SettlerBreeding && s.Definition is not GoodDef)
                ctx.Error($"working mode SettlerBreeding produces {s.Entry}, which is not a good");
        }
    }
}

/// What the building's worker does (properties-data.md §2.5; village-buildings.md §3.7).
public class ProductionSection : DefSection
{
    GoodAmount product = new(null, 0), secondProduct = new(null, 0);
    BuildingWorkingMode workingMode = BuildingWorkingMode.Producing;
    int workingRadius = 4, workerLimit = 1, stockLimit = -1, restTime;
    Ref<GoodDef>? worker;
    float productionTime, arrangementValue = -1.0f;
    Ref<DepositDef>? plantingDeposit;
    Ref? producedSettler;
    bool ignoreGoodCosts, productivity = true, arrangementLocked;

    /// `bp_setGoods(b, good, n)`: product slot 0 and the units per cycle; its good's `Costs` is the building's recipe.
    /// Default `{-1, 0}` (S 00552c00).
    public GoodAmount Product { get => product; set => Set(ref product, value); }

    /// `bp_setSecondGoods(b, good, n)`: product slot 1 (only `goatBreeder`: goat 1 + milk 1).
    public GoodAmount SecondProduct { get => secondProduct; set => Set(ref secondProduct, value); }

    /// `bp_setWorkingMode`; default `Producing` (6).
    public BuildingWorkingMode WorkingMode { get => workingMode; set => Set(ref workingMode, value); }

    /// `bp_setWorkingRadius`: the worker's search radius in cells (the binding truncates a float); default 4.
    public int WorkingRadius { get => workingRadius; set => Set(ref workingRadius, value); }

    /// `bp_setWorker`: the profession employed.
    public Ref<GoodDef>? Worker { get => worker; set => Set(ref worker, value); }

    /// `bp_setWorkerLimit`: workers employed; default 1.
    public int WorkerLimit { get => workerLimit; set => Set(ref workerLimit, value); }

    /// `bp_setStockLimit`: units per input / output good kept; default -1.
    public int StockLimit { get => stockLimit; set => Set(ref stockLimit, value); }

    /// `bp_setProductionTime`: work ticks per cycle (single precision).
    public float ProductionTime { get => productionTime; set => Set(ref productionTime, value); }

    /// `bp_setRestTime`: base of the pause between cycles, ticks.
    public int RestTime { get => restTime; set => Set(ref restTime, value); }

    /// `bp_setPlantingDeposit`: what a forester or farmer plants.
    public Ref<DepositDef>? PlantingDeposit { get => plantingDeposit; set => Set(ref plantingDeposit, value); }

    /// `bp_setProducedSettler`: a good (mode 4) or an animal (mode 10); a tagged reference.
    public Ref? ProducedSettler { get => producedSettler; set => Set(ref producedSettler, value); }

    /// `bp_setIgnoreGoodCosts`: the product's recipe is not requested as input.
    public bool IgnoreGoodCosts { get => ignoreGoodCosts; set => Set(ref ignoreGoodCosts, value); }

    /// `productivity`: cleared by `bp_setNoProductivity(b)`; no productivity statistic when false.
    public bool Productivity { get => productivity; set => Set(ref productivity, value); }

    /// `bp_setArrangementValue`: default goods-distribution weight; -1 = not in the distribution.
    public float ArrangementValue { get => arrangementValue; set => Set(ref arrangementValue, value); }

    /// `bp_setArrangementLocked`: distribution weight not user-adjustable [inferred].
    public bool ArrangementLocked { get => arrangementLocked; set => Set(ref arrangementLocked, value); }
}

/// Construction and the settlers' standing points (properties-data.md §2.5).
public class ConstructionSection : DefSection
{
    int constructionTime = 500;

    /// `bp_addFrameCost`: materials of construction phase 1 (scaffold); merging append.
    public GoodAmountList FrameCost { get; } = new();

    /// `bp_addCost`: materials of phase 2; merging append. `GetAllCosts` S 00553460 = frame cost + cost.
    public GoodAmountList Cost { get; } = new();

    /// `bp_setConstructionTime`; default 500; -1 = cannot be built by the player (`> 0` = constructible, S 00534f40).
    public int ConstructionTime { get => constructionTime; set => Set(ref constructionTime, value); }

    /// `bp_setConstructionPosition(b, tribe, i, x, y)`: builder standing points per tribe; the vector grows to `i + 1`
    /// (S 00553a50), coordinates are whole numbers.
    public RefMap<TribeDef, DefList<Position>> ConstructionPositions { get; } = new();

    /// `bp_setIdlePosition(b, tribe, i, x, y)`: idle spots per tribe (S 00553af0).
    public RefMap<TribeDef, DefList<Position>> IdlePositions { get; } = new();

    /// `bp_setDoorOffsetDirection(b, tribe, dir)`: extra step direction to the door per tribe (`DoorOffsetWest` 3,
    /// `NorthWest` 4, `NorthEast` 5; readers S 0055cdd0, S 0055ce20).
    public RefMap<TribeDef, int> DoorOffsetDirection { get; } = new();
}

/// Territory, garrison and catapult fields (properties-data.md §2.5; military.md).
public class MilitarySection : DefSection
{
    int territoryRange, soldierLimit, exploreRadius, catapultDamage;
    bool catapult, casern, territoryBuilding;
    Ref<BuildingDef>? upgrade;

    /// `bp_setTerritoryRange`: cells of territory (9 / 10 / 11 guard house / tower / fortress).
    public int TerritoryRange { get => territoryRange; set => Set(ref territoryRange, value); }

    /// `bp_setSoldierLimit`: garrison size.
    public int SoldierLimit { get => soldierLimit; set => Set(ref soldierLimit, value); }

    /// `bp_setExploreRadius`: fog-of-war radius in cells.
    public int ExploreRadius { get => exploreRadius; set => Set(ref exploreRadius, value); }

    /// `bp_setCatapult`.
    public bool Catapult { get => catapult; set => Set(ref catapult, value); }

    /// `bp_setCatapultDamage`: copied into the projectile (`SetSourceCatapult` S 00572de0).
    public int CatapultDamage { get => catapultDamage; set => Set(ref catapultDamage, value); }

    /// `bp_setCasern`: trains soldiers (castle, barracks).
    public bool Casern { get => casern; set => Set(ref casern, value); }

    /// `bp_setTerritoryBuilding`: owns territory; listed with the military buildings.
    public bool TerritoryBuilding { get => territoryBuilding; set => Set(ref territoryBuilding, value); }

    /// `bp_setUpgrade`: guard house → tower → fortress.
    public Ref<BuildingDef>? Upgrade { get => upgrade; set => Set(ref upgrade, value); }
}

/// The computer player's fields of a building (properties-data.md §2.5).
public class BuildingAiSection : DefSection
{
    int threat, score = 20;

    /// `bp_setAiThreat`: military threat value.
    public int Threat { get => threat; set => Set(ref threat, value); }

    /// `bp_setAiScore`: value of owning one; default 20.
    public int Score { get => score; set => Set(ref score, value); }
}
