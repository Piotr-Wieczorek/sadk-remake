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
