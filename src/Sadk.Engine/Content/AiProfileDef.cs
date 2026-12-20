using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// A favourite sacrifice of an AI profile with its weight (<c>ai_addFavoritSacrifice</c>, parallel vectors in the
/// original; properties-data.md §2.8).
/// </summary>
[ModApi]
public sealed record FavoriteSacrifice(Ref<SacrificeDef> Sacrifice, int Weight);

/// <summary>
/// <c>AiProperty</c> (0xd0, ctor S 00555e80; properties-data.md §2.8), <c>ai_*</c>: one computer-player profile. The rules that
/// read the fields are in ai-player.md.
/// </summary>
[ModApi]
public class AiProfileDef : Def
{
    string name = "unknown";
    AiMilitaryMode militaryMode = AiMilitaryMode.Normal;
    int maximumSmithies = 100, maximumMints = 100, startFrameProducerCount = 1, constructionTicker = 1;
    bool streetOptimizing = true, routeOptimizing = true, coinArrangement = true, waterStreets = true, allocation = true;

    /// <summary>
    /// <c>ai_setName</c>.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>ai_setMilitaryMode</c>; default <c>Normal</c>.
    /// </summary>
    public AiMilitaryMode MilitaryMode { get => militaryMode; set => Set(ref militaryMode, value); }

    /// <summary>
    /// <c>ai_setMaximumSmithies</c>; default 100.
    /// </summary>
    public int MaximumSmithies { get => maximumSmithies; set => Set(ref maximumSmithies, value); }

    /// <summary>
    /// <c>ai_setMaximumMints</c>; default 100.
    /// </summary>
    public int MaximumMints { get => maximumMints; set => Set(ref maximumMints, value); }

    /// <summary>
    /// <c>ai_enableStreetOptimizing</c>; default true.
    /// </summary>
    public bool StreetOptimizing { get => streetOptimizing; set => Set(ref streetOptimizing, value); }

    /// <summary>
    /// <c>ai_enableRouteOptimizing</c>; default true.
    /// </summary>
    public bool RouteOptimizing { get => routeOptimizing; set => Set(ref routeOptimizing, value); }

    /// <summary>
    /// <c>ai_enableCoinArrangement</c>; default true.
    /// </summary>
    public bool CoinArrangement { get => coinArrangement; set => Set(ref coinArrangement, value); }

    /// <summary>
    /// <c>ai_setStartFrameProducerCount</c>; default 1.
    /// </summary>
    public int StartFrameProducerCount { get => startFrameProducerCount; set => Set(ref startFrameProducerCount, value); }

    /// <summary>
    /// <c>ai_enableWaterStreets</c>; default true.
    /// </summary>
    public bool WaterStreets { get => waterStreets; set => Set(ref waterStreets, value); }

    /// <summary>
    /// <c>ai_enableAllocation</c>; default true.
    /// </summary>
    public bool Allocation { get => allocation; set => Set(ref allocation, value); }

    /// <summary>
    /// <c>ai_setConstructionTicker</c>; default 1.
    /// </summary>
    public int ConstructionTicker { get => constructionTicker; set => Set(ref constructionTicker, value); }

    public AiBattleSection Battle { get; } = new();

    public AiCatapultSection Catapult { get; } = new();

    public AiAttackLimiterSection AttackLimiter { get; } = new();

    public AiSpecialSection Special { get; } = new();

    public AiSacrificeSection Sacrifices { get; } = new();

    /// <summary>
    /// The periods of the computer player's work in ticks (the executable's constants, docs/remake/mod-api.md M1); left out of
    /// the registry checksum while they are the executable's.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public AiPeriodsSection Periods { get; } = new();

    /// <summary>
    /// The times of the needs' build-order stages in game seconds (the executable's constants); left out of the registry
    /// checksum while they are the executable's.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public AiBuildOrderSection BuildOrder { get; } = new();

