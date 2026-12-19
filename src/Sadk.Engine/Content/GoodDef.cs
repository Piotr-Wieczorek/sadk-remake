using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// <c>GoodProperty</c> (0xc0, ctor S 00554da0; properties-data.md §2.4), <c>gp_*</c>. One table for wares, settler professions
/// and soldier ranks (type <c>Settler</c>, <c>Jobs.lua</c>) and good groups; the defaults are the ctor's.
/// </summary>
[ModApi]
public class GoodDef : Def
{
    GoodType type = GoodType.Ware;
    string name = "unknown", shortName = "?";
    bool enableDeposits, enableFields, plantable;
    float value = 1.0f;
    Ref<GoodDef>? gfxGood, arrangementGood, miningGood;
    SettlerType settlerType = SettlerType.None;
    string settlerClass = "";

    /// <summary>
    /// <c>gp_addCost(good, input, n)</c>: the recipe. For a ware the inputs per produced unit, for a settler the goods
    /// consumed to create one, for a group its members; merging append (§3.2).
    /// </summary>
    public GoodAmountList Costs { get; } = new();

    /// <summary>
    /// <c>gp_setType</c>; default <c>Ware</c> (59 of the 100 <c>Goods.lua</c> records never set it).
    /// </summary>
    public GoodType Type { get => type; set => Set(ref type, value); }

    /// <summary>
    /// <c>gp_setName</c>: debug and lookup name (<c>FindGoodIdByName</c> S 00545f50); not unique.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>gp_setShortName</c>; never set by the shipped scripts.
    /// </summary>
    public string ShortName { get => shortName; set => Set(ref shortName, value); }

    /// <summary>
    /// <c>gp_enableDeposits(good, 0/1)</c>: harvested from map deposits.
    /// </summary>
    public bool EnableDeposits { get => enableDeposits; set => Set(ref enableDeposits, value); }

    /// <summary>
    /// <c>gp_enableFields(good, 0/1)</c>: exists as an underground / water resource field; not read by the program.
    /// </summary>
    public bool EnableFields { get => enableFields; set => Set(ref enableFields, value); }

    /// <summary>
    /// <c>gp_setValue</c> (<c>GoodProperty+0x54</c>, ctor default 1.0): [known] written only by <c>SetValue</c> S 00554a20 (from
    /// <c>gp_setValue</c> S 0054e910), the ctor S 00554da0 and the copy-assign S 0058bdc0; no reader in the typed decompilation
    /// and no x87/SSE float access to it among the <c>GetGoodProperty</c> users; no shipped script calls it.
    /// </summary>
    public float Value { get => value; set => Set(ref this.value, value); }

    /// <summary>
    /// <c>gp_setTransportPriority(good, tribe, rank)</c>: default rank in the transport priority list
    /// (<c>GetTransportPriority</c> S 00554b70; the key must exist for every queried pair).
    /// </summary>
    public RefMap<TribeDef, int> TransportPriority { get; } = new();

    /// <summary>
    /// <c>gp_setPlantable</c> (<c>GoodProperty+0x70</c>): [known] no reader; written only by <c>gp_setPlantable</c> S 0054e5c0,
    /// the ctor S 00554da0 (0) and the copy-assign S 0058bdc0 (the <c>+0x70</c> byte test in
    /// <c>CanPlaceDepositAt_TerrainCheck</c> S 0052e150 is <c>DepositProperty.needForPlantablePattern</c>).
    /// </summary>
    public bool Plantable { get => plantable; set => Set(ref plantable, value); }

    /// <summary>
    /// <c>gp_setGfxGoodId</c>: the ware whose model a settler carries.
    /// </summary>
    [Presentation]
    public Ref<GoodDef>? GfxGood { get => gfxGood; set => Set(ref gfxGood, value); }

