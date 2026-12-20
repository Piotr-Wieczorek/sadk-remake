using System.Runtime.CompilerServices;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// The registry lookups of the computer players (ai-player.md §6): goods and building types by their original id, as the
/// original's <c>PropertiesDb::GetGoodProperty</c> / <c>GetBuildingProperty</c> resolve the ids the AI keeps, and the tribe's
/// "first building with property X" searches (S 0059f580 .. S 0059fb80, S 00592c40), which walk the tribe's building list in
/// script order. A mod's computer player task reads the registry through it (the player's <see cref="AiPlayer.Data"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class AiData
{
    readonly Registry? registry;
    readonly Economy.IAiBuildingRoleRule buildingRoles;
    // the entries by original id as the registry answers them (definitions are read-only after the data stage); a miss is
    // kept too
    readonly Dictionary<int, RegistryEntry?> goods = new(), buildings = new();

    /// <summary>
    /// The lookups over a registry; the building roles of the match's <c>ai.buildingRole</c> (<paramref name="buildingRoles"/>),
    /// the original's without one.
    /// </summary>
    public AiData(Registry? registry, Economy.IAiBuildingRoleRule? buildingRoles = null)
    {
        this.registry = registry;
        this.buildingRoles = buildingRoles ?? Economy.CoreGameAiBuildingRole.Instance;
    }

    /// <summary>
    /// The match's <c>ai.buildingRole</c> (<see cref="Economy.IAiBuildingRoleRule"/>; the original's without one).
    /// </summary>
    public Economy.IAiBuildingRoleRule BuildingRoles => buildingRoles;

    /// <summary>
    /// The building type has the role (<see cref="Economy.AiRoleNames"/>) by the match's <c>ai.buildingRole</c>
    /// (<see cref="Economy.IAiBuildingRoleRule"/>).
    /// </summary>
    public bool HasRole(BuildingDef type, string role) => buildingRoles.Has(new Economy.AiBuildingRoleQuery(type, role));

    /// <summary>
    /// The original id of a reference (<c>-1</c> for none).
    /// </summary>
    public static int IdOf(Ref? r) => r is null ? -1 : r.Entry?.Id ?? r.OriginalId ?? -1;

    /// <summary>
    /// The original id of a definition (<c>-1</c> for none).
    /// </summary>
    public static int IdOf(Def? d) => d?.Entry?.Id ?? -1;

    /// <summary>
    /// <c>PropertiesDb::GetGoodProperty(id)</c>; null when the registry has no such good.
    /// </summary>
    public GoodDef? Good(int id) => GoodEntry(id)?.Definition as GoodDef;

    public RegistryEntry? GoodEntry(int id) => Entry(goods, BaseKinds.Good, id);

    /// <summary>
    /// <c>PropertiesDb::GetBuildingProperty(id)</c>; null when the registry has no such type.
    /// </summary>
    public BuildingDef? Building(int id) => BuildingEntry(id)?.Definition as BuildingDef;

    public RegistryEntry? BuildingEntry(int id) => Entry(buildings, BaseKinds.Building, id);

    RegistryEntry? Entry(Dictionary<int, RegistryEntry?> known, string kind, int id)
    {
        if (id == -1) return null;
        if (known.TryGetValue(id, out var cached)) return cached;
        var entry = registry is { } r && r.TryGetKind(kind, out _) && r.TryGetById(kind, id, out var e) ? e : null;
        known[id] = entry;
        return entry;
    }

    /// <summary>
    /// <c>PropertiesDb::GetAiProperty(id)</c> S 005476e0: the profile with the original id, null when there is none.
    /// </summary>
    public AiProfileDef? Profile(int id) =>
        registry is { } r && r.TryGetKind(BaseKinds.AiProfile, out _) && r.TryGetById(BaseKinds.AiProfile, id, out var e)
            ? e.Definition as AiProfileDef : null;

    // the ids of a definition's goods, made at the first question and kept with the definition: a definition does not change
    // once the data stage froze it, and the AI asks these lists every few ticks (the walk allocates nothing)
    static readonly ConditionalWeakTable<GoodDef, int[]> goodInputs = new();
    static readonly ConditionalWeakTable<BuildingDef, int[]> buildingInputs = new();
    static readonly ConditionalWeakTable<TribeDef, int[]> tribeGoods = new();

    /// <summary>
    /// The input goods of a good (<c>gp_addCost</c>, GoodProperty +0x04) as ids, in list order. The array is kept: read it,
    /// never write it.
    /// </summary>
    public static int[] InputsOf(GoodDef? good) =>
        good is null ? [] : goodInputs.GetValue(good, static g => g.Costs.Select(c => IdOf(c.Good)).ToArray());

    /// <summary>
    /// The goods of a building type's recipe (its slot-0 product's costs, or the type's own: <see cref="ProductionSection.Inputs"/>).
    /// The array is kept: read it, never write it.
    /// </summary>
    public static int[] InputsOf(BuildingDef b) =>
        buildingInputs.GetValue(b, static d => d.Production.Inputs().Select(c => IdOf(c.Good)).ToArray());

    /// <summary>
    /// The slot-0 product of a building type (<c>BuildingProperty::GetGoods(0)</c>), <c>-1</c> when it has none.
    /// </summary>
    public static int Product0(BuildingDef b) => b.Production.Product is { Good: { } g, Amount: > 0 } ? IdOf(g) : -1;

    /// <summary>
    /// <c>BuildingProperty::HasGoods(slot)</c> and the slot's good and amount.
    /// </summary>
    public static (int Good, int Amount) Product(BuildingDef b, int slot)
    {
        var p = slot == 0 ? b.Production.Product : b.Production.SecondProduct;
        return p is { Good: { } g } ? (IdOf(g), p.Amount) : (-1, 0);
    }

    /// <summary>
    /// <c>HasGoods(slot)</c>: the slot names a good.
    /// </summary>
    public static bool HasProduct(BuildingDef b, int slot) => Product(b, slot).Good != -1;

    /// <summary>
    /// The good the planting deposit of a type plants (<c>BuildingProperty</c> +0xd4 → <c>DepositProperty.good</c> +0x3c;
    /// <c>PropertyKeyD4_GetField3C</c>), <c>-1</c> without one.
    /// </summary>
    public static int PlantedGood(BuildingDef b) => b.Production.PlantingDeposit?.Entry?.Definition is DepositDef d ? IdOf(d.Good) : -1;

    /// <summary>
    /// The tribe's building types in script order (<c>tp_addBuilding</c>, TribeProperty +0x40).
    /// </summary>
    public static IEnumerable<BuildingDef> BuildingsOf(TribeDef tribe) =>
        tribe.Buildings.Select(r => r.Entry?.Definition as BuildingDef).Where(b => b is not null)!;

    /// <summary>
    /// The tribe's goods in script order (<c>tp_addGood</c>, TribeProperty +0x20). The array is kept: read it, never write it.
    /// </summary>
    public int[] GoodsOf(TribeDef tribe) => tribeGoods.GetValue(tribe, static t => t.Goods.Select(IdOf).ToArray());

    /// <summary>
    /// <c>NAI_FindProducerBuilding</c> S 00592c40: the first building of the tribe that produces the good in slot 0 or 1.
    /// </summary>
    public static BuildingDef? FindProducer(TribeDef tribe, int good, Func<BuildingDef, bool>? filter = null) =>
        BuildingsOf(tribe).FirstOrDefault(b => (filter is null || filter(b)) && (Product(b, 0).Good == good || Product(b, 1).Good == good));

    /// <summary>
    /// The inputs of the tribe's construction good (<c>tp_setConstructionGoodId</c>, +0xb4) as ids: <c>C</c> of §3.3.
    /// </summary>
    public static IReadOnlyList<int> ConstructionInputs(TribeDef tribe) =>
        tribe.ConstructionGood?.Entry?.Definition is GoodDef g ? InputsOf(g) : Array.Empty<int>();

    /// <summary>
    /// Every good in both cost lists of a building type (<c>bp_addFrameCost</c> +0x58, <c>bp_addCost</c> +0x68), each
    /// counted <c>times</c> times.
    /// </summary>
    public static Dictionary<int, int> CostSet(BuildingDef b, int times)
    {
        var set = new Dictionary<int, int>();
        foreach (var list in new[] { b.Construction.FrameCost, b.Construction.Cost })
            foreach (var c in list)
            {
                int id = IdOf(c.Good);
                set[id] = set.GetValueOrDefault(id) + c.Amount * times;
            }
        return set;
    }

    /// <summary>
    /// <c>NVillage::Military::IsMilitaryBuilding</c> as the AI reads it: a soldier limit and a territory range (ai-player.md §2.3).
    /// </summary>
    public static bool IsMilitary(BuildingDef b) => b.Military.SoldierLimit != 0 && b.Military.TerritoryRange > 0;
}

