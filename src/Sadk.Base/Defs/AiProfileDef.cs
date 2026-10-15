using Sadk.Engine.Registry;

namespace Sadk.Base.Defs;

/// A favourite sacrifice of an AI profile with its weight (`ai_addFavoritSacrifice`, parallel vectors in the
/// original; properties-data.md §2.8).
public sealed record FavoriteSacrifice(Ref<SacrificeDef> Sacrifice, int Weight);

/// `AiProperty` (0xd0, ctor S 00555e80; properties-data.md §2.8), `ai_*`: one computer-player profile. The rules that
/// read the fields are in ai-player.md.
public class AiProfileDef : Def
{
    string name = "unknown";
    AiMilitaryMode militaryMode = AiMilitaryMode.Normal;
    int maximumSmithies = 100, maximumMints = 100, startFrameProducerCount = 1, constructionTicker = 1;
    bool streetOptimizing = true, routeOptimizing = true, coinArrangement = true, waterStreets = true, allocation = true;

    /// `ai_setName`.
    public string Name { get => name; set => Set(ref name, value); }

    /// `ai_setMilitaryMode`; default `Normal`.
    public AiMilitaryMode MilitaryMode { get => militaryMode; set => Set(ref militaryMode, value); }

    /// `ai_setMaximumSmithies`; default 100.
    public int MaximumSmithies { get => maximumSmithies; set => Set(ref maximumSmithies, value); }

    /// `ai_setMaximumMints`; default 100.
    public int MaximumMints { get => maximumMints; set => Set(ref maximumMints, value); }

    /// `ai_enableStreetOptimizing`; default true.
    public bool StreetOptimizing { get => streetOptimizing; set => Set(ref streetOptimizing, value); }

    /// `ai_enableRouteOptimizing`; default true.
    public bool RouteOptimizing { get => routeOptimizing; set => Set(ref routeOptimizing, value); }

    /// `ai_enableCoinArrangement`; default true.
    public bool CoinArrangement { get => coinArrangement; set => Set(ref coinArrangement, value); }

    /// `ai_setStartFrameProducerCount`; default 1.
    public int StartFrameProducerCount { get => startFrameProducerCount; set => Set(ref startFrameProducerCount, value); }

    /// `ai_enableWaterStreets`; default true.
    public bool WaterStreets { get => waterStreets; set => Set(ref waterStreets, value); }

    /// `ai_enableAllocation`; default true.
    public bool Allocation { get => allocation; set => Set(ref allocation, value); }

    /// `ai_setConstructionTicker`; default 1.
    public int ConstructionTicker { get => constructionTicker; set => Set(ref constructionTicker, value); }

    public AiBattleSection Battle { get; } = new();

    public AiCatapultSection Catapult { get; } = new();

    public AiAttackLimiterSection AttackLimiter { get; } = new();

    public AiSpecialSection Special { get; } = new();

    public AiSacrificeSection Sacrifices { get; } = new();
}

/// The battle evaluation of an AI profile (properties-data.md §2.8).
public class AiBattleSection : DefSection
{
    int retreatChance = 50, destroyLostBuildingChance = 50;
    float swordBowRatio = 0.5f;

    /// `ai_setFactor(ai, battleMode, valueOf, v)` → `[battleMode * 2 + valueOf]` (`AI_BattleMode_Attack` 0 /
    /// `Defense` 1; `AI_BattleValueOf_Own` 0 / `Enemy` 1; reader S 00555d10); default 0.
    public DefList<float> Factors { get; } = new() { 0f, 0f, 0f, 0f };

    /// `ai_setBattleCalcRatio(ai, a, b, c)`; default 0.5, 0.3, 0.2; never set in the data.
    public DefList<float> BattleCalcRatio { get; } = new() { 0.5f, 0.3f, 0.2f };

    /// `ai_setRetreatChance`: percent; default 50.
    public int RetreatChance { get => retreatChance; set => Set(ref retreatChance, value); }

    /// `ai_setDestroyLostBuildingChance`: percent; default 50.
    public int DestroyLostBuildingChance { get => destroyLostBuildingChance; set => Set(ref destroyLostBuildingChance, value); }

    /// `ai_setSwordBowRatio`; default 0.5; never set in the data.
    public float SwordBowRatio { get => swordBowRatio; set => Set(ref swordBowRatio, value); }
}

