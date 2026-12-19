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