/// <summary>
/// The AI's integer positions (<c>CellPosition</c> 16 x 16, <c>LowResPosition</c> 8 x 8, <c>ResourcePosition</c> 4 x 4;
/// ai-player.md §2.2): x and y, (−1, −1) for none. Map positions convert with a signed division rounding towards zero, as
/// <c>CellPosition::ctor_FromWorldPos</c> S 00597bb0 does (<c>(v + (v &gt;&gt; 31 &amp; 15)) &gt;&gt; 4</c>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct GridPos(int X, int Y)
{
    public static GridPos None => new(-1, -1);

    public bool IsValid => X >= 0 && Y >= 0;

    /// <summary>
    /// <c>CellPosition::ctor_FromWorldPos</c> S 00597bb0: the AI cell of a map position.
    /// </summary>
    public static GridPos CellOf(MapPos p) => new(p.X / 16, p.Y / 16);

    /// <summary>
    /// <c>LowResPosition::ctor</c>: the 8 x 8 low-res cell of a map position.
    /// </summary>
    public static GridPos LowResOf(MapPos p) => new(p.X / 8, p.Y / 8);

    /// <summary>
    /// The 4 x 4 resource cell of a map position.
    /// </summary>
    public static GridPos ResourceOf(MapPos p) => new(p.X / 4, p.Y / 4);

    public override string ToString() => $"({X}, {Y})";
}
