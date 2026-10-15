using Sadk.Engine.Registry;

namespace Core.Game.Defs;

/// `GameConfig` (0x60, `PropertiesDb+0x24`, ctor S 00555780; properties-data.md §2.10), `cfg_*`: the game's scalar
/// constants. The registration flag (+0x3c) and the unread +0x4c are left out.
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

    /// `cfg_setSettlerSpeed`: cells per tick; default 0.1 (settlers-jobs.md; scaled by sacrifices in S 00663310).
    public float SettlerSpeed { get => settlerSpeed; set => Set(ref settlerSpeed, value); }

    /// `cfg_setGameSpeed`: seconds per tick; default 0.1; not set by the data (logic-core.md §3.1).
    public float GameSpeed { get => gameSpeed; set => Set(ref gameSpeed, value); }

    /// `cfg_setBorderPattern` (set by `patterns.lua`).
    public Ref<PatternDef>? BorderPattern { get => borderPattern; set => Set(ref borderPattern, value); }

    /// `cfg_setPickupTime`: ticks; default 10.
    public float PickupTime { get => pickupTime; set => Set(ref pickupTime, value); }

    /// `cfg_setDropTime`: ticks; default 10.
    public float DropTime { get => dropTime; set => Set(ref dropTime, value); }

    /// `cfg_setBulldozeTime`: ticks; default 10; not read by the original (village-buildings.md §3.3).
    public float BulldozeTime { get => bulldozeTime; set => Set(ref bulldozeTime, value); }

    /// `cfg_setConstructTime`: ticks of a builder's hammer stroke; default 10.
    public float ConstructTime { get => constructTime; set => Set(ref constructTime, value); }

    /// `cfg_setFishingDistance`: cells; default 3.
    public int FishingDistance { get => fishingDistance; set => Set(ref fishingDistance, value); }

    /// `cfg_setFlagPackageLimit`: capacity of each stack of a flag; default 6.
    public int FlagPackageLimit { get => flagPackageLimit; set => Set(ref flagPackageLimit, value); }

    /// `cfg_setCatapultRotationTimeFactor`: ticks per turn step; default 10.
    public float CatapultRotationTimeFactor { get => catapultRotationTimeFactor; set => Set(ref catapultRotationTimeFactor, value); }

    /// `cfg_setCatapultFlightTimeFactor`: ticks per cell of stone flight; default 10.
    public float CatapultFlightTimeFactor { get => catapultFlightTimeFactor; set => Set(ref catapultFlightTimeFactor, value); }

    /// `cfg_setSettlerDyingTime`: ticks; default 50.
    public float SettlerDyingTime { get => settlerDyingTime; set => Set(ref settlerDyingTime, value); }

    /// `+0x30`, no setter: the home search radius, 30 (settlers-jobs.md §6).
    public int HomeSearchRadius { get => homeSearchRadius; set => Set(ref homeSearchRadius, value); }

    /// `cfg_setSettlerSkeletonDoodad`.
    public Ref<DoodadDef>? SettlerSkeletonDoodad { get => settlerSkeletonDoodad; set => Set(ref settlerSkeletonDoodad, value); }

    /// `cfg_setBowFlightTimeFactor`: ticks per cell of arrow flight; default 1.
    public float BowFlightTimeFactor { get => bowFlightTimeFactor; set => Set(ref bowFlightTimeFactor, value); }

    /// `cfg_setMaxWaterStreetWaterDepth`; default 100.
    public int MaxWaterStreetWaterDepth { get => maxWaterStreetWaterDepth; set => Set(ref maxWaterStreetWaterDepth, value); }

    /// `cfg_setChestDoodadId`.
    public Ref<DoodadDef>? ChestDoodad { get => chestDoodad; set => Set(ref chestDoodad, value); }

    /// `cfg_setOpenChestDoodadId`.
    public Ref<DoodadDef>? OpenChestDoodad { get => openChestDoodad; set => Set(ref openChestDoodad, value); }

    /// `cfg_setSpawnPointUpdateTime`: ticks; default 600 (logic-core.md §6).
    public int SpawnPointUpdateTime { get => spawnPointUpdateTime; set => Set(ref spawnPointUpdateTime, value); }

    /// `cfg_setSacrificeGoodId`: the good whose cost list `sf_addCost` extends (§3.2); its only reader is that binding.
    public Ref<GoodDef>? SacrificeGood { get => sacrificeGood; set => Set(ref sacrificeGood, value); }

    /// `+0x58`, no setter: the idle-outside delay, 600 ticks (settlers-jobs.md §6).
    public uint IdleOutsideDelay { get => idleOutsideDelay; set => Set(ref idleOutsideDelay, value); }

    /// `cfg_setChestOwningTime`: ticks; default 3000; not set by the data (logic-core.md §6).
    public int ChestOwningTime { get => chestOwningTime; set => Set(ref chestOwningTime, value); }
}