    /// <summary>
    /// <c>gp_setArrangementGoodId</c>: the group under which the good is listed in the goods distribution
    /// (<c>GoodArrangement::FindGroupForGood</c> S 005c10f0). The ctor writes -1 (null); <c>gp_create</c> then sets the good's
    /// own id (S 00549a50, S 00554a40), so a scripted good that never calls the setter is its own group.
    /// </summary>
    public Ref<GoodDef>? ArrangementGood { get => arrangementGood; set => Set(ref arrangementGood, value); }

    /// <summary>
    /// <c>gp_setSettlerType</c> (<c>Settler::GetSettlerType</c> S 00656820).
    /// </summary>
    public SettlerType SettlerType { get => settlerType; set => Set(ref settlerType, value); }

    /// <summary>
    /// The settler class a settler of this profession is made of (docs/remake/mods.md §14.4): a name registered in the mod
    /// set's registry <see cref="SlotRegistries.SettlerClass"/> (core.game's <c>[SlotImplementation("…")]</c>), so a mod's profession
    /// runs a state machine of its own. Empty (the original's goods, which have no such field): the base class of
    /// <see cref="SettlerType"/> (core.game's data stage writes its name here, <c>SettlerClassNames.WriteBaseNames</c>), the class the original's creator picks by the type
    /// (<c>NSettlers::System::CreateSettler</c> S 00656500).
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf(SlotRegistries.SettlerClass, What = "settler class", Unknown = "the settler class {name} is registered by no mod of the set")]
    public string SettlerClass { get => settlerClass; set => Set(ref settlerClass, value); }

    /// <summary>
    /// The soldier fields (military.md).
    /// </summary>
    public SoldierSection Soldier { get; } = new();

    /// <summary>
    /// A soldier's hit damage is 0 or more: the strike multiplier divides by it (<c>GetStrikeMultiplier</c> S 005735b0), and a
    /// negative one would heal. A mod's value out of range is refused when the data loads; 0 is a soldier that deals no damage.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (Soldier.HitDamage < 0) ctx.Error($"Soldier.HitDamage (gp_setHitDamage) is {Soldier.HitDamage}: it must be 0 or more");
    }

    /// <summary>
    /// The computer player's fields.
    /// </summary>
    public GoodAiSection Ai { get; } = new();

    /// <summary>
    /// <c>gp_setMiningGood</c>: the tribe-neutral resource this good stands for (<c>stoneScots</c> → <c>stone</c>, §3.7).
    /// </summary>
    public Ref<GoodDef>? MiningGood { get => miningGood; set => Set(ref miningGood, value); }
}

/// <summary>
/// The soldier fields of a good (properties-data.md §2.4; rules in military.md).
/// </summary>
[ModApi]
public class SoldierSection : DefSection
{
    SoldierType soldierType = SoldierType.Sword;
    int hitDamage, health, armor, attackWaitTime, blockingChance;
    int attackTime = 17, bowRange = 6;
    ProjectileType projectileType = ProjectileType.None;
    SoldierReach reach;

    /// <summary>
    /// <c>gp_setSoldierType</c>; default sword. The kind's index (0 sword, 1 bow) is the soldier's place in the military
    /// table (<c>MilitaryConfig</c>), a military building's garrison kind and the fight lists; how the soldier fights is
    /// <see cref="IsRanged"/>.
    /// </summary>
    public SoldierType SoldierType { get => soldierType; set => Set(ref soldierType, value); }

    /// <summary>
    /// How the soldier fights (docs/remake/mods.md §14.4, soldier kinds as data): <c>Reach="Ranged"</c> from afar (it shoots
    /// projectiles over its <see cref="BowRange"/>), <c>Reach="Melee"</c> at its opponent's side. <see cref="SoldierReach.OfKind"/>,
    /// as every good of the original: by <see cref="SoldierType"/>, the original's only distinction (the bow fights from afar,
    /// military.md §3.5); it is left out of the registry checksum. Read <see cref="IsRanged"/>.
    /// </summary>
    [OmitWhenEmpty]
    public SoldierReach Reach { get => reach; set => Set(ref reach, value); }