    /// <summary>
    /// The tasks a mod adds that this profile's computer players run beside the base ones (core.game's <c>AiTaskNames</c>), each
    /// named by its element with its parameters as the profile's preferences (<c>&lt;Tasks&gt;&lt;towers.upgrade every="31"
    /// nearEnemy="12"/&gt;&lt;/Tasks&gt;</c>). A remake addition: none in the original's profiles.
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf(SlotRegistries.AiTask, What = "task", Unknown = "unknown computer player task '{name}'", Unique = true)]
    public UseList Tasks { get; } = new();

    int level;
    string levelText = "";

    /// <summary>
    /// The computer level the match setups offer this profile as, when <see cref="LevelText"/> names it: the number a player
    /// slot stores (<c>MatchSlot.AiLevel</c>, a map's computer level per slot) and the menus' order (<see cref="AiLevels"/>).
    /// core.game's data gives the original's three their levels 0..2 (<c>defs/ai-levels.xml</c>); a mod's profile takes the
    /// next free one (<c>&lt;AiProfile key="master.master" parent="ai_strong" Level="3" LevelText="!CPU Master"/&gt;</c>).
    /// A remake addition: the original chooses the profile by a fixed rule (<c>Game_CreatePlayersFromDescriptor</c>
    /// S 005abb60).
    /// </summary>
    [ModApi(Since = "0.3")]
    [OmitWhenEmpty]
    public int Level { get => level; set => Set(ref level, value); }

    /// <summary>
    /// The text key (or text) the setup screens show for <see cref="Level"/> (<c>!CPU Hard</c>); empty, the default: the
    /// profile is no level, a map script's or a mod's code alone starts it. A remake addition.
    /// </summary>
    [ModApi(Since = "0.3")]
    [OmitWhenEmpty]
    public string LevelText { get => levelText; set => Set(ref levelText, value); }

    /// <summary>
    /// A period is 0 or more (0: the work never runs); the build-order stages' times are numbers.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        Periods.Check(ctx);
        BuildOrder.Check(ctx);
    }
}

/// <summary>
/// The battle evaluation of an AI profile (properties-data.md §2.8).
/// </summary>
[ModApi]
public class AiBattleSection : DefSection
{
    int retreatChance = 50, destroyLostBuildingChance = 50;
    float swordBowRatio = 0.5f;

    /// <summary>
    /// <c>ai_setFactor(ai, battleMode, valueOf, v)</c> → <c>[battleMode * 2 + valueOf]</c> (<c>AI_BattleMode_Attack</c> 0 /
    /// <c>Defense</c> 1; <c>AI_BattleValueOf_Own</c> 0 / <c>Enemy</c> 1; reader S 00555d10); default 0.
    /// </summary>
    public DefList<float> Factors { get; } = new() { 0f, 0f, 0f, 0f };

    /// <summary>
    /// <c>ai_setBattleCalcRatio(ai, a, b, c)</c>; default 0.5, 0.3, 0.2; never set in the data.
    /// </summary>
    public DefList<float> BattleCalcRatio { get; } = new() { 0.5f, 0.3f, 0.2f };

    /// <summary>
    /// <c>ai_setRetreatChance</c>: percent; default 50.
    /// </summary>
    public int RetreatChance { get => retreatChance; set => Set(ref retreatChance, value); }

    /// <summary>
    /// <c>ai_setDestroyLostBuildingChance</c>: percent; default 50.
    /// </summary>
    public int DestroyLostBuildingChance { get => destroyLostBuildingChance; set => Set(ref destroyLostBuildingChance, value); }

    /// <summary>
    /// <c>ai_setSwordBowRatio</c>; default 0.5; never set in the data.
    /// </summary>
    public float SwordBowRatio { get => swordBowRatio; set => Set(ref swordBowRatio, value); }
}

/// <summary>
/// The catapult rules of an AI profile (properties-data.md §2.8).
/// </summary>
[ModApi]
public class AiCatapultSection : DefSection
{
    bool enabled = true;
    float constructRating = 600.0f, enemyThreatFactor = 2.0f, friendThreatFactor = 2.0f, attackFailedFactor = 10.0f,
        buildDecreaseFactor = 1.0f;
    int constructionTime = 3000;

    /// <summary>
    /// <c>ai_enableCatapults</c>; default true.
    /// </summary>
    public bool Enabled { get => enabled; set => Set(ref enabled, value); }

    /// <summary>
    /// <c>ai_setConstructCatapultRating</c>; default 600.
    /// </summary>
    public float ConstructRating { get => constructRating; set => Set(ref constructRating, value); }

    /// <summary>
    /// <c>ai_setCatapultEnemyThreatFactor</c>; default 2.
    /// </summary>
    public float EnemyThreatFactor { get => enemyThreatFactor; set => Set(ref enemyThreatFactor, value); }

