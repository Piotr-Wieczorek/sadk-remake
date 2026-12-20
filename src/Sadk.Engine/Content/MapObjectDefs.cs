using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// <c>DepositProperty</c> (0x84, ctor S 005553d0; properties-data.md §2.6), <c>dp_*</c>: trees, fields, stone piles. Use in
/// map-resources.md §2.5, §3.8-§3.11.
/// </summary>
[ModApi]
public class DepositDef : Def
{
    string name = "unknown", gfxName = "unknown";
    Ref<GoodDef>? good;
    Ref<DepositDef>? nextDeposit;
    float growingStartSize = 0.1f, growingSpeed = 0.0009f;
    bool randomFinePosOffsetState = true, blocking, needForPlantablePattern;
    int elevationSize = 1, lifeTime = -1;
    Ref<DoodadDef>? doodadAfterDestruction;

    /// <summary>
    /// <c>dp_setName</c>.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>dp_setGfxName(d, name, 0)</c>; the binding does not read the third argument (S 0054df10).
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>dp_setGood</c>: yield of a harvest.
    /// </summary>
    public Ref<GoodDef>? Good { get => good; set => Set(ref good, value); }

    /// <summary>
    /// <c>dp_nextDeposit</c>: what the deposit becomes after one harvest; null = it disappears.
    /// </summary>
    public Ref<DepositDef>? NextDeposit { get => nextDeposit; set => Set(ref nextDeposit, value); }

    /// <summary>
    /// <c>dp_setGrowingStartSize</c>: growth value after planting; default 0.1.
    /// </summary>
    public float GrowingStartSize { get => growingStartSize; set => Set(ref growingStartSize, value); }

    /// <summary>
    /// <c>dp_setGrowingSpeed</c>: growth per tick; default 0.0009.
    /// </summary>
    public float GrowingSpeed { get => growingSpeed; set => Set(ref growingSpeed, value); }

    /// <summary>
    /// <c>dp_setRandomFinePosOffsetState</c>: random display offset within the cell; default true.
    /// </summary>
    public bool RandomFinePosOffsetState { get => randomFinePosOffsetState; set => Set(ref randomFinePosOffsetState, value); }

    /// <summary>
    /// <c>dp_setElevationSize</c>; default 1; no reader in the program.
    /// </summary>
    public int ElevationSize { get => elevationSize; set => Set(ref elevationSize, value); }

    /// <summary>
    /// <c>dp_setBlocking</c>: the cell is not walkable.
    /// </summary>
    public bool Blocking { get => blocking; set => Set(ref blocking, value); }

    /// <summary>
    /// <c>dp_addUndergroundPattern</c>: patterns painted under the deposit; plain append.
    /// </summary>
    public DefList<Ref<PatternDef>> UndergroundPatterns { get; } = new();

    /// <summary>
    /// <c>dp_setDoodadAfterDestruction</c>; never set by the shipped scripts.
    /// </summary>
    public Ref<DoodadDef>? DoodadAfterDestruction { get => doodadAfterDestruction; set => Set(ref doodadAfterDestruction, value); }

    /// <summary>
    /// <c>dp_setLifeTime</c>: ticks; default -1.
    /// </summary>
    public int LifeTime { get => lifeTime; set => Set(ref lifeTime, value); }

    /// <summary>
    /// <c>dp_setNeedForPlantablePattern</c>: only on patterns with <c>ForPlanting</c>.
    /// </summary>
    public bool NeedForPlantablePattern { get => needForPlantablePattern; set => Set(ref needForPlantablePattern, value); }

    /// <summary>
    /// <c>dp_addTreeType</c>: landscape and map tree tags (plain numbers, §2.6); plain append. §3.8 picks by them.
    /// </summary>
    public DefList<int> TreeTypes { get; } = new();
}

/// <summary>
/// <c>PatternProperty</c> (0x4c, ctor S 00555c00; properties-data.md §2.6), <c>pa_*</c>: terrain patterns.
/// </summary>
[ModApi]
public class PatternDef : Def
{
    string name = "unknown", gfxName = "?";
    bool blocked, forMining, forBuilding, forShip, forPlanting;
    Rgba miniMapColor = new(100, 255, 60, 255);
    int treeType = -1;

    /// <summary>
    /// <c>pa_setName</c>.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>pa_setGfxName</c>; default <c>"?"</c>.
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>pa_setBlocked</c>.
    /// </summary>
    public bool Blocked { get => blocked; set => Set(ref blocked, value); }

    /// <summary>
    /// <c>pa_setForMining</c>.
    /// </summary>
    public bool ForMining { get => forMining; set => Set(ref forMining, value); }