    /// <summary>
    /// The soldier fights from afar: <see cref="Reach"/>, or the bow's kind when the data names none. Every rule of a
    /// soldier's own fighting that the original keys by the kind's index (a strike's duration and hit chance, the group
    /// superiority, the gathering cell, the opening fire, the melee approach) asks this.
    /// </summary>
    [RegistryIgnore]
    public bool IsRanged => reach == SoldierReach.Ranged || (reach == SoldierReach.OfKind && soldierType == SoldierType.Bow);

    /// <summary>
    /// <c>gp_setHitDamage</c>: base damage per strike.
    /// </summary>
    public int HitDamage { get => hitDamage; set => Set(ref hitDamage, value); }

    /// <summary>
    /// <c>gp_setHealth</c>: maximum life points; cached by <c>mi_setSoldierId</c> at its call (§3.3).
    /// </summary>
    public int Health { get => health; set => Set(ref health, value); }

    /// <summary>
    /// <c>gp_setArmor</c>: subtracted from every hit taken.
    /// </summary>
    public int Armor { get => armor; set => Set(ref armor, value); }

    /// <summary>
    /// <c>gp_setAttackWaitTime</c>: ticks of pause after a strike.
    /// </summary>
    public int AttackWaitTime { get => attackWaitTime; set => Set(ref attackWaitTime, value); }

    /// <summary>
    /// <c>gp_setBlockingChance</c>: percent (military.md §3.7).
    /// </summary>
    public int BlockingChance { get => blockingChance; set => Set(ref blockingChance, value); }

    /// <summary>
    /// <c>gp_setAttackTime</c>: ticks of a strike; default 17.
    /// </summary>
    public int AttackTime { get => attackTime; set => Set(ref attackTime, value); }

    /// <summary>
    /// <c>gp_setBowRange</c>: cells; default 6.
    /// </summary>
    public int BowRange { get => bowRange; set => Set(ref bowRange, value); }

    /// <summary>
    /// <c>gp_addHitTime</c>: ticks within the strike at which a hit lands (<c>HasHitTimeInRange</c> S 00554ae0); plain append.
    /// </summary>
    public DefList<int> HitTimes { get; } = new();

    /// <summary>
    /// <c>gp_setProjectileType</c> (<c>Bow::Shoot</c> S 0065f270); default none.
    /// </summary>
    public ProjectileType ProjectileType { get => projectileType; set => Set(ref projectileType, value); }
}

/// <summary>
/// How a soldier fights (<see cref="SoldierSection.Reach"/>).
/// </summary>
[ModApi]
public enum SoldierReach
{
    /// <summary>
    /// By its kind, as the original: a bow from afar, a sword at its opponent's side.
    /// </summary>
    OfKind = 0,

    /// <summary>
    /// At its opponent's side (the sword's way).
    /// </summary>
    Melee = 1,

    /// <summary>
    /// From afar, shooting projectiles (the bow's way).
    /// </summary>
    Ranged = 2,
}

/// <summary>
/// The computer player's fields of a good (properties-data.md §2.4; ai-player.md).
/// </summary>
[ModApi]
public class GoodAiSection : DefSection
{
    int randomValue;
    bool needsCosts = true;

    /// <summary>
    /// <c>gp_setAiPriority(good, tribe, weight)</c>: build-score multiplier (<c>GetAiPriority</c> S 00554bc0).
    /// </summary>
    public RefMap<TribeDef, int> Priority { get; } = new();

    /// <summary>
    /// <c>gp_setAiRandomValue</c>: weight when the AI instantiates one member of a group need (S 005943c0).
    /// </summary>
    public int RandomValue { get => randomValue; set => Set(ref randomValue, value); }

    /// <summary>
    /// <c>aiNeedsCosts</c>: cleared by <c>gp_setAINoNeedForCosts(good)</c>; when false the AI does not plan the good's inputs.
    /// </summary>
    public bool NeedsCosts { get => needsCosts; set => Set(ref needsCosts, value); }
}
