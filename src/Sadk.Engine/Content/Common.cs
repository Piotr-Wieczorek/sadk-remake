using System.Collections;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// <c>{good, amount}</c> of the original's cost and resource lists and of a building's product slots
/// (properties-data.md §2.3-§2.7). <c>Good</c> null is the original's -1, "no record".
/// </summary>
[ModApi]
public sealed record GoodAmount(Ref<GoodDef>? Good, int Amount);

/// <summary>
/// A <c>{good, amount}</c> list with the original's merging append, <c>GoodAmountList_AddAmount</c> S 00552aa0
/// (properties-data.md §3.2): an entry of the same good gets the amount added, otherwise the pair is appended; entries
/// without a good (-1) never merge. So a good appears at most once and the list keeps first-appearance order.
/// </summary>
[ModApi]
public class GoodAmountList : Freezable, IReadOnlyList<GoodAmount>, IDefCollection
{
    readonly List<GoodAmount> items = new();

    public int Count => items.Count;

    public GoodAmount this[int index] => items[index];

    /// <summary>
    /// <c>GoodAmountList_AddAmount</c>: merge into an entry of the same good, else append.
    /// </summary>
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

    /// <summary>
    /// Sets the amount of a good, appending it when absent.
    /// </summary>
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

    /// <summary>
    /// The amount listed for a good (0 when absent).
    /// </summary>
    public int AmountOf(Ref<GoodDef> good)
    {
        foreach (var e in items)
            if (e.Good is { } g && g.SameTarget(good)) return e.Amount;
        return 0;
    }

    /// <summary>
    /// The amount listed for a resolved good's definition (0 when absent).
    /// </summary>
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

    Type IDefCollection.ItemType => typeof(GoodAmount);

    /// <summary>
    /// The original's merging append (<see cref="AddAmount"/>).
    /// </summary>
    void IDefCollection.AddItem(object? item)
    {
        var a = (GoodAmount)item!;
        AddAmount(a.Good, a.Amount);
    }

    int IDefCollection.RemoveItems(Predicate<object?> match)
    {
        ThrowIfFrozen();
        return items.RemoveAll(i => match(i));
    }

    /// <summary>
    /// The entries in list order, as the list's own struct enumerator: <c>foreach</c> over a <see cref="GoodAmountList"/> makes
    /// no object (through <see cref="IEnumerable{T}"/> it does).
    /// </summary>
    public List<GoodAmount>.Enumerator GetEnumerator() => items.GetEnumerator();

    IEnumerator<GoodAmount> IEnumerable<GoodAmount>.GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}

/// <summary>
/// A cell offset as the original stores it (<c>{float x, float y}</c>).
/// </summary>
[ModApi]
public readonly record struct Position(float X, float Y);

/// <summary>
/// A colour of four bytes (<c>pa_setMiniMapColor</c>: r, g, b, 255).
/// </summary>
[ModApi]
public readonly record struct Rgba(byte R, byte G, byte B, byte A);

/// <summary>
/// <c>GoodProperty.type</c> (<c>Goods.lua</c>; properties-data.md §2.4).
/// </summary>
[ModApi]
public enum GoodType { Invalid = -1, Ware = 0, Settler = 1, WareGroup = 2, EitherGroup = 3 }

/// <summary>
/// <c>GoodProperty.settlerType</c>, Ghidra <c>ESettlerType</c> (<c>Jobs.lua</c>; properties-data.md §2.4); -1 for goods that are not
/// settlers.
/// </summary>
[ModApi]
public enum SettlerType { None = -1, Worker = 0, Constructor = 1, Carrier = 2, Soldier = 3, Specialist = 4, Npc = 5 }

/// <summary>
/// <c>GoodProperty.soldierType</c>: <c>soldierType_Sword</c> 0, <c>soldierType_Bow</c> 1; also the kind index of the soldier tables
/// (properties-data.md §2.4, §3.3).
/// </summary>
[ModApi]
public enum SoldierType { Sword = 0, Bow = 1 }

/// <summary>
/// <c>GoodProperty.projectileType</c> (properties-data.md §2.4): 1 is not set by any script (the catapult stone, set in
/// code, military.md §2.1).
/// </summary>
[ModApi]
public enum ProjectileType { None = -1, Arrow = 0, CatapultStone = 1, Bolt = 2, SlingStone = 3 }

/// <summary>
/// <c>BuildingProperty.workingMode</c> (<c>buildings.lua</c> <c>BuildingWorkingMode_*</c>; properties-data.md §2.5).
/// </summary>
[ModApi]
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

/// <summary>
/// <c>DoodadProperty.type</c> (<c>doodad_Type_*</c>; properties-data.md §2.6).
/// </summary>
[ModApi]
public enum DoodadType { Landscape = 0, Sign = 1 }

/// <summary>
/// <c>SpRecord.type</c> (<c>SpawnType_*</c>; properties-data.md §2.6): -1 creates nothing.
/// </summary>
[ModApi]
public enum SpawnType { None = -1, Resource = 0, Animal = 1 }

/// <summary>
/// <c>SoundProperty.type</c> (<c>SoundType_*</c>; properties-data.md §2.9).
/// </summary>
[ModApi]
public enum SoundType { Ambient = 0, Music = 1, Gui = 2, Sound = 3 }

/// <summary>
/// <c>SacrificeProperty.target</c> (<c>Target_*</c>; properties-data.md §2.7).
/// </summary>
[ModApi]
public enum SacrificeTarget { Owner = 0, Enemies = 1 }

/// <summary>
/// <c>SacrificeProperty.category</c> (<c>SacrificeCategory_*</c>; properties-data.md §2.7): the AI's trigger class.
/// </summary>
[ModApi]
public enum SacrificeCategory { Economic = 0, Military = 1, Navy = 2, Fight = 3, Exchange = 4 }

/// <summary>
/// The effect types of a sacrifice (<c>Effect_*</c>; properties-data.md §2.7, §3.9): below 15 modifiers while it runs,
/// above 15 one-shot actions.
/// </summary>
[ModApi]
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

/// <summary>
/// <c>AiProperty.militaryMode</c> (<c>AI_MilitaryMode_*</c>; properties-data.md §2.8).
/// </summary>
[ModApi]
public enum AiMilitaryMode { Safe = 0, Normal = 1, Aggressive = 2 }
