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
public class AiProfileDef : Def, ISetupChoice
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
    /// The priorities and radii of the construction requests the computer player's modules make (the executable's constants);
    /// left out of the registry checksum while they are the executable's.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public AiOrdersSection Orders { get; } = new();

    /// <summary>
    /// The stock limits, distances, counts and search bounds inside the computer player's tasks (the executable's constants);
    /// left out of the registry checksum while they are the executable's.
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenDefault]
    public AiLimitsSection Limits { get; } = new();

    /// <summary>
    /// The tasks a mod adds that this profile's computer players run beside the base ones (core.game's <c>AiTaskNames</c>), each
    /// named by its element with its parameters as the profile's preferences (<c>&lt;Tasks&gt;&lt;towers.upgrade every="31"
    /// nearEnemy="12"/&gt;&lt;/Tasks&gt;</c>). A remake addition: none in the original's profiles.
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf(SlotRegistries.AiTask, What = "task", Unknown = "unknown computer player task '{name}'", Unique = true)]
    public UseList Tasks { get; } = new();

    /// <summary>
    /// The order owners a mod adds that this profile's computer players poll for construction requests after the base game's
    /// nine (core.game's <c>AiOrderOwnerNames</c>, <c>IAiOrderOwner</c>), in this order (<c>&lt;OrderOwners&gt;&lt;frontier.towers/&gt;&lt;/OrderOwners&gt;</c>).
    /// A remake addition: the original registers its nine modules alone (<c>Player::Activate</c> S 00582870).
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenEmpty]
    [SlotOf(SlotRegistries.AiOrderOwner, What = "order owner", Unknown = "unknown computer player order owner '{name}'", Unique = true)]
    public UseList OrderOwners { get; } = new();

    int level;
    string levelText = "";

    /// <summary>
    /// The computer level the match setups offer this profile as, when <see cref="LevelText"/> names it: the number a player
    /// slot stores (<c>MatchSlot.AiLevel</c>, a map's computer level per slot) and the menus' order (<see cref="AiLevels"/>).
    /// core.game's data gives the original's three their levels 0..2 (<c>defs/ai-levels.xml</c>); a mod's profile takes the
    /// next free one (<c>&lt;AiProfile key="master.master" parent="ai_strong" Level="3" LevelText="!CPU Master"/&gt;</c>).
    /// <para>
    /// A profile that is no level (no <see cref="LevelText"/>) and that a set-up's difficulty list offers (<see cref="Offered"/>)
    /// gives a seat that chooses it this level where the set-ups offer it (its computer player's name and avatar, and the
    /// level's profile should the profile be missing later; 0, the default, the lowest of core.game's); a level they do not
    /// offer leaves the seat the level it had.
    /// </para>
    /// A remake addition: the original chooses the profile by a fixed rule (<c>Game_CreatePlayersFromDescriptor</c>
    /// S 005abb60).
    /// </summary>
    [ModApi(Since = "0.3")]
    [OmitWhenEmpty]
    public int Level { get => level; set => Set(ref level, value); }

    /// <summary>
    /// The text key (or text) the setup screens show for <see cref="Level"/> (core.game's <c>!core.game.ai.hard</c>); empty, the default: the
    /// profile is no level, a map script's or a mod's code alone starts it. A remake addition.
    /// </summary>
    [ModApi(Since = "0.3")]
    [OmitWhenEmpty]
    public string LevelText { get => levelText; set => Set(ref levelText, value); }

    string title = "";
    bool offered = true;

    /// <summary>
    /// The text key (or text) the set-ups show for the profile where a computer seat's difficulty is chosen (the levels, then
    /// every other offered profile: core.game's slot setting <c>core.game.aiProfile</c>, <see cref="ISetupChoice"/>); empty, the
    /// default: its <see cref="LevelText"/> where it is a level, else its <see cref="Name"/> (<c>ai_setName</c>). A remake
    /// addition: the original offers no such choice.
    /// </summary>
    [ModApi(Since = "0.4")]
    [Presentation]
    public string Title { get => title; set => Set(ref title, value); }

    /// <summary>
    /// Whether the set-ups offer the profile as a computer seat's choice (<see cref="ISetupChoice.Offered"/>): its difficulty list
    /// and the host's check of a room's seat; true, the default: every profile the data defines. core.game withdraws the
    /// campaign's three, each started by one campaign map's script (<c>defs/ai-levels.xml</c>); a mod withdraws a helper profile
    /// its map scripts start (<c>&lt;Update kind="aiProfile" key="mymod.scripted" Offered="false"/&gt;</c>). A profile not offered
    /// is still a value a map script (<c>logic.ai_enable</c>) or a mod's code names, and a world plays it where a set-up holds
    /// it. A remake addition.
    /// </summary>
    [ModApi(Since = "0.4")]
    [Presentation]
    public bool Offered { get => offered; set => Set(ref offered, value); }

    /// <summary>
    /// <see cref="Title"/>, else <see cref="LevelText"/>, else <see cref="Name"/>.
    /// </summary>
    [RegistryIgnore]
    string ISetupChoice.ChoiceTitle => title.Length > 0 ? title : levelText.Length > 0 ? levelText : name;

    /// <summary>
    /// A period is 0 or more (0: the work never runs); the build-order stages' times are numbers.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        Periods.Check(ctx);
        BuildOrder.Check(ctx);
        Orders.Check(ctx);
        Limits.Check(ctx);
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

