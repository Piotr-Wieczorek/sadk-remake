using Sadk.Engine.Registry;

namespace Core.Game.Defs;

/// `DepositProperty` (0x84, ctor S 005553d0; properties-data.md §2.6), `dp_*`: trees, fields, stone piles. Use in
/// map-resources.md §2.5, §3.8-§3.11.
public class DepositDef : Def
{
    string name = "unknown", gfxName = "unknown";
    Ref<GoodDef>? good;
    Ref<DepositDef>? nextDeposit;
    float growingStartSize = 0.1f, growingSpeed = 0.0009f;
    bool randomFinePosOffsetState = true, blocking, needForPlantablePattern;
    int elevationSize = 1, lifeTime = -1;
    Ref<DoodadDef>? doodadAfterDestruction;

    /// `dp_setName`.
    public string Name { get => name; set => Set(ref name, value); }

    /// `dp_setGfxName(d, name, 0)`; the binding does not read the third argument (S 0054df10).
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `dp_setGood`: yield of a harvest.
    public Ref<GoodDef>? Good { get => good; set => Set(ref good, value); }

    /// `dp_nextDeposit`: what the deposit becomes after one harvest; null = it disappears.
    public Ref<DepositDef>? NextDeposit { get => nextDeposit; set => Set(ref nextDeposit, value); }

    /// `dp_setGrowingStartSize`: growth value after planting; default 0.1.
    public float GrowingStartSize { get => growingStartSize; set => Set(ref growingStartSize, value); }

    /// `dp_setGrowingSpeed`: growth per tick; default 0.0009.
    public float GrowingSpeed { get => growingSpeed; set => Set(ref growingSpeed, value); }

    /// `dp_setRandomFinePosOffsetState`: random display offset within the cell; default true.
    public bool RandomFinePosOffsetState { get => randomFinePosOffsetState; set => Set(ref randomFinePosOffsetState, value); }

    /// `dp_setElevationSize`; default 1; no reader in the program.
    public int ElevationSize { get => elevationSize; set => Set(ref elevationSize, value); }

    /// `dp_setBlocking`: the cell is not walkable.
    public bool Blocking { get => blocking; set => Set(ref blocking, value); }

    /// `dp_addUndergroundPattern`: patterns painted under the deposit; plain append.
    public DefList<Ref<PatternDef>> UndergroundPatterns { get; } = new();

    /// `dp_setDoodadAfterDestruction`; never set by the shipped scripts.
    public Ref<DoodadDef>? DoodadAfterDestruction { get => doodadAfterDestruction; set => Set(ref doodadAfterDestruction, value); }

    /// `dp_setLifeTime`: ticks; default -1.
    public int LifeTime { get => lifeTime; set => Set(ref lifeTime, value); }

    /// `dp_setNeedForPlantablePattern`: only on patterns with `ForPlanting`.
    public bool NeedForPlantablePattern { get => needForPlantablePattern; set => Set(ref needForPlantablePattern, value); }

    /// `dp_addTreeType`: landscape and map tree tags (plain numbers, §2.6); plain append. §3.8 picks by them.
    public DefList<int> TreeTypes { get; } = new();
}

/// `PatternProperty` (0x4c, ctor S 00555c00; properties-data.md §2.6), `pa_*`: terrain patterns.
public class PatternDef : Def
{
    string name = "unknown", gfxName = "?";
    bool blocked, forMining, forBuilding, forShip, forPlanting;
    Rgba miniMapColor = new(100, 255, 60, 255);
    int treeType = -1;

    /// `pa_setName`.
    public string Name { get => name; set => Set(ref name, value); }

    /// `pa_setGfxName`; default `"?"`.
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `pa_setBlocked`.
    public bool Blocked { get => blocked; set => Set(ref blocked, value); }

    /// `pa_setForMining`.
    public bool ForMining { get => forMining; set => Set(ref forMining, value); }

    /// `pa_setForBuilding`.
    public bool ForBuilding { get => forBuilding; set => Set(ref forBuilding, value); }

    /// `pa_setForShip`.
    public bool ForShip { get => forShip; set => Set(ref forShip, value); }

    /// `pa_setMiniMapColor(p, r, g, b)`: r, g, b, 255; default 100, 255, 60, 255.
    [Presentation]
    public Rgba MiniMapColor { get => miniMapColor; set => Set(ref miniMapColor, value); }

    /// `pa_setTreeType`: one landscape tag; default -1 (`None`).
    public int TreeType { get => treeType; set => Set(ref treeType, value); }

    /// `pa_setForPlanting`.
    public bool ForPlanting { get => forPlanting; set => Set(ref forPlanting, value); }
}