    /// <summary>
    /// <c>ai_setCatapultFriendThreatFactor</c>; default 2.
    /// </summary>
    public float FriendThreatFactor { get => friendThreatFactor; set => Set(ref friendThreatFactor, value); }

    /// <summary>
    /// <c>ai_setCatapultAttackFailedFactor</c>; default 10.
    /// </summary>
    public float AttackFailedFactor { get => attackFailedFactor; set => Set(ref attackFailedFactor, value); }

    /// <summary>
    /// <c>ai_setBuildCatapultDecreaseFactor</c>; default 1.
    /// </summary>
    public float BuildDecreaseFactor { get => buildDecreaseFactor; set => Set(ref buildDecreaseFactor, value); }

    /// <summary>
    /// <c>ai_setCatapultConstructionTime</c>: ticks; default 3000.
    /// </summary>
    public int ConstructionTime { get => constructionTime; set => Set(ref constructionTime, value); }
}

/// <summary>
/// The attack limiter of an AI profile (properties-data.md §2.8): all 0 by default.
/// </summary>
[ModApi]
public class AiAttackLimiterSection : DefSection
{
    int delay, delayRandom, attackCount, attackCountRandom;

    /// <summary>
    /// <c>ai_setAttackLimiterDelay</c>: ticks.
    /// </summary>
    public int Delay { get => delay; set => Set(ref delay, value); }

    /// <summary>
    /// <c>ai_setAttackLimiterDelayRandom</c>: ticks.
    /// </summary>
    public int DelayRandom { get => delayRandom; set => Set(ref delayRandom, value); }

    /// <summary>
    /// <c>ai_setAttackLimiterAttackCount</c>.
    /// </summary>
    public int AttackCount { get => attackCount; set => Set(ref attackCount, value); }

    /// <summary>
    /// <c>ai_setAttackLimiterAttackCountRandom</c>.
    /// </summary>
    public int AttackCountRandom { get => attackCountRandom; set => Set(ref attackCountRandom, value); }
}

/// <summary>
/// The five <c>ai_setSpecial*</c> keys (properties-data.md §2.8): registered but never called by the shipped scripts.
/// </summary>
[ModApi]
public class AiSpecialSection : DefSection
{
    float attackMinFactor = 0.1f, attackBestChance = 0.1f, defenseFactor = 0.1f;
    int attackRandomValue = 90, defenseRandomValue = 50;

    /// <summary>
    /// <c>ai_setSpecialAttackMinFactor</c>; default 0.1.
    /// </summary>
    public float AttackMinFactor { get => attackMinFactor; set => Set(ref attackMinFactor, value); }

    /// <summary>
    /// <c>ai_setSpecialAttackRandomValue</c>; default 90.
    /// </summary>
    public int AttackRandomValue { get => attackRandomValue; set => Set(ref attackRandomValue, value); }

    /// <summary>
    /// <c>ai_setSpecialAttackBestChance</c>; default 0.1.
    /// </summary>
    public float AttackBestChance { get => attackBestChance; set => Set(ref attackBestChance, value); }

    /// <summary>
    /// <c>ai_setSpecialDefenseFactor</c>; default 0.1.
    /// </summary>
    public float DefenseFactor { get => defenseFactor; set => Set(ref defenseFactor, value); }

    /// <summary>
    /// <c>ai_setSpecialDefenseRandomValue</c>; default 50.
    /// </summary>
    public int DefenseRandomValue { get => defenseRandomValue; set => Set(ref defenseRandomValue, value); }
}

/// <summary>
/// The sacrifice planning of an AI profile (properties-data.md §2.8).
/// </summary>
[ModApi]
public class AiSacrificeSection : DefSection
{
    float startTime = float.MaxValue;
    int limit = 1;

    /// <summary>
    /// <c>ai_setSacrificesStartTime</c>; default FLT_MAX (never).
    /// </summary>
    public float StartTime { get => startTime; set => Set(ref startTime, value); }

    /// <summary>
    /// <c>ai_setSacrificesLimit</c>; default 1.
    /// </summary>
    public int Limit { get => limit; set => Set(ref limit, value); }