    /// <summary>
    /// <c>pa_setForBuilding</c>.
    /// </summary>
    public bool ForBuilding { get => forBuilding; set => Set(ref forBuilding, value); }

    /// <summary>
    /// <c>pa_setForShip</c>.
    /// </summary>
    public bool ForShip { get => forShip; set => Set(ref forShip, value); }

    /// <summary>
    /// <c>pa_setMiniMapColor(p, r, g, b)</c>: r, g, b, 255; default 100, 255, 60, 255.
    /// </summary>
    [Presentation]
    public Rgba MiniMapColor { get => miniMapColor; set => Set(ref miniMapColor, value); }

    /// <summary>
    /// <c>pa_setTreeType</c>: one landscape tag; default -1 (<c>None</c>).
    /// </summary>
    public int TreeType { get => treeType; set => Set(ref treeType, value); }

    /// <summary>
    /// <c>pa_setForPlanting</c>.
    /// </summary>
    public bool ForPlanting { get => forPlanting; set => Set(ref forPlanting, value); }
}

/// <summary>
/// <c>DoodadProperty</c> (0x4c, stored inline, ctor S 00555970; properties-data.md §2.6), <c>dd_*</c>.
/// </summary>
[ModApi]
public class DoodadDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int lifeTime = -1;
    bool onWater, deleteByStreet = true, blocking, indestructible;
    DoodadType type = DoodadType.Landscape;

    /// <summary>
    /// <c>dd_setName</c>.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>dd_setGfxName</c>.
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>dd_setLifeTime</c>: ticks; -1 = permanent.
    /// </summary>
    public int LifeTime { get => lifeTime; set => Set(ref lifeTime, value); }

    /// <summary>
    /// <c>dd_setOnWater</c>; never set by the shipped scripts.
    /// </summary>
    public bool OnWater { get => onWater; set => Set(ref onWater, value); }

    /// <summary>
    /// <c>dd_setDeleteByStreet</c>; default true, false on signs.
    /// </summary>
    public bool DeleteByStreet { get => deleteByStreet; set => Set(ref deleteByStreet, value); }

    /// <summary>
    /// <c>dd_setType</c>.
    /// </summary>
    public DoodadType Type { get => type; set => Set(ref type, value); }

    /// <summary>
    /// <c>dd_setBlocking</c>.
    /// </summary>
    public bool Blocking { get => blocking; set => Set(ref blocking, value); }

    /// <summary>
    /// <c>dd_setIndestructable(d)</c>: the binding always writes 1 (S 005501f0).
    /// </summary>
    public bool Indestructible { get => indestructible; set => Set(ref indestructible, value); }
}

/// <summary>
/// <c>RemainsProperty</c> (0x44, inline, ctor S 005558a0; properties-data.md §2.6), <c>rm_*</c>: ruins. Readers
/// <c>NVillage::Remains::ctor</c> / <c>ctor_ForLoad</c>.
/// </summary>
[ModApi]
public class RemainsDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int burningTime = 500;
    Ref<DoodadDef>? doodadAfterFinished;

    /// <summary>
    /// <c>rm_setName</c>. The default is not given in the documents; <c>"unknown"</c> as in the sibling records.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>rm_setGfxName</c> (<c>RuinSmall01</c>, …); default as <c>Name</c>.
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>rm_setBurningTime</c>: ticks; default 500.
    /// </summary>
    public int BurningTime { get => burningTime; set => Set(ref burningTime, value); }

    /// <summary>
    /// <c>rm_setDoodadAfterFinished</c>; the calls are commented out in the data.
    /// </summary>
    public Ref<DoodadDef>? DoodadAfterFinished { get => doodadAfterFinished; set => Set(ref doodadAfterFinished, value); }
}