/// <summary>
/// The construction requests of a computer player's order owners (docs/remake/mod-api.md M1, "defaults as data"): the priority
/// each module's request carries (a request scores <c>(now − timestamp) · priority</c>, <c>ConsiderNeedRequest</c> S 00592070:
/// 0 never wins) and the radius of a request by position; each default the executable's constant at the address its field
/// names.
/// </summary>
[ModApi(Since = "0.4")]
public class AiOrdersSection : DefSection
{
    int depotPriority = 15, clearingPriority = 10, foresterPriority = 50, shipyardPriority = 10, shipyardRadius = 16;
    int needsPriority = 10, catapultPriority = 20, catapultRadius = 8, casernPriority = 30, militaryPriority = 20;
    int militaryTargetRadius = 12, militaryFreeRadius = 20;

    /// <summary>
    /// A cell's depot (<c>CellDepotCreation::Update</c> S 0059e4c0); default 15.
    /// </summary>
    public int DepotPriority { get => depotPriority; set => Set(ref depotPriority, value); }

    /// <summary>
    /// A cell's woodcutter or stone gatherer (<c>CellClearing::Update</c> S 0059d500); default 10.
    /// </summary>
    public int ClearingPriority { get => clearingPriority; set => Set(ref clearingPriority, value); }

    /// <summary>
    /// A cell's forester (<c>ForesterConstruction::Update</c> S 005a41d0); default 50.
    /// </summary>
    public int ForesterPriority { get => foresterPriority; set => Set(ref foresterPriority, value); }

    /// <summary>
    /// A shipyard at a harbour (<c>ShipConstruction</c> S 005a5d00); default 10.
    /// </summary>
    public int ShipyardPriority { get => shipyardPriority; set => Set(ref shipyardPriority, value); }

    /// <summary>
    /// The radius around the harbour flag a shipyard is sought in (S 005a5d00, constant 0x10); default 16.
    /// </summary>
    public int ShipyardRadius { get => shipyardRadius; set => Set(ref shipyardRadius, value); }

    /// <summary>
    /// The producer of a need in its cell (<c>NeedsConstruction::TryStartRequest</c> S 00593070); default 10.
    /// </summary>
    public int NeedsPriority { get => needsPriority; set => Set(ref needsPriority, value); }

    /// <summary>
    /// The catapult building (<c>InitAtPos(…, 8, type, 0x14)</c> at S 00599220); default 20.
    /// </summary>
    public int CatapultPriority { get => catapultPriority; set => Set(ref catapultPriority, value); }

    /// <summary>
    /// The radius around the best low-res cell the catapult building is sought in (S 00599220); default 8.
    /// </summary>
    public int CatapultRadius { get => catapultRadius; set => Set(ref catapultRadius, value); }

    /// <summary>
    /// The casern (<c>InitAtCell(…, 0x1e)</c> at <c>NAI::Casern::UpdateBestPosition</c> S 00598110); default 30.
    /// </summary>
    public int CasernPriority { get => casernPriority; set => Set(ref casernPriority, value); }