    /// <summary>
    /// <c>ai_addFavoritSacrifice(ai, sacrifice, weight)</c>: plain append; <c>GetFavoriteSacrificeWeight</c> S 00555d60 returns
    /// the weight of the first match or 0.
    /// </summary>
    public DefList<FavoriteSacrifice> Favorites { get; } = new();
}

/// <summary>
/// The periods of a computer player's work in ticks (docs/remake/mod-api.md M1, "defaults as data"): each runs on the player's
/// ticks <c>t</c> with <c>t % period == 0</c> (<c>t</c> the match tick plus five per slot, as the original staggers the players),
/// each default the executable's constant at the address its field names. 0 turns the work off.
/// </summary>
[ModApi(Since = "0.4")]
public class AiPeriodsSection : DefSection
{
    int arrangement = 13, selection = 17, needCreation = 47, sacrifices = 647, expansionTarget = 23, conquered = 1323, lockSmith = 337;
    int arrangements = 643, productionControl = 67, cellFullMarks = 37, cellExpansion = 19, depotCreation = 1423, validator = 5, clearing = 53;
    int militaryCreation = 311, allocation = 53, attackSystem = 141, soldiers = 409, catapults = 5, catapultProduction = 141, weapons = 631;
    int coins = 647, upgrade = 37, casern = 3, attackWatches = 127, limiter = 53, construction = 50, constructionBackoffReset = 600;
    int streets = 7, streetOptimizer = 67, routeOptimizer = 37, forester = 3, ships = 673, sacrificeSite = 389, expansion = 29;
    int shipRoutes = 211, demolition = 41, cellDemolition = 59;

    /// <summary>
    /// The needs' arrangement (<c>NeedsArrangement</c>), a row of <c>Player::Update</c> S 00582af0; default 13.
    /// </summary>
    public int Arrangement { get => arrangement; set => Set(ref arrangement, value); }

    /// <summary>
    /// The selection of the next construction (<c>NeedsConstruction</c>), S 00582af0; default 17.
    /// </summary>
    public int Selection { get => selection; set => Set(ref selection, value); }

    /// <summary>
    /// The needs' creation (the build order, <see cref="AiBuildOrderSection"/>), S 00582af0; default 47.
    /// </summary>
    public int NeedCreation { get => needCreation; set => Set(ref needCreation, value); }

    /// <summary>
    /// The sacrifice manager, S 00582af0; default 647.
    /// </summary>
    public int Sacrifices { get => sacrifices; set => Set(ref sacrifices, value); }

    /// <summary>
    /// The resource system's expansion target, S 00582af0; default 23.
    /// </summary>
    public int ExpansionTarget { get => expansionTarget; set => Set(ref expansionTarget, value); }

    /// <summary>
    /// The conquered continents' rebuild (<c>ConqueredContinents::Rebuild</c> S 0058b600), S 00582af0; default 1323.
    /// </summary>
    public int Conquered { get => conquered; set => Set(ref conquered, value); }

    /// <summary>
    /// The lock smith, S 00582af0; default 337.
    /// </summary>
    public int LockSmith { get => lockSmith; set => Set(ref lockSmith, value); }

    /// <summary>
    /// The food and goods arrangements, S 00582af0; default 643.
    /// </summary>
    public int Arrangements { get => arrangements; set => Set(ref arrangements, value); }

    /// <summary>
    /// The production control, S 00582af0; default 67.
    /// </summary>
    public int ProductionControl { get => productionControl; set => Set(ref productionControl, value); }

    /// <summary>
    /// The cells' full marks expiring, <c>CellSystem::Update</c> S 0058aac0; default 37.
    /// </summary>
    public int CellFullMarks { get => cellFullMarks; set => Set(ref cellFullMarks, value); }

    /// <summary>
    /// The cells' expansion, S 0058aac0; default 19.
    /// </summary>
    public int CellExpansion { get => cellExpansion; set => Set(ref cellExpansion, value); }

    /// <summary>
    /// The cells' depot creation, S 0058aac0; default 1423.
    /// </summary>
    public int DepotCreation { get => depotCreation; set => Set(ref depotCreation, value); }

    /// <summary>
    /// The cells' validator, S 0058aac0; default 5.
    /// </summary>
    public int Validator { get => validator; set => Set(ref validator, value); }

    /// <summary>
    /// The cells' clearing, S 0058aac0; default 53.
    /// </summary>
    public int Clearing { get => clearing; set => Set(ref clearing, value); }

