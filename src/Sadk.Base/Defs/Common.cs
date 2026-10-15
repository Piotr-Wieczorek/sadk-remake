using System.Collections;
using Sadk.Engine.Registry;

namespace Sadk.Base.Defs;

/// `{good, amount}` of the original's cost and resource lists and of a building's product slots
/// (properties-data.md §2.3-§2.7). `Good` null is the original's -1, "no record".
public sealed record GoodAmount(Ref<GoodDef>? Good, int Amount);

/// A `{good, amount}` list with the original's merging append, `GoodAmountList_AddAmount` S 00552aa0
/// (properties-data.md §3.2): an entry of the same good gets the amount added, otherwise the pair is appended; entries
/// without a good (-1) never merge. So a good appears at most once and the list keeps first-appearance order.
public class GoodAmountList : Freezable, IReadOnlyList<GoodAmount>
{
    readonly List<GoodAmount> items = new();

    public int Count => items.Count;

    public GoodAmount this[int index] => items[index];

    /// `GoodAmountList_AddAmount`: merge into an entry of the same good, else append.
    public void AddAmount(Ref<GoodDef>? good, int amount)
    {
        ThrowIfFrozen();
        if (good is not null)
            for (int i = 0; i < items.Count; i++)
                if (items[i].Good is { } g && g.SameTarget(good))
                {
                    items[i] = items[i] with { Amount = unchecked(items[i].Amount + amount) };
                    return;
                }
        items.Add(new GoodAmount(good, amount));
    }

    /// Sets the amount of a good, appending it when absent.
    public void Set(Ref<GoodDef> good, int amount)
    {
        ThrowIfFrozen();
        for (int i = 0; i < items.Count; i++)
            if (items[i].Good is { } g && g.SameTarget(good))
            {
                items[i] = items[i] with { Amount = amount };
                return;
            }
        items.Add(new GoodAmount(good, amount));
    }

    /// The amount listed for a good (0 when absent).
    public int AmountOf(Ref<GoodDef> good)
    {
        foreach (var e in items)
            if (e.Good is { } g && g.SameTarget(good)) return e.Amount;
        return 0;
    }

    /// The amount listed for a resolved good's definition (0 when absent).
    public int AmountOf(GoodDef good)
    {
        foreach (var e in items)
            if (ReferenceEquals(e.Good?.Entry?.Definition, good)) return e.Amount;
        return 0;
    }

    public bool Remove(Ref<GoodDef> good)
    {
        ThrowIfFrozen();
        return items.RemoveAll(e => e.Good is { } g && g.SameTarget(good)) > 0;
    }

    public void Clear()
    {
        ThrowIfFrozen();
        items.Clear();
    }

    public IEnumerator<GoodAmount> GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}

/// A cell offset as the original stores it (`{float x, float y}`).
public readonly record struct Position(float X, float Y);

/// A colour of four bytes (`pa_setMiniMapColor`: r, g, b, 255).
public readonly record struct Rgba(byte R, byte G, byte B, byte A);

/// `GoodProperty.type` (`Goods.lua`; properties-data.md §2.4).
public enum GoodType { Invalid = -1, Ware = 0, Settler = 1, WareGroup = 2, EitherGroup = 3 }

/// `GoodProperty.settlerType`, Ghidra `ESettlerType` (`Jobs.lua`; properties-data.md §2.4); -1 for goods that are not
/// settlers.
public enum SettlerType { None = -1, Worker = 0, Constructor = 1, Carrier = 2, Soldier = 3, Specialist = 4, Npc = 5 }

/// `GoodProperty.soldierType`: `soldierType_Sword` 0, `soldierType_Bow` 1; also the kind index of the soldier tables
/// (properties-data.md §2.4, §3.3).
public enum SoldierType { Sword = 0, Bow = 1 }

/// `GoodProperty.projectileType` (properties-data.md §2.4): 1 is not set by any script (the catapult stone, set in
/// code, military.md §2.1).
public enum ProjectileType { None = -1, Arrow = 0, CatapultStone = 1, Bolt = 2, SlingStone = 3 }

/// `BuildingProperty.workingMode` (`buildings.lua` `BuildingWorkingMode_*`; properties-data.md §2.5).
public enum BuildingWorkingMode
{
    Foresting = 0,
    Mining = 1,
    Farming = 2,
    Fishing = 3,
    SettlerBreeding = 4,
    Catapult = 5,
    Producing = 6,
    Hunting = 7,
    Idling = 8,
    Sacrifice = 9,
    AnimalBreeding = 10,
    Scholar = 11,
}

/// `DoodadProperty.type` (`doodad_Type_*`; properties-data.md §2.6).
public enum DoodadType { Landscape = 0, Sign = 1 }

/// `SpRecord.type` (`SpawnType_*`; properties-data.md §2.6): -1 creates nothing.
public enum SpawnType { None = -1, Resource = 0, Animal = 1 }

/// `SoundProperty.type` (`SoundType_*`; properties-data.md §2.9).
public enum SoundType { Ambient = 0, Music = 1, Gui = 2, Sound = 3 }

/// `SacrificeProperty.target` (`Target_*`; properties-data.md §2.7).
public enum SacrificeTarget { Owner = 0, Enemies = 1 }

/// `SacrificeProperty.category` (`SacrificeCategory_*`; properties-data.md §2.7): the AI's trigger class.
public enum SacrificeCategory { Economic = 0, Military = 1, Navy = 2, Fight = 3, Exchange = 4 }

/// The effect types of a sacrifice (`Effect_*`; properties-data.md §2.7, §3.9): below 15 modifiers while it runs,
/// above 15 one-shot actions.
public enum SacrificeEffectType
{
    NoEffect = 0,
    CarrierSpeed = 1,
    SoldierArmor = 2,
    SoldierDamage = 3,
    ProductionSpeed = 4,
    ArcherAttackSpeed = 5,
    ArcherHitChance = 6,
    MinerNeedNoFood = 7,
    SoldierSpeed = 8,
    ShipSpeed = 9,
    PeaceTime = 10,
    BuildingArmor = 11,
    CornDoubleProduction = 12,
    WorkerPause = 13,
    ExpandTerritory = 14,
    FunctionSpawnSoldier = 1000,
    FunctionGoodExchange = 1001,
    FunctionSoldierHeal = 1003,
    FunctionExploreEnemy = 1004,
    FunctionExploreHarbors = 1005,
    FunctionRunScript = 1006,
    FunctionExploreMap = 1007,
    FunctionDestroyShips = 1008,
}

/// `AiProperty.militaryMode` (`AI_MilitaryMode_*`; properties-data.md §2.8).
public enum AiMilitaryMode { Safe = 0, Normal = 1, Aggressive = 2 }