    /// <summary>
    /// A military building of the expansion (<c>MilitaryBuildingCreation</c>, <c>PUSH 0x14</c> at S 0059ad37, S 0059a0fd,
    /// S 0059a129); default 20.
    /// </summary>
    public int MilitaryPriority { get => militaryPriority; set => Set(ref militaryPriority, value); }

    /// <summary>
    /// The radius of a military site found towards the expansion's target (<c>MilitaryBuildingCreation::Update</c> S 0059abb0,
    /// <c>PUSH 0xc</c> at S 0059ad64); default 12. A radius of 16 makes the request a cell order (<c>IssueConstructionOrder</c>
    /// S 0059a0b0 compares with 16).
    /// </summary>
    public int MilitaryTargetRadius { get => militaryTargetRadius; set => Set(ref militaryTargetRadius, value); }

    /// <summary>
    /// The radius of a military site found without a target (S 0059abb0, <c>PUSH 0x14</c> at S 0059acfd); default 20; 16 makes
    /// a cell order as for <see cref="MilitaryTargetRadius"/>.
    /// </summary>
    public int MilitaryFreeRadius { get => militaryFreeRadius; set => Set(ref militaryFreeRadius, value); }

    internal void Check(ValidationContext ctx)
    {
        foreach (var (name, value) in new[] { (nameof(DepotPriority), DepotPriority), (nameof(ClearingPriority), ClearingPriority),
            (nameof(ForesterPriority), ForesterPriority), (nameof(ShipyardPriority), ShipyardPriority), (nameof(ShipyardRadius), ShipyardRadius),
            (nameof(NeedsPriority), NeedsPriority), (nameof(CatapultPriority), CatapultPriority), (nameof(CatapultRadius), CatapultRadius),
            (nameof(CasernPriority), CasernPriority), (nameof(MilitaryPriority), MilitaryPriority),
            (nameof(MilitaryTargetRadius), MilitaryTargetRadius), (nameof(MilitaryFreeRadius), MilitaryFreeRadius) })
            if (value < 0) ctx.Error($"Orders.{name} is {value}: it must be 0 or more");
    }
}

/// <summary>
/// The limits inside a computer player's tasks (docs/remake/mod-api.md M1, "defaults as data"): the stocks its modules wait
/// for, the counts and distances they compare with and the bounds of its searches; each default the executable's constant at
/// the address its field names. The weights of its scoring formulas stay in the formulas' code.
/// </summary>
[ModApi(Since = "0.4")]
public class AiLimitsSection : DefSection
{
    int toolStock = 10, stockMargin = 40, freeToolStock = 20, cellNeeds = 19, clearingProducers = 2, clearingAmountPerProducer = 5;
    int clearingTimberExtra = 5, foresterStock = 40, foresterLowAmount = 10, foresterHighAmount = 40, trainingMargin = 20;
    int casernSpacing = 25, casernEnemyDistance = 48, siteSearchDistance = 8, siteSearchSteps = 10, flagSearchRadius = 10;
    int streetRetries = 5, inputStock = 6, stoneMineStock = 5, mineStock = 4, frontLineDistance = 36, balanceSpread = 40;
    int productionLimit = 40, productionLimitPerTerritory = 60, productionTerritoryUnit = 9216, militaryCooldown = 3;
    float militaryThreatLimit = 40.0f, fullMarkSeconds = 600.0f;
    int allocationPause = 50, attackNearDistance = 16, soldierQuotaTerritory = 48, productivityPercent = 90, farmSpacing = 4;
    int supplierDistance = 15, territorySpacing = 5, territoryNoGainDistance = 6, depotSiteSpacing = 11, casernSiteSpacing = 11;
    float productionStepSeconds = 600.0f, attackWeakRatio = 0.25f, safeAttackWeakRatio = 0.5f, retreatRatio = 0.5f, exchangeStock = 5.0f;

    /// <summary>
    /// The worker tools in stock the cells' clearing, the catapults and the casern need before they order anything
    /// (<c>NAI_IsCountBelow10</c> S 00582f00, from S 0059d500, S 00599220, S 00598110); default 10.
    /// </summary>
    public int ToolStock { get => toolStock; set => Set(ref toolStock, value); }

