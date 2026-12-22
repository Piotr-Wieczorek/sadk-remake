using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// <c>GameConfig</c> (0x60, <c>PropertiesDb+0x24</c>, ctor S 00555780; properties-data.md §2.10), <c>cfg_*</c>: the game's scalar
/// constants. The registration flag (+0x3c) and the unread +0x4c are left out.
/// </summary>
[ModApi]
public class GameConfigDef : Def
{
    float settlerSpeed = 0.1f, gameSpeed = 0.1f, pickupTime = 10f, dropTime = 10f, bulldozeTime = 10f, constructTime = 10f;
    float catapultRotationTimeFactor = 10f, catapultFlightTimeFactor = 10f, settlerDyingTime = 50f, bowFlightTimeFactor = 1.0f;
    int fishingDistance = 3, flagPackageLimit = 6, homeSearchRadius = 30, maxWaterStreetWaterDepth = 100;
    int spawnPointUpdateTime = 600, chestOwningTime = 3000;
    uint idleOutsideDelay = 600;
    Ref<PatternDef>? borderPattern;
    Ref<DoodadDef>? settlerSkeletonDoodad, chestDoodad, openChestDoodad;
    Ref<GoodDef>? sacrificeGood;

    /// <summary>
    /// <c>cfg_setSettlerSpeed</c>: cells per tick; default 0.1 (settlers-jobs.md; scaled by sacrifices in S 00663310).
    /// </summary>
    public float SettlerSpeed { get => settlerSpeed; set => Set(ref settlerSpeed, value); }

    /// <summary>
    /// <c>cfg_setGameSpeed</c>: seconds per tick; default 0.1; not set by the data (logic-core.md §3.1).
    /// </summary>
    public float GameSpeed { get => gameSpeed; set => Set(ref gameSpeed, value); }

    /// <summary>
    /// <c>cfg_setBorderPattern</c> (set by <c>patterns.lua</c>).
    /// </summary>
    public Ref<PatternDef>? BorderPattern { get => borderPattern; set => Set(ref borderPattern, value); }

    /// <summary>
    /// <c>cfg_setPickupTime</c>: ticks; default 10.
    /// </summary>
    public float PickupTime { get => pickupTime; set => Set(ref pickupTime, value); }

    /// <summary>
    /// <c>cfg_setDropTime</c>: ticks; default 10.
    /// </summary>
    public float DropTime { get => dropTime; set => Set(ref dropTime, value); }

    /// <summary>
    /// <c>cfg_setBulldozeTime</c>: ticks; default 10; not read by the original (village-buildings.md §3.3).
    /// </summary>
    public float BulldozeTime { get => bulldozeTime; set => Set(ref bulldozeTime, value); }

    /// <summary>
    /// <c>cfg_setConstructTime</c>: ticks of a builder's hammer stroke; default 10.
    /// </summary>
    public float ConstructTime { get => constructTime; set => Set(ref constructTime, value); }