    /// <summary>
    /// The military building creation, the military system's update S 00585380; default 311.
    /// </summary>
    public int MilitaryCreation { get => militaryCreation; set => Set(ref militaryCreation, value); }

    /// <summary>
    /// The military settings (allocation), S 00585380; default 53.
    /// </summary>
    public int Allocation { get => allocation; set => Set(ref allocation, value); }

    /// <summary>
    /// The attack system, S 00585380; default 141.
    /// </summary>
    public int AttackSystem { get => attackSystem; set => Set(ref attackSystem, value); }

    /// <summary>
    /// The soldier management, S 00585380; default 409.
    /// </summary>
    public int Soldiers { get => soldiers; set => Set(ref soldiers, value); }

    /// <summary>
    /// The catapults, S 00585380; default 5.
    /// </summary>
    public int Catapults { get => catapults; set => Set(ref catapults, value); }

    /// <summary>
    /// The catapult production switch, S 00585380; default 141.
    /// </summary>
    public int CatapultProduction { get => catapultProduction; set => Set(ref catapultProduction, value); }

    /// <summary>
    /// The weapon production, S 00585380; default 631.
    /// </summary>
    public int Weapons { get => weapons; set => Set(ref weapons, value); }

    /// <summary>
    /// The coin production, S 00585380; default 647.
    /// </summary>
    public int Coins { get => coins; set => Set(ref coins, value); }

    /// <summary>
    /// The military upgrade, S 00585380; default 37.
    /// </summary>
    public int Upgrade { get => upgrade; set => Set(ref upgrade, value); }

    /// <summary>
    /// The casern, S 00585380; default 3.
    /// </summary>
    public int Casern { get => casern; set => Set(ref casern, value); }

    /// <summary>
    /// The attack watches, S 00585380; default 127.
    /// </summary>
    public int AttackWatches { get => attackWatches; set => Set(ref attackWatches, value); }

    /// <summary>
    /// The military limiter, S 00585380; default 53.
    /// </summary>
    public int Limiter { get => limiter; set => Set(ref limiter, value); }

    /// <summary>
    /// The construction system's building step, its update S 00592210; default 50.
    /// </summary>
    public int Construction { get => construction; set => Set(ref construction, value); }

    /// <summary>
    /// The construction system's back-off reset, S 00592210; default 600.
    /// </summary>
    public int ConstructionBackoffReset { get => constructionBackoffReset; set => Set(ref constructionBackoffReset, value); }

    /// <summary>
    /// The street construction, S 00592210; default 7.
    /// </summary>
    public int Streets { get => streets; set => Set(ref streets, value); }

    /// <summary>
    /// The street optimiser, S 00592210; default 67.
    /// </summary>
    public int StreetOptimizer { get => streetOptimizer; set => Set(ref streetOptimizer, value); }

    /// <summary>
    /// The route optimiser, S 00592210; default 37.
    /// </summary>
    public int RouteOptimizer { get => routeOptimizer; set => Set(ref routeOptimizer, value); }

    /// <summary>
    /// The forester construction, S 00592210; default 3.
    /// </summary>
    public int Forester { get => forester; set => Set(ref forester, value); }

    /// <summary>
    /// The ship construction, S 00592210; default 673.
    /// </summary>
    public int Ships { get => ships; set => Set(ref ships, value); }

    /// <summary>
    /// The sacrifice site construction, S 00592210; default 389.
    /// </summary>
    public int SacrificeSite { get => sacrificeSite; set => Set(ref sacrificeSite, value); }

    /// <summary>
    /// The expansion system, its update S 00590fd0; default 29.
    /// </summary>
    public int Expansion { get => expansion; set => Set(ref expansion, value); }

    /// <summary>
    /// The expedition's ship routes, S 00590fd0; default 211.
    /// </summary>
    public int ShipRoutes { get => shipRoutes; set => Set(ref shipRoutes, value); }

    /// <summary>
    /// The destruction system's demolition of one building, its update S 0058de80; default 41.
    /// </summary>
    public int Demolition { get => demolition; set => Set(ref demolition, value); }

    /// <summary>
    /// The destruction system's pass over the cells (on a tick the demolition did not take), S 0058de80; default 59.
    /// </summary>
    public int CellDemolition { get => cellDemolition; set => Set(ref cellDemolition, value); }