/// <summary>
/// <c>AnimalProperty</c> (0x68, ctor S 00555190; properties-data.md §2.6), <c>an_*</c>.
/// </summary>
[ModApi]
public class AnimalDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int range = -1, moveDistance = 3, dyingTime = 55, disappearingTime = 20;
    float movementSpeed = 0.1f, idleTimeFactor = 3.0f;
    bool avoidBuildings = true, respawn = true;
    SlotUse behaviour = new();

    /// <summary>
    /// <c>an_setName</c>.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// The behaviour an animal of the type runs (core.game's <c>IAnimalBehaviour</c>, registry <c>animalBehaviour</c>), with
    /// its parameters: <c>&lt;Behaviour use="mymod.herd"/&gt;</c>. Empty (the original's data) runs <c>animal.wild</c>, the
    /// original's state machine. A remake field: the original has one animal behaviour.
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf("animalBehaviour", What = "animal behaviour", Problem = "animal behaviour {name}: {problem}")]
    public SlotUse Behaviour { get => behaviour; set => Set(ref behaviour, value); }

    /// <summary>
    /// <c>an_setGfxName</c>.
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>an_setRange</c>: cells; default -1.
    /// </summary>
    public int Range { get => range; set => Set(ref range, value); }

    /// <summary>
    /// <c>an_setMoveDistance</c>: cells; default 3.
    /// </summary>
    public int MoveDistance { get => moveDistance; set => Set(ref moveDistance, value); }

    /// <summary>
    /// <c>an_setMovementSpeed</c>: cells per tick; default 0.1.
    /// </summary>
    public float MovementSpeed { get => movementSpeed; set => Set(ref movementSpeed, value); }

    /// <summary>
    /// <c>an_setAvoidBuildings</c>; default true.
    /// </summary>
    public bool AvoidBuildings { get => avoidBuildings; set => Set(ref avoidBuildings, value); }

    /// <summary>
    /// <c>an_setIdleTimeFactor</c>: the binding stores <c>max(value, 2.0)</c> (S 00554f20); default 3.0; never set in the data.
    /// </summary>
    public float IdleTimeFactor { get => idleTimeFactor; set => Set(ref idleTimeFactor, value); }

    /// <summary>
    /// The values the animal's movement divides by or spreads with: the speed above 0 (a step lasts
    /// <c>distance / speed</c> ticks, <c>Animal::BeginStep</c> S 007728d0: at 0 the animal never ends a step), the move
    /// distance and the idle factor 0 or more (the idle counter's spread, <c>SpawnAnimal</c> S 00540f40). A mod's value out of
    /// range is refused when the data loads.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (!(MovementSpeed > 0f)) ctx.Error($"MovementSpeed (an_setMovementSpeed) is {MovementSpeed}: it must be above 0");
        if (MoveDistance < 0) ctx.Error($"MoveDistance (an_setMoveDistance) is {MoveDistance}: it must be 0 or more");
        if (!(IdleTimeFactor >= 0f)) ctx.Error($"IdleTimeFactor (an_setIdleTimeFactor) is {IdleTimeFactor}: it must be 0 or more");
        Limits.Check(ctx);
    }

    /// <summary>
    /// <c>an_addStackGood(a, tribe, good)</c>: what a hunter of that tribe gets (readers S 00554f50, S 00554fe0,
    /// S 00555070); appended per tribe.
    /// </summary>
    public RefMap<TribeDef, DefList<Ref<GoodDef>>> StackGoods { get; } = new();

    /// <summary>
    /// <c>an_setRespawn</c>; default true.
    /// </summary>
    public bool Respawn { get => respawn; set => Set(ref respawn, value); }

    /// <summary>
    /// <c>an_setDyingTime</c>: ticks; default 55.
    /// </summary>
    public int DyingTime { get => dyingTime; set => Set(ref dyingTime, value); }

    /// <summary>
    /// <c>an_setDisappearingTime</c>: ticks; default 20.
    /// </summary>
    public int DisappearingTime { get => disappearingTime; set => Set(ref disappearingTime, value); }

    /// <summary>
    /// The animal's constants the executable keeps in its code (its path's step costs, its roaming), its values as defaults:
    /// left out of the registry checksum while they are the executable's.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public AnimalLimitsSection Limits { get; } = new();
}

/// <summary>
/// An animal type's constants of the executable (map-resources.md §3.10; docs/remake/mod-api.md M1, "defaults as data"): the
/// step costs its path search adds to a free walk's (<c>NResources::Path::GetStepCost</c> S 00543490) and its roaming
/// (S 005439b0, S 005420c0), each field's initial value the original's. A mod's animal starts from them
/// (<c>&lt;Animal key="boar" parent="deer"&gt;&lt;Limits StreetStepCost="0"/&gt;&lt;/Animal&gt;</c>).
/// </summary>
[ModApi(Since = "0.4")]
public class AnimalLimitsSection : DefSection
{
    int miningStepCost = 4, streetStepCost = 2, occupiedStepCost = 2, flagStepCost = 2, bareStreetStepCost = 4;
    int buildingStepCost = 10, buildingStepRadius = 1, roamBuildingRadius = 2, roamRetryTicks = 100;

    /// <summary>
    /// Added for a cell with the mining bit (S 00543490); default 4.
    /// </summary>
    public int MiningStepCost { get => miningStepCost; set => Set(ref miningStepCost, value); }

    /// <summary>
    /// Added for a cell with a street (S 00543490); default 2.
    /// </summary>
    public int StreetStepCost { get => streetStepCost; set => Set(ref streetStepCost, value); }