    /// <summary>
    /// The construction time is 0 or more: a builder's stroke takes <c>1 / (units × constructTime × 4)</c> of a list
    /// (<c>Construct::Start</c> S 0077fe70), so a negative one would take the building down. 0 builds a list in one stroke. A
    /// mod's value out of range is refused when the data loads.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (!(ConstructTime >= 0f)) ctx.Error($"ConstructTime (cfg_setConstructTime) is {ConstructTime}: it must be 0 or more");
        Gatherers.Check(ctx);
        Settlers.Check(ctx);
        Buildings.Check(ctx);
        Animals.Check(ctx);
    }

    /// <summary>
    /// <c>cfg_setFishingDistance</c>: cells; default 3.
    /// </summary>
    public int FishingDistance { get => fishingDistance; set => Set(ref fishingDistance, value); }

    /// <summary>
    /// <c>cfg_setFlagPackageLimit</c>: capacity of each stack of a flag; default 6.
    /// </summary>
    public int FlagPackageLimit { get => flagPackageLimit; set => Set(ref flagPackageLimit, value); }

    /// <summary>
    /// <c>cfg_setCatapultRotationTimeFactor</c>: ticks per turn step; default 10.
    /// </summary>
    public float CatapultRotationTimeFactor { get => catapultRotationTimeFactor; set => Set(ref catapultRotationTimeFactor, value); }

    /// <summary>
    /// <c>cfg_setCatapultFlightTimeFactor</c>: ticks per cell of stone flight; default 10.
    /// </summary>
    public float CatapultFlightTimeFactor { get => catapultFlightTimeFactor; set => Set(ref catapultFlightTimeFactor, value); }

    /// <summary>
    /// <c>cfg_setSettlerDyingTime</c>: ticks; default 50.
    /// </summary>
    public float SettlerDyingTime { get => settlerDyingTime; set => Set(ref settlerDyingTime, value); }

    /// <summary>
    /// <c>+0x30</c>, no setter: the home search radius, 30 (settlers-jobs.md §6).
    /// </summary>
    public int HomeSearchRadius { get => homeSearchRadius; set => Set(ref homeSearchRadius, value); }

    /// <summary>
    /// <c>cfg_setSettlerSkeletonDoodad</c>.
    /// </summary>
    public Ref<DoodadDef>? SettlerSkeletonDoodad { get => settlerSkeletonDoodad; set => Set(ref settlerSkeletonDoodad, value); }

    /// <summary>
    /// <c>cfg_setBowFlightTimeFactor</c>: ticks per cell of arrow flight; default 1.
    /// </summary>
    public float BowFlightTimeFactor { get => bowFlightTimeFactor; set => Set(ref bowFlightTimeFactor, value); }

    /// <summary>
    /// <c>cfg_setMaxWaterStreetWaterDepth</c>; default 100.
    /// </summary>
    public int MaxWaterStreetWaterDepth { get => maxWaterStreetWaterDepth; set => Set(ref maxWaterStreetWaterDepth, value); }

    /// <summary>
    /// <c>cfg_setChestDoodadId</c>.
    /// </summary>
    public Ref<DoodadDef>? ChestDoodad { get => chestDoodad; set => Set(ref chestDoodad, value); }

    /// <summary>
    /// <c>cfg_setOpenChestDoodadId</c>.
    /// </summary>
    public Ref<DoodadDef>? OpenChestDoodad { get => openChestDoodad; set => Set(ref openChestDoodad, value); }

    /// <summary>
    /// <c>cfg_setSpawnPointUpdateTime</c>: ticks; default 600 (logic-core.md §6).
    /// </summary>
    public int SpawnPointUpdateTime { get => spawnPointUpdateTime; set => Set(ref spawnPointUpdateTime, value); }

    /// <summary>
    /// <c>cfg_setSacrificeGoodId</c>: the good whose cost list <c>sf_addCost</c> extends (§3.2); its only reader is that binding.
    /// </summary>
    public Ref<GoodDef>? SacrificeGood { get => sacrificeGood; set => Set(ref sacrificeGood, value); }

    /// <summary>
    /// <c>+0x58</c>, no setter: the idle-outside delay, 600 ticks (settlers-jobs.md §6).
    /// </summary>
    public uint IdleOutsideDelay { get => idleOutsideDelay; set => Set(ref idleOutsideDelay, value); }

    /// <summary>
    /// <c>cfg_setChestOwningTime</c>: ticks; default 3000; not set by the data (logic-core.md §6).
    /// </summary>
    public int ChestOwningTime { get => chestOwningTime; set => Set(ref chestOwningTime, value); }

    /// <summary>
    /// The gatherers' constants the executable keeps in its code (settlers-jobs.md), its values as defaults: left out of the
    /// registry checksum while they are the executable's.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public GathererLimitsSection Gatherers { get; } = new();

    /// <summary>
    /// The settlers' and homes' constants of the executable (settlers-jobs.md §6), its values as defaults.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public SettlerLimitsSection Settlers { get; } = new();

    /// <summary>
    /// The buildings' timings of the executable (village-buildings.md §3.2), its values as defaults.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public BuildingTimingsSection Buildings { get; } = new();

    /// <summary>
    /// The animals' shared constants of the executable (map-resources.md §3.10), its values as defaults; an animal type's own
    /// are <c>AnimalDef.Limits</c>.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public AnimalScheduleSection Animals { get; } = new();
}

/// <summary>
/// The gatherers' constants of the executable (settlers-jobs.md; docs/remake/mod-api.md M1, "defaults as data"): each field's
/// initial value is the original's, with the address that holds it. A mod changes them in the data stage
/// (<c>&lt;Update kind="config" key="game"&gt;&lt;Gatherers DigsPerStart="5"/&gt;&lt;/Update&gt;</c>).
/// </summary>
[ModApi(Since = "0.4")]
public class GathererLimitsSection : DefSection
{
    int digSearchRadius = 5, digsPerStart = 10, foundResourceMessageDistance = 7, fellingTtlMargin = 5, plantingCandidates = 11;
    int plantingOverreach = 4, depletedRemovalTicks = 20;
    float digDuration = 80.0f;

    /// <summary>
    /// The radius in which a geologist looks for a place to dig (<c>SearchScholarDiggingPosition</c>, the constant S 007794b0
    /// passes); default 5.
    /// </summary>
    public int DigSearchRadius { get => digSearchRadius; set => Set(ref digSearchRadius, value); }

    /// <summary>
    /// The ticks of one dig (<c>DigForResources</c>, <c>80.0f</c> at S 0077e840); default 80.
    /// </summary>
    public float DigDuration { get => digDuration; set => Set(ref digDuration, value); }

    /// <summary>
    /// The digs a geologist's start allows before he walks home (<c>GoDigging::Start</c> S 0077b170); default 10.
    /// </summary>
    public int DigsPerStart { get => digsPerStart; set => Set(ref digsPerStart, value); }