/// The catapult rules of an AI profile (properties-data.md §2.8).
public class AiCatapultSection : DefSection
{
    bool enabled = true;
    float constructRating = 600.0f, enemyThreatFactor = 2.0f, friendThreatFactor = 2.0f, attackFailedFactor = 10.0f,
        buildDecreaseFactor = 1.0f;
    int constructionTime = 3000;

    /// `ai_enableCatapults`; default true.
    public bool Enabled { get => enabled; set => Set(ref enabled, value); }

    /// `ai_setConstructCatapultRating`; default 600.
    public float ConstructRating { get => constructRating; set => Set(ref constructRating, value); }

    /// `ai_setCatapultEnemyThreatFactor`; default 2.
    public float EnemyThreatFactor { get => enemyThreatFactor; set => Set(ref enemyThreatFactor, value); }

    /// `ai_setCatapultFriendThreatFactor`; default 2.
    public float FriendThreatFactor { get => friendThreatFactor; set => Set(ref friendThreatFactor, value); }

    /// `ai_setCatapultAttackFailedFactor`; default 10.
    public float AttackFailedFactor { get => attackFailedFactor; set => Set(ref attackFailedFactor, value); }

    /// `ai_setBuildCatapultDecreaseFactor`; default 1.
    public float BuildDecreaseFactor { get => buildDecreaseFactor; set => Set(ref buildDecreaseFactor, value); }

    /// `ai_setCatapultConstructionTime`: ticks; default 3000.
    public int ConstructionTime { get => constructionTime; set => Set(ref constructionTime, value); }
}

/// The attack limiter of an AI profile (properties-data.md §2.8): all 0 by default.
public class AiAttackLimiterSection : DefSection
{
    int delay, delayRandom, attackCount, attackCountRandom;

    /// `ai_setAttackLimiterDelay`: ticks.
    public int Delay { get => delay; set => Set(ref delay, value); }

    /// `ai_setAttackLimiterDelayRandom`: ticks.
    public int DelayRandom { get => delayRandom; set => Set(ref delayRandom, value); }

    /// `ai_setAttackLimiterAttackCount`.
    public int AttackCount { get => attackCount; set => Set(ref attackCount, value); }

    /// `ai_setAttackLimiterAttackCountRandom`.
    public int AttackCountRandom { get => attackCountRandom; set => Set(ref attackCountRandom, value); }
}

/// The five `ai_setSpecial*` keys (properties-data.md §2.8): registered but never called by the shipped scripts.
public class AiSpecialSection : DefSection
{
    float attackMinFactor = 0.1f, attackBestChance = 0.1f, defenseFactor = 0.1f;
    int attackRandomValue = 90, defenseRandomValue = 50;

    /// `ai_setSpecialAttackMinFactor`; default 0.1.
    public float AttackMinFactor { get => attackMinFactor; set => Set(ref attackMinFactor, value); }

    /// `ai_setSpecialAttackRandomValue`; default 90.
    public int AttackRandomValue { get => attackRandomValue; set => Set(ref attackRandomValue, value); }

    /// `ai_setSpecialAttackBestChance`; default 0.1.
    public float AttackBestChance { get => attackBestChance; set => Set(ref attackBestChance, value); }

    /// `ai_setSpecialDefenseFactor`; default 0.1.
    public float DefenseFactor { get => defenseFactor; set => Set(ref defenseFactor, value); }

    /// `ai_setSpecialDefenseRandomValue`; default 50.
    public int DefenseRandomValue { get => defenseRandomValue; set => Set(ref defenseRandomValue, value); }
}

/// The sacrifice planning of an AI profile (properties-data.md §2.8).
public class AiSacrificeSection : DefSection
{
    float startTime = float.MaxValue;
    int limit = 1;

    /// `ai_setSacrificesStartTime`; default FLT_MAX (never).
    public float StartTime { get => startTime; set => Set(ref startTime, value); }

    /// `ai_setSacrificesLimit`; default 1.
    public int Limit { get => limit; set => Set(ref limit, value); }

    /// `ai_addFavoritSacrifice(ai, sacrifice, weight)`: plain append; `GetFavoriteSacrificeWeight` S 00555d60 returns
    /// the weight of the first match or 0.
    public DefList<FavoriteSacrifice> Favorites { get; } = new();
}