    /// <summary>
    /// What a good's stock must reach above a caller's margin to count as stocked (<c>Player::IsGoodStockBelowMargin</c>
    /// S 005824d0: <c>margin + 0x28</c>, halved while a cell holds a producer of the good); default 40.
    /// </summary>
    public int StockMargin { get => stockMargin; set => Set(ref stockMargin, value); }

    /// <summary>
    /// The tool stock below which the lock smith makes its tool need and keeps the tool producer on (S 0058d130, constant
    /// 0x14); default 20.
    /// </summary>
    public int FreeToolStock { get => freeToolStock; set => Set(ref freeToolStock, value); }

    /// <summary>
    /// The needs a cell takes beyond which only needs with fields join it (<c>Cell::CanAcceptNeed</c> S 00594a20: more than 19
    /// refused); default 19.
    /// </summary>
    public int CellNeeds { get => cellNeeds; set => Set(ref cellNeeds, value); }

    /// <summary>
    /// The producers of a resource a cell may have before the clearing orders no more (<c>CellClearing::Update</c> S 0059d500:
    /// <c>n &lt; 2</c>); default 2.
    /// </summary>
    public int ClearingProducers { get => clearingProducers; set => Set(ref clearingProducers, value); }

    /// <summary>
    /// The resource amount each producer in the cell takes before the clearing orders another (S 0059d500: <c>A &gt; 5n</c>);
    /// default 5.
    /// </summary>
    public int ClearingAmountPerProducer { get => clearingAmountPerProducer; set => Set(ref clearingAmountPerProducer, value); }

    /// <summary>
    /// The amount beyond that a woodcutter needs, the stone gatherer coming first (S 0059d500: <c>A &gt; 5n + 5</c>); default 5.
    /// </summary>
    public int ClearingTimberExtra { get => clearingTimberExtra; set => Set(ref clearingTimberExtra, value); }

    /// <summary>
    /// The stock of the forester's frame good and its input together from which the foresters' amount is low
    /// (<c>ForesterConstruction::Update</c> S 005a41d0: <c>39 &lt; sum</c>); default 40.
    /// </summary>
    public int ForesterStock { get => foresterStock; set => Set(ref foresterStock, value); }

    /// <summary>
    /// The cell's amount of wood below which a forester is ordered and above which its foresters stop, while the stock reaches
    /// <see cref="ForesterStock"/> (S 005a41d0); default 10.
    /// </summary>
    public int ForesterLowAmount { get => foresterLowAmount; set => Set(ref foresterLowAmount, value); }

    /// <summary>
    /// The same amount while the stock is below <see cref="ForesterStock"/> (S 005a41d0); default 40.
    /// </summary>
    public int ForesterHighAmount { get => foresterHighAmount; set => Set(ref foresterHighAmount, value); }

    /// <summary>
    /// The margin a switched-off training slot's inputs need beyond <see cref="StockMargin"/> before the slot trains again
    /// (<c>NAI::SoldierCreation::ShouldEnableSlot</c> S 00599780; a slot that is on needs none); default 20.
    /// </summary>
    public int TrainingMargin { get => trainingMargin; set => Set(ref trainingMargin, value); }

    /// <summary>
    /// The distance from the player's other caserns within which a cell gets no casern (<c>NAI::Casern::ScorePosition</c>
    /// S 00597ea0); default 25.
    /// </summary>
    public int CasernSpacing { get => casernSpacing; set => Set(ref casernSpacing, value); }

    /// <summary>
    /// The distance of the enemy military beyond which a cell's casern score is halved (S 00597ea0); default 48.
    /// </summary>
    public int CasernEnemyDistance { get => casernEnemyDistance; set => Set(ref casernEnemyDistance, value); }

    /// <summary>
    /// How far from its cell's centre a cell order's site may be (<c>SearchConstructionPlace</c> S 005a9010); default 8.
    /// </summary>
    public int SiteSearchDistance { get => siteSearchDistance; set => Set(ref siteSearchDistance, value); }

    /// <summary>
    /// The candidates the site search looks at per step (S 005a91e0); default 10, at least 1.
    /// </summary>
    public int SiteSearchSteps { get => siteSearchSteps; set => Set(ref siteSearchSteps, value); }