    /// <summary>
    /// The distance below which a find refreshes a listed <c>!Found Resource</c> message of the same good instead of adding one
    /// (the <c>maxDist</c> 7 that <c>PlaceResourceSignAndNotify</c> S 0077b2f0 pushes at 0077b430 for
    /// <c>PlayerMessages_FindNearWithArgForPlayer</c> S 005c01f0); default 7.
    /// </summary>
    public int FoundResourceMessageDistance { get => foundResourceMessageDistance; set => Set(ref foundResourceMessageDistance, value); }

    /// <summary>
    /// The ticks a felled tree's time-to-live runs beyond the work's duration (<c>Working::Start</c> S 0077eda0:
    /// <c>trunc(duration) + 5</c>); default 5.
    /// </summary>
    public int FellingTtlMargin { get => fellingTtlMargin; set => Set(ref fellingTtlMargin, value); }

    /// <summary>
    /// The candidate cells a planter's search collects before it stops (S 0077e660); default 11, at least 1.
    /// </summary>
    public int PlantingCandidates { get => plantingCandidates; set => Set(ref plantingCandidates, value); }

    /// <summary>
    /// How far beyond the working radius a planter's search runs before it stops (S 0077e660); default 4.
    /// </summary>
    public int PlantingOverreach { get => plantingOverreach; set => Set(ref plantingOverreach, value); }

    /// <summary>
    /// The resource system's update of a depleted deposit (a felled forest, a used-up stone) at which it is removed
    /// (<c>NResources::System::Update</c> S 00540340 compares <c>depletedTicks</c> with 20); default 20, at least 1.
    /// </summary>
    public int DepletedRemovalTicks { get => depletedRemovalTicks; set => Set(ref depletedRemovalTicks, value); }

    internal void Check(ValidationContext ctx)
    {
        if (DepletedRemovalTicks < 1) ctx.Error($"Gatherers.DepletedRemovalTicks is {DepletedRemovalTicks}: it must be 1 or more");
        foreach (var (name, value) in new[] { (nameof(DigSearchRadius), DigSearchRadius), (nameof(DigsPerStart), DigsPerStart),
            (nameof(FoundResourceMessageDistance), FoundResourceMessageDistance), (nameof(PlantingCandidates), PlantingCandidates),
            (nameof(PlantingOverreach), PlantingOverreach) })
            if (value < 0) ctx.Error($"Gatherers.{name} is {value}: it must be 0 or more");
        if (!(DigDuration >= 0f)) ctx.Error($"Gatherers.DigDuration is {DigDuration}: it must be 0 or more");
    }
}

/// <summary>
/// The settlers' and homes' constants of the executable (settlers-jobs.md §6; docs/remake/mod-api.md M1, "defaults as data"),
/// each field's initial value the original's (but <see cref="BreedingFallbackLimit"/>, core.game's own).
/// </summary>
[ModApi(Since = "0.4")]
public class SettlerLimitsSection : DefSection
{
    int strayRetries = 0x1a, strayDamage = 1, carrierLookPeriod = 20, carrierRetryPeriod = 10, carrierSwapPeriod = 200;

    /// <summary>
    /// The strays a settler without a home makes before it gives up (<c>LeaveMap</c> S 00776bd0, step 0x19: <c>CMP 0x1a</c>);
    /// default 26.
    /// </summary>
    public int StrayRetries { get => strayRetries; set => Set(ref strayRetries, value); }

    /// <summary>
    /// The life points a homeless soldier loses per stray (S 00776bd0); default 1.
    /// </summary>
    public int StrayDamage { get => strayDamage; set => Set(ref strayDamage, value); }

    /// <summary>
    /// The phase period of a waiting street carrier's look for a package at his working position (<c>WaitForPackage::Update</c>
    /// S 0077ac50: <c>(tick + id) mod 20</c>, <c>PhaseSchedule</c>); default 20, at least 1.
    /// </summary>
    public int CarrierLookPeriod { get => carrierLookPeriod; set => Set(ref carrierLookPeriod, value); }

    /// <summary>
    /// The phase period of a carrier's flag test again when the flag he carries to was full (<c>GoToPackageTarget::Update</c>
    /// S 0077a2f0, step 0x14: every 10th tick of his phase); default 10, at least 1.
    /// </summary>
    public int CarrierRetryPeriod { get => carrierRetryPeriod; set => Set(ref carrierRetryPeriod, value); }

    /// <summary>
    /// The phase period of the street swap after a failed flag test (<c>GoToPackageTarget::Update</c> S 0077a2f0: every 200th
    /// tick of his phase); default 200, at least 1.
    /// </summary>
    public int CarrierSwapPeriod { get => carrierSwapPeriod; set => Set(ref carrierSwapPeriod, value); }