    internal void Check(ValidationContext ctx)
    {
        foreach (var (name, value) in new[] { (nameof(Arrangement), Arrangement), (nameof(Selection), Selection), (nameof(NeedCreation), NeedCreation), (nameof(Sacrifices), Sacrifices), (nameof(ExpansionTarget), ExpansionTarget), (nameof(Conquered), Conquered), (nameof(LockSmith), LockSmith), (nameof(Arrangements), Arrangements), (nameof(ProductionControl), ProductionControl), (nameof(CellFullMarks), CellFullMarks), (nameof(CellExpansion), CellExpansion), (nameof(DepotCreation), DepotCreation), (nameof(Validator), Validator), (nameof(Clearing), Clearing), (nameof(MilitaryCreation), MilitaryCreation), (nameof(Allocation), Allocation), (nameof(AttackSystem), AttackSystem), (nameof(Soldiers), Soldiers), (nameof(Catapults), Catapults), (nameof(CatapultProduction), CatapultProduction), (nameof(Weapons), Weapons), (nameof(Coins), Coins), (nameof(Upgrade), Upgrade), (nameof(Casern), Casern), (nameof(AttackWatches), AttackWatches), (nameof(Limiter), Limiter), (nameof(Construction), Construction), (nameof(ConstructionBackoffReset), ConstructionBackoffReset), (nameof(Streets), Streets), (nameof(StreetOptimizer), StreetOptimizer), (nameof(RouteOptimizer), RouteOptimizer), (nameof(Forester), Forester), (nameof(Ships), Ships), (nameof(SacrificeSite), SacrificeSite), (nameof(Expansion), Expansion), (nameof(ShipRoutes), ShipRoutes), (nameof(Demolition), Demolition), (nameof(CellDemolition), CellDemolition) })
            if (value < 0) ctx.Error($"Periods.{name} is {value}: it must be 0 or more");
    }
}

/// <summary>
/// The needs' build-order stages of a computer player (<c>NeedCreation::Update</c> S 0058d370, docs/remake/mod-api.md M1): the
/// game seconds after which a stage's needs are added. Stage 1 (the construction goods) comes at the first update after the
/// start; stage 2 (the soldiers' inputs and the casern) after <see cref="SecondStageAfter"/> once every construction good is
/// produced; stage 3 (the second carrier's inputs) at <see cref="ThirdStageAfter"/>; stage 4 (the coins) after
/// <see cref="FourthStageAfter"/>; the construction goods are restocked after <see cref="RestockPeriod"/>, then after each
/// doubling of it.
/// </summary>
[ModApi(Since = "0.4")]
public class AiBuildOrderSection : DefSection
{
    float secondStageAfter = 300f, thirdStageAfter = 800f, fourthStageAfter = 1200f, restockPeriod = 600f;

    /// <summary>
    /// Stage 2 comes when the game time is above this (S 0058d370); default 300.
    /// </summary>
    public float SecondStageAfter { get => secondStageAfter; set => Set(ref secondStageAfter, value); }

    /// <summary>
    /// Stage 3 comes when the game time reaches this (S 0058d370); default 800.
    /// </summary>
    public float ThirdStageAfter { get => thirdStageAfter; set => Set(ref thirdStageAfter, value); }

    /// <summary>
    /// Stage 4 comes when the game time is above this (S 0058d370); default 1200.
    /// </summary>
    public float FourthStageAfter { get => fourthStageAfter; set => Set(ref fourthStageAfter, value); }

    /// <summary>
    /// The first restock of the construction goods comes when the game time is above this, each next one above twice the last
    /// (S 0058d370: <c>PeriodMultiplier · 600 &lt; now</c>); default 600, 0 or more.
    /// </summary>
    public float RestockPeriod { get => restockPeriod; set => Set(ref restockPeriod, value); }

    internal void Check(ValidationContext ctx)
    {
        foreach (var (name, value) in new[] { (nameof(SecondStageAfter), SecondStageAfter), (nameof(ThirdStageAfter), ThirdStageAfter),
            (nameof(FourthStageAfter), FourthStageAfter) })
            if (float.IsNaN(value)) ctx.Error($"BuildOrder.{name} is not a number");
        if (!(RestockPeriod >= 0f)) ctx.Error($"BuildOrder.RestockPeriod is {RestockPeriod}: it must be 0 or more");
    }
}