/// `MilitaryConfig` (0x120, `PropertiesDb+0x5c`, ctor S 00554380; properties-data.md §2.10), `mi_*`; use in
/// military.md §2.2. The unread +0x108 (20) and the registration flag are left out.
public class MilitaryConfigDef : Def
{
    int regenerationRate, waitForTacticTime = 100, actionsInFightDelayTime = 300, healthExchangeDistance = 200;

    /// The soldier tables per kind (`[0]` sword, `[1]` bow), filled by `mi_setSoldierId` (§3.3).
    public DefList<SoldierKindTable> SoldierKinds { get; } = new() { new SoldierKindTable(), new SoldierKindTable() };

    /// `mi_setRegenerationRate`. The original's ctor does not initialise it; `military.lua` sets 100. The remake starts
    /// at 0. Readers: `Hitpoints::Update` S 0055b910, `SettlerSpawn::Update` S 00564780, `Livepoints::UpdateRegeneration`
    /// S 0065dbc0.
    public int RegenerationRate { get => regenerationRate; set => Set(ref regenerationRate, value); }

    /// `mi_setWaitForTacticTime`; default 100.
    public int WaitForTacticTime { get => waitForTacticTime; set => Set(ref waitForTacticTime, value); }

    /// `mi_setActionsInFightDelayTime`; default 300.
    public int ActionsInFightDelayTime { get => actionsInFightDelayTime; set => Set(ref actionsInFightDelayTime, value); }

    /// `mi_setHealthExchangeDistance`; default 200.
    public int HealthExchangeDistance { get => healthExchangeDistance; set => Set(ref healthExchangeDistance, value); }

    /// `MilitaryConfig::SetSoldierId` S 00554290 (§3.3): stores the soldier good, caches its health **as it is now**
    /// (a later `gp_setHealth` does not update it), and raises the tribe's maximum level of the kind.
    public void SetSoldier(Ref<TribeDef> tribe, int kind, int level, Ref<GoodDef> good, int health)
    {
        ThrowIfFrozen();
        var k = SoldierKinds[kind];
        var l = k.Levels[level];
        l.Soldier[tribe] = good;
        l.Health[tribe] = health;
        if (!k.MaxLevel.TryGetValue(tribe, out var max) || level > max) k.MaxLevel[tribe] = level;
    }

    /// properties-data.md §9: a tribe without soldier level 0 of a kind is a fatal lookup in the original when
    /// queried; a warning here.
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        foreach (var t in ctx.Registry.Entries(BaseKinds.Tribe))
            for (int kind = 0; kind < SoldierKinds.Count; kind++)
                if (!SoldierKinds[kind].Levels[0].Soldier.ContainsKey(Ref<TribeDef>.To(t)))
                    ctx.Warning($"tribe '{t.Key}' has no level 0 soldier of kind {kind}");
    }
}

/// The soldier table of one kind (properties-data.md §2.10, §3.3): five levels, and the highest level per tribe.
public class SoldierKindTable : DefSection
{
    /// Levels 0..4 (five map slots per kind).
    public DefList<SoldierLevelTable> Levels { get; } = new(Enumerable.Range(0, 5).Select(_ => new SoldierLevelTable()));