    internal void Check(ValidationContext ctx)
    {
        if (StrayRetries < 0) ctx.Error($"Settlers.StrayRetries is {StrayRetries}: it must be 0 or more");
        foreach (var (name, value) in new[] { (nameof(CarrierLookPeriod), CarrierLookPeriod), (nameof(CarrierRetryPeriod), CarrierRetryPeriod),
            (nameof(CarrierSwapPeriod), CarrierSwapPeriod) })
            if (value < 1) ctx.Error($"Settlers.{name} is {value}: it must be 1 or more");
    }
}

/// <summary>
/// The buildings' timings of the executable (village-buildings.md §3.2; docs/remake/mod-api.md M1, "defaults as data"), each
/// field's initial value the original's.
/// </summary>
[ModApi(Since = "0.4")]
public class BuildingTimingsSection : DefSection
{
    int workerTickerPeriod = 100, spawnCooldown = 10, stockKeepingPeriod = 30;

    /// <summary>
    /// The period of a new building's worker-request ticker (<c>Building</c> ctor, <c>Ticker(100)</c>; S 0055d980, S 0055c8b0,
    /// S 0055d4e0): it fires on every <c>n + 1</c>th update; a building keeps the period it was made with (the ticker saves it).
    /// Default 100.
    /// </summary>
    public int WorkerTickerPeriod { get => workerTickerPeriod; set => Set(ref workerTickerPeriod, value); }

    /// <summary>
    /// The ticks after a settler leaves a building before the next may (<c>ConsumeSettlerGood</c> S 00564360); default 10.
    /// </summary>
    public int SpawnCooldown { get => spawnCooldown; set => Set(ref spawnCooldown, value); }

    /// <summary>
    /// The period of a finished store's or barracks' stock keeping (S 00563f40: <c>(tick + unique) mod 30</c>); default 30, at
    /// least 1.
    /// </summary>
    public int StockKeepingPeriod { get => stockKeepingPeriod; set => Set(ref stockKeepingPeriod, value); }

    internal void Check(ValidationContext ctx)
    {
        if (WorkerTickerPeriod < 1) ctx.Error($"Buildings.WorkerTickerPeriod is {WorkerTickerPeriod}: it must be 1 or more");
        if (StockKeepingPeriod < 1) ctx.Error($"Buildings.StockKeepingPeriod is {StockKeepingPeriod}: it must be 1 or more");
        if (SpawnCooldown < 0) ctx.Error($"Buildings.SpawnCooldown is {SpawnCooldown}: it must be 0 or more");
    }
}

/// <summary>
/// The animals' shared constants of the executable (map-resources.md §3.10; docs/remake/mod-api.md M1, "defaults as data"),
/// each field's initial value the original's (but <see cref="BreedingFallbackLimit"/>, core.game's own).
/// </summary>
[ModApi(Since = "0.4")]
public class AnimalScheduleSection : DefSection
{
    int roamSearchesPerTick = 2, breedingBlockLimit = 0x13, breedingFallbackLimit = 5, spawnBlockLimit = 4;

    /// <summary>
    /// An animal-breeding building (working mode 10) starts a cycle only while at most this many animals have their home in
    /// the 16 × 16 block of its anchor (<c>NVillage::Production::CanStartProduction</c> S 00565bd0: <c>0x13 &lt; count</c>);
    /// default 19. When this test refuses, <see cref="BreedingFallbackLimit"/> is asked.
    /// </summary>
    public int BreedingBlockLimit { get => breedingBlockLimit; set => Set(ref breedingBlockLimit, value); }

    /// <summary>
    /// core.game's fallback of the breeding test, not the original's: when <see cref="BreedingBlockLimit"/> refuses, an
    /// animal-breeding building still starts a cycle while fewer than this many animals of the type it breeds have their home
    /// in its anchor's block ([original-bug] S 00565bd0: the original counts every animal of the block, so wild animals stop a
    /// sheep farm for good); default 5, 0 switches the fallback off.
    /// </summary>
    public int BreedingFallbackLimit { get => breedingFallbackLimit; set => Set(ref breedingFallbackLimit, value); }

    /// <summary>
    /// A spawn point makes an animal only while at most this many animals have their home in its 16 × 16 block
    /// (<c>AnimalAreas::IsCrowdedAt</c> S 00542440, from <c>SpawnAnimal::Spawn</c> S 00538f40); default 4.
    /// </summary>
    public int SpawnBlockLimit { get => spawnBlockLimit; set => Set(ref spawnBlockLimit, value); }

    /// <summary>
    /// The roam searches the animals may start in one tick (<c>Animal::Update</c> S 005420c0: a search is started only while
    /// fewer than 2 ran this tick); default 2.
    /// </summary>
    public int RoamSearchesPerTick { get => roamSearchesPerTick; set => Set(ref roamSearchesPerTick, value); }