    /// <summary>
    /// How far a street's search for a flag to connect to walks (<c>AiFlagSearchQuery::CanExpandCell</c> S 005a94e0); default 10.
    /// </summary>
    public int FlagSearchRadius { get => flagSearchRadius; set => Set(ref flagSearchRadius, value); }

    /// <summary>
    /// The retries of a street before its construction moves on (<c>StreetConstruction::RetryOrAdvanceStep</c> S 005a2950: past
    /// 5); default 5.
    /// </summary>
    public int StreetRetries { get => streetRetries; set => Set(ref streetRetries, value); }

    /// <summary>
    /// The stock of an input no cell produces that counts as supplied (<c>NeedsArrangement::AreInputsSupplied</c> S 00593aa0,
    /// <c>TryQueueMissingInput</c> S 00593b50); default 6.
    /// </summary>
    public int InputStock { get => inputStock; set => Set(ref inputStock, value); }

    /// <summary>
    /// The stock of the stone mine's product below which the food goes to it first (<c>FoodArrangement::Update</c> S 0058ced0);
    /// default 5.
    /// </summary>
    public int StoneMineStock { get => stoneMineStock; set => Set(ref stoneMineStock, value); }

    /// <summary>
    /// The stock of a mine's good above which its food weight is lowest (<c>FoodArrangement::UpdateProducerPriority</c>
    /// S 0058ccd0); default 4.
    /// </summary>
    public int MineStock { get => mineStock; set => Set(ref mineStock, value); }

    /// <summary>
    /// The enemy distance within which a depot is on the front line (<c>GoodsArrangement</c> S 0058c7e0, constant 0x24); default
    /// 36.
    /// </summary>
    public int FrontLineDistance { get => frontLineDistance; set => Set(ref frontLineDistance, value); }

    /// <summary>
    /// The stock spread between depots above which a good is balanced (S 0058c600, constant 0x28); default 40.
    /// </summary>
    public int BalanceSpread { get => balanceSpread; set => Set(ref balanceSpread, value); }

    /// <summary>
    /// The production control's stock limit without territory (<c>ProductionControl::IsStockBelowLimit</c> S 0058b9e0:
    /// <c>territory · 60 / 9216 + 40</c>, constant 0x28); default 40.
    /// </summary>
    public int ProductionLimit { get => productionLimit; set => Set(ref productionLimit, value); }

    /// <summary>
    /// What each <see cref="ProductionTerritoryUnit"/> of territory adds to the limit (S 0058b9e0, constant 0x3c); default 60.
    /// </summary>
    public int ProductionLimitPerTerritory { get => productionLimitPerTerritory; set => Set(ref productionLimitPerTerritory, value); }

    /// <summary>
    /// The territory in cells that adds <see cref="ProductionLimitPerTerritory"/> (S 0058b9e0, constant 0x2400); default 9216,
    /// above 0.
    /// </summary>
    public int ProductionTerritoryUnit { get => productionTerritoryUnit; set => Set(ref productionTerritoryUnit, value); }

    /// <summary>
    /// The military building creation's pause after a placement, in its updates (<c>MilitaryBuildingCreation::OnPlaced</c>
    /// S 0059a1b0); default 3.
    /// </summary>
    public int MilitaryCooldown { get => militaryCooldown; set => Set(ref militaryCooldown, value); }

    /// <summary>
    /// The enemy-minus-allied threat from which a low-res cell is no military site (<c>LowResSiteQuery::ScoreCell</c> S 005a8cc0,
    /// the float at S 007e2a4c); default 40.
    /// </summary>
    public float MilitaryThreatLimit { get => militaryThreatLimit; set => Set(ref militaryThreatLimit, value); }

    /// <summary>
    /// The game seconds a cell's "full" mark for a good lasts per time it expired before (<c>CellFull</c> expiry S 005a6430:
    /// <c>expireCount · 600</c>); default 600.
    /// </summary>
    public float FullMarkSeconds { get => fullMarkSeconds; set => Set(ref fullMarkSeconds, value); }