    /// `maxLevel[kind]`: per tribe, the highest level `mi_setSoldierId` named (derived).
    public RefMap<TribeDef, int> MaxLevel { get; } = new();
}

/// One level of a soldier kind: per tribe the soldier good and its health cached at `mi_setSoldierId`.
public class SoldierLevelTable : DefSection
{
    /// `soldierId[kind][level]`: tribe → soldier good.
    public RefMap<TribeDef, Ref<GoodDef>> Soldier { get; } = new();

    /// `health[kind][level]`: tribe → the good's `health` at the call (derived).
    public RefMap<TribeDef, int> Health { get; } = new();
}

/// `ShipConfig` (0x30, `PropertiesDb+0x68`, ctor S 005556c0; properties-data.md §2.10), `sh_*`; use in
/// navy-and-military.md. The registration flag (+0x00) is left out.
public class ShipConfigDef : Def
{
    int size = 1, stockLimit = 12, waitTime = 40, sinkingTime = 30;
    float constructTime = 50.0f;

    /// `sh_setSpeed(tribe, v)`: cells per tick [inferred]; the tribe key must exist (`GetSpeed` S 005554d0).
    public RefMap<TribeDef, float> Speed { get; } = new();

    /// `sh_setSize`; default 1.
    public int Size { get => size; set => Set(ref size, value); }

    /// `sh_setConstructTime`; default 50.
    public float ConstructTime { get => constructTime; set => Set(ref constructTime, value); }

    /// `sh_setStockLimit`; default 12.
    public int StockLimit { get => stockLimit; set => Set(ref stockLimit, value); }

    /// `sh_setWaitTime`: ticks; default 40.
    public int WaitTime { get => waitTime; set => Set(ref waitTime, value); }

    /// `sh_setSinkingTime`: ticks; default 30.
    public int SinkingTime { get => sinkingTime; set => Set(ref sinkingTime, value); }

    /// `sh_setExpeditionBuilding(tribe, b)`; the tribe key must exist (`GetExpeditionBuilding` S 00555510).
    public RefMap<TribeDef, Ref<BuildingDef>> ExpeditionBuilding { get; } = new();

    /// properties-data.md §9: `GetSpeed` and `GetExpeditionBuilding` are fatal for a tribe without an entry; a
    /// warning here.
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        foreach (var t in ctx.Registry.Entries(BaseKinds.Tribe))
        {
            if (!Speed.ContainsKey(Ref<TribeDef>.To(t))) ctx.Warning($"tribe '{t.Key}' has no ship speed");
            if (!ExpeditionBuilding.ContainsKey(Ref<TribeDef>.To(t))) ctx.Warning($"tribe '{t.Key}' has no expedition building");
        }
    }
}

/// A geologist's sign for a resource amount: the doodad shown from `Threshold` on.
public sealed record SignDoodad(int Threshold, Ref<DoodadDef>? Doodad);

/// The signs of one good (null = the original's key -1, the "nothing found" sign), sorted by threshold.
public class SignList : DefSection
{
    Ref<GoodDef>? good;

    public Ref<GoodDef>? Good { get => good; set => Set(ref good, value); }

    public DefList<SignDoodad> Signs { get; } = new();
}

/// The sign table (`PropertiesDb+0x4c`, `ai::properties::SignDoodadTable`; properties-data.md §2.10, §3.10),
/// `si_addSignDoodadId(good, threshold, doodad)` S 0054cc80 → S 005574f0: per good a list of {threshold, doodad}
/// kept sorted by threshold. The registration flag is left out.
public class SignTableDef : Def
{
    /// One list per good, in the order the goods were first named.
    public DefList<SignList> Goods { get; } = new();

    /// The sorted insert of S 005574f0. An entry with a threshold equal to an existing one goes after it (the
    /// documents do not say; no shipped good repeats a threshold).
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

    /// `SignDoodadTable::GetDoodadId(good, amount)` S 00556d70 → S 00556cb0 (§3.10): the doodad of the last entry with
    /// `threshold <= amount`; null below the first threshold. A good without a list is fatal in the original; here
    /// it throws.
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