    internal void Check(ValidationContext ctx)
    {
        if (RoamSearchesPerTick < 0) ctx.Error($"Animals.RoamSearchesPerTick is {RoamSearchesPerTick}: it must be 0 or more");
        if (BreedingFallbackLimit < 0) ctx.Error($"Animals.BreedingFallbackLimit is {BreedingFallbackLimit}: it must be 0 or more");
    }
}

/// <summary>
/// <c>MilitaryConfig</c> (0x120, <c>PropertiesDb+0x5c</c>, ctor S 00554380; properties-data.md §2.10), <c>mi_*</c>; use in
/// military.md §2.2. The unread +0x108 (20) and the registration flag are left out.
/// </summary>
[ModApi]
public class MilitaryConfigDef : Def
{
    int regenerationRate, waitForTacticTime = 100, actionsInFightDelayTime = 300, healthExchangeDistance = 200;

    /// <summary>
    /// The soldier tables per kind (<c>[0]</c> sword, <c>[1]</c> bow), filled by <c>mi_setSoldierId</c> (§3.3); a mod's soldier kind
    /// (core.game's <c>military.soldierKind</c>) adds its table at its number (<c>SoldierKinds.Add</c>, then
    /// <see cref="SetSoldier"/>).
    /// </summary>
    public DefList<SoldierKindTable> SoldierKinds { get; } = new() { new SoldierKindTable(), new SoldierKindTable() };

    /// <summary>
    /// <c>mi_setRegenerationRate</c>. The original's ctor does not initialise it; <c>military.lua</c> sets 100. The remake starts
    /// at 0. Readers: <c>Hitpoints::Update</c> S 0055b910, <c>SettlerSpawn::Update</c> S 00564780, <c>Livepoints::UpdateRegeneration</c>
    /// S 0065dbc0.
    /// </summary>
    public int RegenerationRate { get => regenerationRate; set => Set(ref regenerationRate, value); }

    /// <summary>
    /// <c>mi_setWaitForTacticTime</c>; default 100.
    /// </summary>
    public int WaitForTacticTime { get => waitForTacticTime; set => Set(ref waitForTacticTime, value); }

    /// <summary>
    /// <c>mi_setActionsInFightDelayTime</c>; default 300.
    /// </summary>
    public int ActionsInFightDelayTime { get => actionsInFightDelayTime; set => Set(ref actionsInFightDelayTime, value); }

    /// <summary>
    /// <c>mi_setHealthExchangeDistance</c>; default 200.
    /// </summary>
    public int HealthExchangeDistance { get => healthExchangeDistance; set => Set(ref healthExchangeDistance, value); }

    /// <summary>
    /// The military's constants the executable keeps in its code (military.md §3), with its values as defaults: left out of
    /// the registry checksum while they are the executable's.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public MilitaryLimitsSection Limits { get; } = new();

    /// <summary>
    /// <c>MilitaryConfig::SetSoldierId</c> S 00554290 (§3.3): stores the soldier good, caches its health <b>as it is now</b>
    /// (a later <c>gp_setHealth</c> does not update it), and raises the tribe's maximum level of the kind.
    /// </summary>
    public void SetSoldier(Ref<TribeDef> tribe, int kind, int level, Ref<GoodDef> good, int health)
    {
        ThrowIfFrozen();
        var k = SoldierKinds[kind];
        var l = k.Levels[level];
        l.Soldier[tribe] = good;
        l.Health[tribe] = health;
        if (!k.MaxLevel.TryGetValue(tribe, out var max) || level > max) k.MaxLevel[tribe] = level;
    }

    /// <summary>
    /// properties-data.md §9: a tribe without soldier level 0 of a kind is a fatal lookup in the original when
    /// queried; a warning here.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        foreach (var t in ctx.Registry.Entries(BaseKinds.Tribe))
            for (int kind = 0; kind < SoldierKinds.Count; kind++)
                if (!SoldierKinds[kind].Levels[0].Soldier.ContainsKey(Ref<TribeDef>.To(t)))
                    ctx.Warning($"tribe '{t.Key}' has no level 0 soldier of kind {kind}");
        Limits.Check(ctx);
    }
}

/// <summary>
/// The military's constants of the executable (military.md §3; docs/remake/mod-api.md M1, "defaults as data"): each field's
/// initial value is the original's, with the address that holds it. A mod changes them in the data stage
/// (<c>&lt;Update kind="config" key="military"&gt;&lt;Limits UpkeepPeriod="10"/&gt;&lt;/Update&gt;</c>); the section enters the
/// registry checksum only then.
/// </summary>
[ModApi(Since = "0.4")]
public class MilitaryLimitsSection : DefSection
{
    int nearZone = 19, mediumZone = 24, releaseCooldown = 10, upkeepPeriod = 20, unconnectedMessagePeriod = 600, flagSoldierCap = 10;
    int replacementHealthDivisor = 2, enemyDistancePeriod = 10, garrisonAllocationPeriod = 20, pathLengthLifetime = 111;
    int targetScoreHealth = 100, targetScoreDistance = 50, targetScoreInBuilding = 100, seaReach = 24, strikePauseRandom = 10;