/// `DoodadProperty` (0x4c, stored inline, ctor S 00555970; properties-data.md §2.6), `dd_*`.
public class DoodadDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int lifeTime = -1;
    bool onWater, deleteByStreet = true, blocking, indestructible;
    DoodadType type = DoodadType.Landscape;

    /// `dd_setName`.
    public string Name { get => name; set => Set(ref name, value); }

    /// `dd_setGfxName`.
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `dd_setLifeTime`: ticks; -1 = permanent.
    public int LifeTime { get => lifeTime; set => Set(ref lifeTime, value); }

    /// `dd_setOnWater`; never set by the shipped scripts.
    public bool OnWater { get => onWater; set => Set(ref onWater, value); }

    /// `dd_setDeleteByStreet`; default true, false on signs.
    public bool DeleteByStreet { get => deleteByStreet; set => Set(ref deleteByStreet, value); }

    /// `dd_setType`.
    public DoodadType Type { get => type; set => Set(ref type, value); }

    /// `dd_setBlocking`.
    public bool Blocking { get => blocking; set => Set(ref blocking, value); }

    /// `dd_setIndestructable(d)`: the binding always writes 1 (S 005501f0).
    public bool Indestructible { get => indestructible; set => Set(ref indestructible, value); }
}

/// `RemainsProperty` (0x44, inline, ctor S 005558a0; properties-data.md §2.6), `rm_*`: ruins. Readers
/// `NVillage::Remains::ctor` / `ctor_ForLoad`.
public class RemainsDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int burningTime = 500;
    Ref<DoodadDef>? doodadAfterFinished;

    /// `rm_setName`. The default is not given in the documents; `"unknown"` as in the sibling records.
    public string Name { get => name; set => Set(ref name, value); }

    /// `rm_setGfxName` (`RuinSmall01`, …); default as `Name`.
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `rm_setBurningTime`: ticks; default 500.
    public int BurningTime { get => burningTime; set => Set(ref burningTime, value); }

    /// `rm_setDoodadAfterFinished`; the calls are commented out in the data.
    public Ref<DoodadDef>? DoodadAfterFinished { get => doodadAfterFinished; set => Set(ref doodadAfterFinished, value); }
}

/// `AnimalProperty` (0x68, ctor S 00555190; properties-data.md §2.6), `an_*`.
public class AnimalDef : Def
{
    string name = "unknown", gfxName = "unknown";
    int range = -1, moveDistance = 3, dyingTime = 55, disappearingTime = 20;
    float movementSpeed = 0.1f, idleTimeFactor = 3.0f;
    bool avoidBuildings = true, respawn = true;

    /// `an_setName`.
    public string Name { get => name; set => Set(ref name, value); }

    /// `an_setGfxName`.
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `an_setRange`: cells; default -1.
    public int Range { get => range; set => Set(ref range, value); }

    /// `an_setMoveDistance`: cells; default 3.
    public int MoveDistance { get => moveDistance; set => Set(ref moveDistance, value); }

    /// `an_setMovementSpeed`: cells per tick; default 0.1.
    public float MovementSpeed { get => movementSpeed; set => Set(ref movementSpeed, value); }

    /// `an_setAvoidBuildings`; default true.
    public bool AvoidBuildings { get => avoidBuildings; set => Set(ref avoidBuildings, value); }

    /// `an_setIdleTimeFactor`: the binding stores `max(value, 2.0)` (S 00554f20); default 3.0; never set in the data.
    public float IdleTimeFactor { get => idleTimeFactor; set => Set(ref idleTimeFactor, value); }

    /// `an_addStackGood(a, tribe, good)`: what a hunter of that tribe gets (readers S 00554f50, S 00554fe0,
    /// S 00555070); appended per tribe.
    public RefMap<TribeDef, DefList<Ref<GoodDef>>> StackGoods { get; } = new();

    /// `an_setRespawn`; default true.
    public bool Respawn { get => respawn; set => Set(ref respawn, value); }

    /// `an_setDyingTime`: ticks; default 55.
    public int DyingTime { get => dyingTime; set => Set(ref dyingTime, value); }

    /// `an_setDisappearingTime`: ticks; default 20.
    public int DisappearingTime { get => disappearingTime; set => Set(ref disappearingTime, value); }
}

/// `SpRecord`, a spawn point type (0x74, ctor S 00557530; properties-data.md §2.6), `sp_*`.
public class SpawnPointTypeDef : Def
{
    string name = "unknown", gfxName = "unknown", particleName = "";
    int range = 3, rate = 1;
    SpawnType type = SpawnType.None;

    /// `sp_setName`.
    public string Name { get => name; set => Set(ref name, value); }

    /// `sp_setGfxName`.
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `sp_setParticleName`; default empty.
    [Presentation]
    public string ParticleName { get => particleName; set => Set(ref particleName, value); }

    /// `sp_addUniqueId`: for type `Animal` the animal types the point may spawn; for type `Resource` only the first
    /// entry is used, as the map resource type it adds (`SpawnResource::Spawn` S 005390e0). Raw references: they
    /// resolve to animals where they can, and `Validate` requires that for animal points.
    public DefList<Ref> UniqueIds { get; } = new();

    /// `sp_setRange`: hex rings of a resource spawn; default 3; never set in the data.
    public int Range { get => range; set => Set(ref range, value); }

    /// `sp_setType`; default -1 (nothing is created).
    public SpawnType Type { get => type; set => Set(ref type, value); }

    /// `sp_setRate`; default 1; never set in the data.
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
