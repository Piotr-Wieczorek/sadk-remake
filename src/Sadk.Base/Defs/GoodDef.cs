using Sadk.Engine.Registry;

namespace Sadk.Base.Defs;

/// `GoodProperty` (0xc0, ctor S 00554da0; properties-data.md §2.4), `gp_*`. One table for wares, settler professions
/// and soldier ranks (type `Settler`, `Jobs.lua`) and good groups; the defaults are the ctor's.
public class GoodDef : Def
{
    GoodType type = GoodType.Ware;
    string name = "unknown", shortName = "?";
    bool enableDeposits, enableFields, plantable;
    float value = 1.0f;
    Ref<GoodDef>? gfxGood, arrangementGood, miningGood;
    SettlerType settlerType = SettlerType.None;

    /// `gp_addCost(good, input, n)`: the recipe. For a ware the inputs per produced unit, for a settler the goods
    /// consumed to create one, for a group its members; merging append (§3.2).
    public GoodAmountList Costs { get; } = new();

    /// `gp_setType`; default `Ware` (59 of the 100 `Goods.lua` records never set it).
    public GoodType Type { get => type; set => Set(ref type, value); }

    /// `gp_setName`: debug and lookup name (`FindGoodIdByName` S 00545f50); not unique.
    public string Name { get => name; set => Set(ref name, value); }

    /// `gp_setShortName`; never set by the shipped scripts.
    public string ShortName { get => shortName; set => Set(ref shortName, value); }

    /// `gp_enableDeposits(good, 0/1)`: harvested from map deposits.
    public bool EnableDeposits { get => enableDeposits; set => Set(ref enableDeposits, value); }

    /// `gp_enableFields(good, 0/1)`: exists as an underground / water resource field; not read by the program.
    public bool EnableFields { get => enableFields; set => Set(ref enableFields, value); }

    /// `gp_setValue`; never set by the shipped scripts and not read [inferred].
    public float Value { get => value; set => Set(ref this.value, value); }

    /// `gp_setTransportPriority(good, tribe, rank)`: default rank in the transport priority list
    /// (`GetTransportPriority` S 00554b70; the key must exist for every queried pair).
    public RefMap<TribeDef, int> TransportPriority { get; } = new();

    /// `gp_setPlantable`; not read [inferred].
    public bool Plantable { get => plantable; set => Set(ref plantable, value); }

    /// `gp_setGfxGoodId`: the ware whose model a settler carries.
    [Presentation]
    public Ref<GoodDef>? GfxGood { get => gfxGood; set => Set(ref gfxGood, value); }

    /// `gp_setArrangementGoodId`: the group under which the good is listed in the goods distribution
    /// (`GoodArrangement::FindGroupForGood` S 005c10f0). The ctor writes -1 (null); `gp_create` then sets the good's
    /// own id (S 00549a50, S 00554a40), so a scripted good that never calls the setter is its own group.
    public Ref<GoodDef>? ArrangementGood { get => arrangementGood; set => Set(ref arrangementGood, value); }

    /// `gp_setSettlerType` (`Settler::GetSettlerType` S 00656820).
    public SettlerType SettlerType { get => settlerType; set => Set(ref settlerType, value); }

    /// The soldier fields (military.md).
    public SoldierSection Soldier { get; } = new();

    /// The computer player's fields.
    public GoodAiSection Ai { get; } = new();

    /// `gp_setMiningGood`: the tribe-neutral resource this good stands for (`stoneScots` → `stone`, §3.7).
    public Ref<GoodDef>? MiningGood { get => miningGood; set => Set(ref miningGood, value); }
}

/// The soldier fields of a good (properties-data.md §2.4; rules in military.md).
public class SoldierSection : DefSection
{
    SoldierType soldierType = SoldierType.Sword;
    int hitDamage, health, armor, attackWaitTime, blockingChance;
    int attackTime = 17, bowRange = 6;
    ProjectileType projectileType = ProjectileType.None;

    /// `gp_setSoldierType`; default sword.
    public SoldierType SoldierType { get => soldierType; set => Set(ref soldierType, value); }

    /// `gp_setHitDamage`: base damage per strike.
    public int HitDamage { get => hitDamage; set => Set(ref hitDamage, value); }

    /// `gp_setHealth`: maximum life points; cached by `mi_setSoldierId` at its call (§3.3).
    public int Health { get => health; set => Set(ref health, value); }

    /// `gp_setArmor`: subtracted from every hit taken.
    public int Armor { get => armor; set => Set(ref armor, value); }

    /// `gp_setAttackWaitTime`: ticks of pause after a strike.
    public int AttackWaitTime { get => attackWaitTime; set => Set(ref attackWaitTime, value); }

    /// `gp_setBlockingChance`: percent (military.md §3.7).
    public int BlockingChance { get => blockingChance; set => Set(ref blockingChance, value); }

    /// `gp_setAttackTime`: ticks of a strike; default 17.
    public int AttackTime { get => attackTime; set => Set(ref attackTime, value); }

    /// `gp_setBowRange`: cells; default 6.
    public int BowRange { get => bowRange; set => Set(ref bowRange, value); }

    /// `gp_addHitTime`: ticks within the strike at which a hit lands (`HasHitTimeInRange` S 00554ae0); plain append.
    public DefList<int> HitTimes { get; } = new();

    /// `gp_setProjectileType` (`Bow::Shoot` S 0065f270); default none.
    public ProjectileType ProjectileType { get => projectileType; set => Set(ref projectileType, value); }
}

/// The computer player's fields of a good (properties-data.md §2.4; ai-player.md).
public class GoodAiSection : DefSection
{
    int randomValue;
    bool needsCosts = true;

    /// `gp_setAiPriority(good, tribe, weight)`: build-score multiplier (`GetAiPriority` S 00554bc0).
    public RefMap<TribeDef, int> Priority { get; } = new();

    /// `gp_setAiRandomValue`: weight when the AI instantiates one member of a group need (S 005943c0).
    public int RandomValue { get => randomValue; set => Set(ref randomValue, value); }

    /// `aiNeedsCosts`: cleared by `gp_setAINoNeedForCosts(good)`; when false the AI does not plan the good's inputs.
    public bool NeedsCosts { get => needsCosts; set => Set(ref needsCosts, value); }
}