    /// <summary>
    /// The enemy distance below which a building is in the near zone 2 (<c>ClassifyIndex_0_1_2</c> S 00553f20: <c>CMP 0x13</c>);
    /// default 19.
    /// </summary>
    public int NearZone { get => nearZone; set => Set(ref nearZone, value); }

    /// <summary>
    /// The enemy distance up to which a building is in the medium zone 1, farther the far zone 0 (S 00553f20: <c>CMP 0x18</c>);
    /// default 24.
    /// </summary>
    public int MediumZone { get => mediumZone; set => Set(ref mediumZone, value); }

    /// <summary>
    /// The ticks between two soldiers leaving a building (<c>Military::ReleaseSoldier</c> S 0055fc40,
    /// <c>StartSoldierLeaveCooldown</c> S 0055fc30); default 10.
    /// </summary>
    public int ReleaseCooldown { get => releaseCooldown; set => Set(ref releaseCooldown, value); }

    /// <summary>
    /// The period of a military building's promotion and replacement upkeep (<c>Military::Update</c> S 005609b0:
    /// <c>(tick + unique) mod 0x14</c>); default 20, at least 1.
    /// </summary>
    public int UpkeepPeriod { get => upkeepPeriod; set => Set(ref upkeepPeriod, value); }

    /// <summary>
    /// The period of the "not connected" message of a building without garrison and with open orders (S 005609b0); default 600,
    /// at least 1.
    /// </summary>
    public int UnconnectedMessagePeriod { get => unconnectedMessagePeriod; set => Set(ref unconnectedMessagePeriod, value); }

    /// <summary>
    /// The soldiers a headquarters shows and sends at its flag at most (S 0055fd40); default 10.
    /// </summary>
    public int FlagSoldierCap { get => flagSoldierCap; set => Set(ref flagSoldierCap, value); }

    /// <summary>
    /// A garrison soldier is replaced at or below its health divided by this (<c>Military::ReplaceSoldiers</c> S 00560110 over
    /// <c>max / 2</c>, S 0065da50); default 2, at least 1.
    /// </summary>
    public int ReplacementHealthDivisor { get => replacementHealthDivisor; set => Set(ref replacementHealthDivisor, value); }

    /// <summary>
    /// The countdown of the buildings' enemy distances: a pass every <c>n + 1</c>th update (<c>Distances::UpdateBuildingEnemyDistances</c>
    /// S 00574e40); default 10.
    /// </summary>
    public int EnemyDistancePeriod { get => enemyDistancePeriod; set => Set(ref enemyDistancePeriod, value); }

    /// <summary>
    /// The countdown of the garrisons' allocation: a pass every <c>n + 1</c>th update (<c>Allocation::Update</c> S 00574a00:
    /// <c>0x14</c>); default 20.
    /// </summary>
    public int GarrisonAllocationPeriod { get => garrisonAllocationPeriod; set => Set(ref garrisonAllocationPeriod, value); }

    /// <summary>
    /// The ticks a cached path length of an attack lives (<c>MilitaryAttack_GetCachedPathLength</c> S 00575b70: <c>0x6f</c>);
    /// default 111.
    /// </summary>
    public int PathLengthLifetime { get => pathLengthLifetime; set => Set(ref pathLengthLifetime, value); }

    /// <summary>
    /// The weight of a candidate's life ratio in a fight's target score (<c>MilitaryFightAssign_PickBestTargetInGroup</c>
    /// S 00577340: <c>life × 100 / health</c>); default 100.
    /// </summary>
    public int TargetScoreHealth { get => targetScoreHealth; set => Set(ref targetScoreHealth, value); }

    /// <summary>
    /// The weight of a candidate's distance in the target score (S 00577340, S 00577420); default 50.
    /// </summary>
    public int TargetScoreDistance { get => targetScoreDistance; set => Set(ref targetScoreDistance, value); }

    /// <summary>
    /// The distance a candidate inside a building counts beyond its own in the target score (S 00577340); default 100.
    /// </summary>
    public int TargetScoreInBuilding { get => targetScoreInBuilding; set => Set(ref targetScoreInBuilding, value); }

    /// <summary>
    /// An attack by sea reaches a building when the attacker's harbour lies closer than this to it (<c>CMP EAX,0x18; JL</c> at
    /// S 00575dab); default 24.
    /// </summary>
    public int SeaReach { get => seaReach; set => Set(ref seaReach, value); }

    /// <summary>
    /// The random part of a soldier's pause after a strike, <c>rand % n</c> on the good's attack wait time (<c>MOV ECX,0xa; IDIV</c>
    /// at S 0065a1e1); default 10, at least 1.
    /// </summary>
    public int StrikePauseRandom { get => strikePauseRandom; set => Set(ref strikePauseRandom, value); }