    /// <summary>
    /// The military allocation's pause after a change, in its calls (<c>MOV [ESI+0xc], 0x32</c> at S 00599df1, S 00599ebd);
    /// default 50.
    /// </summary>
    public int AllocationPause { get => allocationPause; set => Set(ref allocationPause, value); }

    /// <summary>
    /// The hex distance below which a position is near an attack slot's target (<c>AttackExecution::IsNearAnySlotCell</c>
    /// S 005a07b0: <c>CMP EAX,0x10; JL</c> at S 005a07ce); default 16.
    /// </summary>
    public int AttackNearDistance { get => attackNearDistance; set => Set(ref attackNearDistance, value); }

    /// <summary>
    /// The game seconds per added need before the weapon and coin productions add the next (<c>FMUL [0x007ea018]</c>, S 00598950,
    /// S 00598640); default 600.
    /// </summary>
    public float ProductionStepSeconds { get => productionStepSeconds; set => Set(ref productionStepSeconds, value); }

    /// <summary>
    /// The territory cells per stocked soldier the weapon production wants before it adds a weapon need with less than full
    /// productivity (<c>trunc(territory / 48)</c>, <c>NAI::WeaponProduction::Update</c> S 00598950); default 48, at least 1.
    /// </summary>
    public int SoldierQuotaTerritory { get => soldierQuotaTerritory; set => Set(ref soldierQuotaTerritory, value); }

    /// <summary>
    /// The mean productivity, in percent, at which the weapon and coin productions add their second need (the double 0.9 of
    /// S 00598950 and S 00598640); default 90.
    /// </summary>
    public int ProductivityPercent { get => productivityPercent; set => Set(ref productivityPercent, value); }

    /// <summary>
    /// The site score's spacing from the nearest farm of the tribe's first farm type (<c>ScoreSite</c> S 00534830 step 11: within
    /// 4, 3 for a planter; a site closer than half of it scores 0, a farther one a fifth); default 4.
    /// </summary>
    public int FarmSpacing { get => farmSpacing; set => Set(ref farmSpacing, value); }

    /// <summary>
    /// The distance from the nearest supplier at which an input's part of a site's score falls to its floor of 1
    /// (<c>ScoreSupplierProximity</c> S 00532640: <c>max(1, 15 − distance)</c>); default 15.
    /// </summary>
    public int SupplierDistance { get => supplierDistance; set => Set(ref supplierDistance, value); }

    /// <summary>
    /// The distance from an own territory building below which a territory site scores 0 (<c>ScoreTerritoryGain</c>
    /// S 005345d0); default 5.
    /// </summary>
    public int TerritorySpacing { get => territorySpacing; set => Set(ref territorySpacing, value); }

    /// <summary>
    /// The distance from an own territory building below which a territory site that gains no cell scores 0 (S 005345d0);
    /// default 6.
    /// </summary>
    public int TerritoryNoGainDistance { get => territoryNoGainDistance; set => Set(ref territoryNoGainDistance, value); }

    /// <summary>
    /// The distance from an own depot below which a depot site scores 0 (<c>ScoreSpacingFromOwnStockBuildings</c> S 00533760);
    /// default 11.
    /// </summary>
    public int DepotSiteSpacing { get => depotSiteSpacing; set => Set(ref depotSiteSpacing, value); }

    /// <summary>
    /// The distance from an own casern-list building (no depot) below which a casern site scores 0
    /// (<c>ScoreEnemyMilitaryDistance</c> S 00534230); default 11.
    /// </summary>
    public int CasernSiteSpacing { get => casernSiteSpacing; set => Set(ref casernSiteSpacing, value); }

    /// <summary>
    /// The strength ratio below which a candidate is too weak to attack (<c>AttackExecution::Update</c> S 005a0dd0, the base
    /// game's <c>ai.attack</c>); default 0.25.
    /// </summary>
    public float AttackWeakRatio { get => attackWeakRatio; set => Set(ref attackWeakRatio, value); }

    /// <summary>
    /// The same in the Safe military mode (S 005a0dd0); default 0.5.
    /// </summary>
    public float SafeAttackWeakRatio { get => safeAttackWeakRatio; set => Set(ref safeAttackWeakRatio, value); }