    /// <summary>
    /// Added for a cell another animal stands on (S 00543490); default 2.
    /// </summary>
    public int OccupiedStepCost { get => occupiedStepCost; set => Set(ref occupiedStepCost, value); }

    /// <summary>
    /// For an animal that avoids buildings (<see cref="AnimalDef.AvoidBuildings"/>): added for a cell with a flag (S 00543490);
    /// default 2.
    /// </summary>
    public int FlagStepCost { get => flagStepCost; set => Set(ref flagStepCost, value); }

    /// <summary>
    /// For an animal that avoids buildings: added for a street cell without a flag (S 00543490); default 4.
    /// </summary>
    public int BareStreetStepCost { get => bareStreetStepCost; set => Set(ref bareStreetStepCost, value); }

    /// <summary>
    /// For an animal that avoids buildings: added per building within <see cref="BuildingStepRadius"/> of the cell (S 00543490);
    /// default 10.
    /// </summary>
    public int BuildingStepCost { get => buildingStepCost; set => Set(ref buildingStepCost, value); }

    /// <summary>
    /// The radius of the spiral <see cref="BuildingStepCost"/> counts buildings in (S 00543490); default 1.
    /// </summary>
    public int BuildingStepRadius { get => buildingStepRadius; set => Set(ref buildingStepRadius, value); }

    /// <summary>
    /// For an animal that avoids buildings: a roam target needs no building within this radius (<c>VisitCell</c> S 005439b0);
    /// default 2.
    /// </summary>
    public int RoamBuildingRadius { get => roamBuildingRadius; set => Set(ref roamBuildingRadius, value); }

    /// <summary>
    /// The idle ticks of an animal whose roam search found no target before it tries again (<c>Animal::Update</c> S 005420c0);
    /// default 100.
    /// </summary>
    public int RoamRetryTicks { get => roamRetryTicks; set => Set(ref roamRetryTicks, value); }

    internal void Check(ValidationContext ctx)
    {
        foreach (var (name, value) in new[] { (nameof(MiningStepCost), MiningStepCost), (nameof(StreetStepCost), StreetStepCost),
            (nameof(OccupiedStepCost), OccupiedStepCost), (nameof(FlagStepCost), FlagStepCost), (nameof(BareStreetStepCost), BareStreetStepCost),
            (nameof(BuildingStepCost), BuildingStepCost), (nameof(BuildingStepRadius), BuildingStepRadius),
            (nameof(RoamBuildingRadius), RoamBuildingRadius), (nameof(RoamRetryTicks), RoamRetryTicks) })
            if (value < 0) ctx.Error($"Limits.{name} is {value}: it must be 0 or more");
    }
}

/// <summary>
/// <c>SpRecord</c>, a spawn point type (0x74, ctor S 00557530; properties-data.md §2.6), <c>sp_*</c>.
/// </summary>
[ModApi]
public class SpawnPointTypeDef : Def
{
    string name = "unknown", gfxName = "unknown", particleName = "";
    int range = 3, rate = 1;
    SpawnType type = SpawnType.None;

    /// <summary>
    /// <c>sp_setName</c>.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>sp_setGfxName</c>.
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>sp_setParticleName</c>; default empty.
    /// </summary>
    [Presentation]
    public string ParticleName { get => particleName; set => Set(ref particleName, value); }

    /// <summary>
    /// <c>sp_addUniqueId</c>: for type <c>Animal</c> the animal types the point may spawn; for type <c>Resource</c> only the first
    /// entry is used, as the map resource type it adds (<c>SpawnResource::Spawn</c> S 005390e0). Raw references: they
    /// resolve to animals where they can, and <c>Validate</c> requires that for animal points.
    /// </summary>
    public DefList<Ref> UniqueIds { get; } = new();

    /// <summary>
    /// <c>sp_setRange</c>: hex rings of a resource spawn; default 3; never set in the data.
    /// </summary>
    public int Range { get => range; set => Set(ref range, value); }

    /// <summary>
    /// <c>sp_setType</c>; default -1 (nothing is created).
    /// </summary>
    public SpawnType Type { get => type; set => Set(ref type, value); }

    /// <summary>
    /// <c>sp_setRate</c>; default 1; never set in the data.
    /// </summary>
    public int Rate { get => rate; set => Set(ref rate, value); }

    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (Type == SpawnType.Animal)
            foreach (var u in UniqueIds)
                if (u.Entry?.Definition is not AnimalDef)
                    ctx.Error($"spawns {u}, which is not an animal");
        if (Type == SpawnType.Resource && UniqueIds.Count == 0)
            ctx.Error("a resource spawn point needs a resource type (the original's access is fatal)");
    }
}