    internal void Check(ValidationContext ctx)
    {
        foreach (var (name, value) in new[] { (nameof(UpkeepPeriod), UpkeepPeriod), (nameof(UnconnectedMessagePeriod), UnconnectedMessagePeriod),
            (nameof(ReplacementHealthDivisor), ReplacementHealthDivisor), (nameof(StrikePauseRandom), StrikePauseRandom) })
            if (value < 1) ctx.Error($"Limits.{name} is {value}: it must be 1 or more");
        foreach (var (name, value) in new[] { (nameof(EnemyDistancePeriod), EnemyDistancePeriod), (nameof(GarrisonAllocationPeriod), GarrisonAllocationPeriod),
            (nameof(PathLengthLifetime), PathLengthLifetime), (nameof(ReleaseCooldown), ReleaseCooldown), (nameof(FlagSoldierCap), FlagSoldierCap) })
            if (value < 0) ctx.Error($"Limits.{name} is {value}: it must be 0 or more");
    }
}

/// <summary>
/// The soldier table of one kind (properties-data.md §2.10, §3.3): five levels, and the highest level per tribe.
/// </summary>
[ModApi]
public class SoldierKindTable : DefSection
{
    /// <summary>
    /// Levels 0..4 (five map slots per kind).
    /// </summary>
    public DefList<SoldierLevelTable> Levels { get; } = new(Enumerable.Range(0, 5).Select(_ => new SoldierLevelTable()));

    /// <summary>
    /// <c>maxLevel[kind]</c>: per tribe, the highest level <c>mi_setSoldierId</c> named (derived).
    /// </summary>
    public RefMap<TribeDef, int> MaxLevel { get; } = new();
}

/// <summary>
/// One level of a soldier kind: per tribe the soldier good and its health cached at <c>mi_setSoldierId</c>.
/// </summary>
[ModApi]
public class SoldierLevelTable : DefSection
{
    /// <summary>
    /// <c>soldierId[kind][level]</c>: tribe → soldier good.
    /// </summary>
    public RefMap<TribeDef, Ref<GoodDef>> Soldier { get; } = new();

    /// <summary>
    /// <c>health[kind][level]</c>: tribe → the good's <c>health</c> at the call (derived).
    /// </summary>
    public RefMap<TribeDef, int> Health { get; } = new();
}

/// <summary>
/// <c>ShipConfig</c> (0x30, <c>PropertiesDb+0x68</c>, ctor S 005556c0; properties-data.md §2.10), <c>sh_*</c>; use in
/// navy-and-military.md. The registration flag (+0x00) is left out.
/// </summary>
[ModApi]
public class ShipConfigDef : Def
{
    int size = 1, stockLimit = 12, waitTime = 40, sinkingTime = 30;
    float constructTime = 50.0f;

    /// <summary>
    /// <c>sh_setSpeed(tribe, v)</c>: [known] hex cells per simulation tick, keyed by the owner's tribe (<c>player+0x44</c>),
    /// times the owner's sacrifice ship-speed factor (<c>SacrificeModifiers::GetShipSpeed</c> S 006632d0, <c>effective[9]</c>);
    /// the step rate is <c>1 / (hexDistance / speed)</c> computed in x87 with the distance as double
    /// (<c>NMovement::Base::BeginStep</c> S 007728d0), advanced once per tick (<c>Interpolator::Advance</c> S 00774a10 via
    /// <c>NNavy::Ship::Update</c> S 005bb500). A missing key hits <c>_invalid_parameter_noinfo</c> in <c>GetSpeed</c> S 005554d0.
    /// </summary>
    public RefMap<TribeDef, float> Speed { get; } = new();

    /// <summary>
    /// <c>sh_setSize</c>; default 1.
    /// </summary>
    public int Size { get => size; set => Set(ref size, value); }

    /// <summary>
    /// <c>sh_setConstructTime</c>; default 50.
    /// </summary>
    public float ConstructTime { get => constructTime; set => Set(ref constructTime, value); }

    /// <summary>
    /// <c>sh_setStockLimit</c>; default 12.
    /// </summary>
    public int StockLimit { get => stockLimit; set => Set(ref stockLimit, value); }

    /// <summary>
    /// <c>sh_setWaitTime</c>: ticks; default 40.
    /// </summary>
    public int WaitTime { get => waitTime; set => Set(ref waitTime, value); }

    /// <summary>
    /// <c>sh_setSinkingTime</c>: ticks; default 30.
    /// </summary>
    public int SinkingTime { get => sinkingTime; set => Set(ref sinkingTime, value); }

    /// <summary>
    /// <c>sh_setExpeditionBuilding(tribe, b)</c>; the tribe key must exist (<c>GetExpeditionBuilding</c> S 00555510).
    /// </summary>
    public RefMap<TribeDef, Ref<BuildingDef>> ExpeditionBuilding { get; } = new();