    /// <summary>
    /// The live strength ratio of the computer player's side in a watched fight below which it draws for a retreat or for the
    /// lost building's destruction (<c>AiAttackWatch_Evaluate</c> S 0059b2f0); default 0.5.
    /// </summary>
    public float RetreatRatio { get => retreatRatio; set => Set(ref retreatRatio, value); }

    /// <summary>
    /// The stock of the good an exchange sacrifice gives below which the exchange pays (<c>AiSacrificeState::ScoreSacrifice</c>
    /// S 0059cbc0: <c>5 − stock</c> plus the smallest stock per cost, chosen when above 0); default 5.
    /// </summary>
    public float ExchangeStock { get => exchangeStock; set => Set(ref exchangeStock, value); }

    internal void Check(ValidationContext ctx)
    {
        foreach (var (name, value) in new[] { (nameof(ToolStock), ToolStock), (nameof(StockMargin), StockMargin),
            (nameof(FreeToolStock), FreeToolStock), (nameof(CellNeeds), CellNeeds), (nameof(ClearingProducers), ClearingProducers),
            (nameof(ClearingAmountPerProducer), ClearingAmountPerProducer), (nameof(ClearingTimberExtra), ClearingTimberExtra),
            (nameof(ForesterStock), ForesterStock), (nameof(ForesterLowAmount), ForesterLowAmount), (nameof(ForesterHighAmount), ForesterHighAmount),
            (nameof(TrainingMargin), TrainingMargin), (nameof(CasernSpacing), CasernSpacing), (nameof(CasernEnemyDistance), CasernEnemyDistance),
            (nameof(SiteSearchDistance), SiteSearchDistance), (nameof(FlagSearchRadius), FlagSearchRadius), (nameof(StreetRetries), StreetRetries),
            (nameof(InputStock), InputStock), (nameof(StoneMineStock), StoneMineStock), (nameof(MineStock), MineStock),
            (nameof(FrontLineDistance), FrontLineDistance), (nameof(BalanceSpread), BalanceSpread), (nameof(ProductionLimit), ProductionLimit),
            (nameof(ProductionLimitPerTerritory), ProductionLimitPerTerritory), (nameof(MilitaryCooldown), MilitaryCooldown),
            (nameof(AllocationPause), AllocationPause), (nameof(AttackNearDistance), AttackNearDistance),
            (nameof(ProductivityPercent), ProductivityPercent), (nameof(FarmSpacing), FarmSpacing), (nameof(SupplierDistance), SupplierDistance),
            (nameof(TerritorySpacing), TerritorySpacing), (nameof(TerritoryNoGainDistance), TerritoryNoGainDistance),
            (nameof(DepotSiteSpacing), DepotSiteSpacing), (nameof(CasernSiteSpacing), CasernSiteSpacing) })
            if (value < 0) ctx.Error($"Limits.{name} is {value}: it must be 0 or more");
        if (SiteSearchSteps < 1) ctx.Error($"Limits.SiteSearchSteps is {SiteSearchSteps}: it must be 1 or more");
        if (ProductionTerritoryUnit < 1) ctx.Error($"Limits.ProductionTerritoryUnit is {ProductionTerritoryUnit}: it must be 1 or more");
        if (float.IsNaN(MilitaryThreatLimit)) ctx.Error("Limits.MilitaryThreatLimit is not a number");
        if (!(FullMarkSeconds >= 0f)) ctx.Error($"Limits.FullMarkSeconds is {FullMarkSeconds}: it must be 0 or more");
        if (SoldierQuotaTerritory < 1) ctx.Error($"Limits.SoldierQuotaTerritory is {SoldierQuotaTerritory}: it must be 1 or more");
        if (!(ProductionStepSeconds >= 0f)) ctx.Error($"Limits.ProductionStepSeconds is {ProductionStepSeconds}: it must be 0 or more");
        if (float.IsNaN(AttackWeakRatio)) ctx.Error("Limits.AttackWeakRatio is not a number");
        if (float.IsNaN(SafeAttackWeakRatio)) ctx.Error("Limits.SafeAttackWeakRatio is not a number");
        if (float.IsNaN(RetreatRatio)) ctx.Error("Limits.RetreatRatio is not a number");
        if (float.IsNaN(ExchangeStock)) ctx.Error("Limits.ExchangeStock is not a number");
    }
}