    /// <summary>
    /// properties-data.md §9: <c>GetSpeed</c> and <c>GetExpeditionBuilding</c> are fatal for a tribe without an entry; a
    /// warning here.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        // a shipwright's stroke takes 1 / (units × constructTime) of the ship (ShipConstruct::Start S 0077fa30): a negative
        // time would take it apart; 0 builds it in one stroke
        if (!(ConstructTime >= 0f)) ctx.Error($"ConstructTime (sh_setConstructTime) is {ConstructTime}: it must be 0 or more");
        foreach (var t in ctx.Registry.Entries(BaseKinds.Tribe))
        {
            if (!Speed.ContainsKey(Ref<TribeDef>.To(t))) ctx.Warning($"tribe '{t.Key}' has no ship speed");
            if (!ExpeditionBuilding.ContainsKey(Ref<TribeDef>.To(t))) ctx.Warning($"tribe '{t.Key}' has no expedition building");
        }
    }
}

/// <summary>
/// A ship type of a mod (core.game's ship types, docs/remake/mods.md §14.6): an entry of the <c>config</c> kind of this type,
/// whose values are a ship configuration's (<see cref="ShipConfigDef"/>: the speed per tribe, the cargo, the wait at a harbour,
/// the sinking and construction times, the expedition's building), usually written from the base type's converted values
/// (<c>&lt;Config key="fleet.cog" type="ShipTypeDef" parent="ship" StockLimit="20"/&gt;</c>). The base game's one type is the
/// <c>ship</c> entry itself, so the base registry and its checksum do not change; a match's ships of a mod's type carry it
/// (core.game's <c>Ship.Type</c>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ShipTypeDef : ShipConfigDef
{
    /// <summary>
    /// The shipyards (building types) whose ships are of this type; a shipyard no type names builds the base type. One shipyard
    /// builds one type.
    /// </summary>
    public DefList<Ref<BuildingDef>> Shipyards { get; } = new();
}

/// <summary>
/// A geologist's sign for a resource amount: the doodad shown from <c>Threshold</c> on.
/// </summary>
[ModApi]
public sealed record SignDoodad(int Threshold, Ref<DoodadDef>? Doodad);

/// <summary>
/// The signs of one good (null = the original's key -1, the "nothing found" sign), sorted by threshold.
/// </summary>
[ModApi]
public class SignList : DefSection
{
    Ref<GoodDef>? good;

    public Ref<GoodDef>? Good { get => good; set => Set(ref good, value); }

    public DefList<SignDoodad> Signs { get; } = new();
}

/// <summary>
/// The sign table (<c>PropertiesDb+0x4c</c>, <c>ai::properties::SignDoodadTable</c>; properties-data.md §2.10, §3.10),
/// <c>si_addSignDoodadId(good, threshold, doodad)</c> S 0054cc80 → S 005574f0: per good a list of {threshold, doodad}
/// kept sorted by threshold. The registration flag is left out.
/// </summary>
[ModApi]
public class SignTableDef : Def
{
    /// <summary>
    /// One list per good, in the order the goods were first named.
    /// </summary>
    public DefList<SignList> Goods { get; } = new();

    /// <summary>
    /// The sorted insert of S 005574f0. An entry with a threshold equal to an existing one goes after it (the
    /// documents do not say; no shipped good repeats a threshold).
    /// </summary>
    public void Add(Ref<GoodDef>? good, int threshold, Ref<DoodadDef>? doodad)
    {
        ThrowIfFrozen();
        SignList? list = null;
        foreach (var l in Goods)
            if (l.Good is null ? good is null : l.Good.SameTarget(good))
            {
                list = l;
                break;
            }
        if (list is null)
        {
            list = new SignList { Good = good };
            Goods.Add(list);
        }
        int i = 0;
        while (i < list.Signs.Count && list.Signs[i].Threshold <= threshold) i++;
        list.Signs.Insert(i, new SignDoodad(threshold, doodad));
    }

    /// <summary>
    /// <c>SignDoodadTable::GetDoodadId(good, amount)</c> S 00556d70 → S 00556cb0 (§3.10): the doodad of the last entry with
    /// <c>threshold &lt;= amount</c>; null below the first threshold. A good without a list is fatal in the original; here
    /// it throws.
    /// </summary>
    public Ref<DoodadDef>? Lookup(GoodDef? good, int amount)
    {
        foreach (var l in Goods)
            if (ReferenceEquals(l.Good?.Entry?.Definition, good))
            {
                Ref<DoodadDef>? hit = null;
                foreach (var s in l.Signs)
                {
                    if (s.Threshold > amount) break;
                    hit = s.Doodad;
                }
                return hit;
            }
        throw new KeyNotFoundException($"no signs for {good?.ToString() ?? "-1"}");
    }
}
