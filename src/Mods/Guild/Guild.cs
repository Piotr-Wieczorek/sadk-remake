using Core.Game;
using Core.Game.Net;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace GuildMod;

/// <summary>
/// The Bavarian guilds' workshops and what they change (the base game's keys, as the original's data names them).
/// </summary>
public static class Guilds
{
    /// <summary>
    /// The pretzel bakery: pretzels from salt and flour; without flour, from salt and corn.
    /// </summary>
    public const string Bakery = "bakerypretzel";

    /// <summary>
    /// The sawmill: planks from wood, and every <see cref="GuildLedger.OffcutEvery"/>th plank one wood of offcuts.
    /// </summary>
    public const string Sawmill = "sawMillBav";

    /// <summary>
    /// The bakery's main input and its alternative.
    /// </summary>
    public const string Flour = "flour", Corn = "corn";

    /// <summary>
    /// The sawmill's second product.
    /// </summary>
    public const string Wood = "wood";

    /// <summary>
    /// How many units of corn a bakery keeps in stock for the days without flour.
    /// </summary>
    public const int CornStock = 2;

    /// <summary>
    /// A guild workshop: its settler orders are served before the others'.
    /// </summary>
    public static bool IsWorkshop(Building b) => b.Is(Bakery) || b.Is(Sawmill);
}

/// <summary>
/// The planks a sawmill made since its last offcut (the component <c>guild.planks</c>, attached to the sawmill at its first
/// plank): saved, loaded and hashed by the world's component store, gone with the sawmill.
/// </summary>
[SlotImplementation(Name)]
public sealed class PlanksType : IComponentType
{
    public const string Name = "guild.planks";

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new Planks();
}

/// <summary>
/// One sawmill's planks since its last offcut.
/// </summary>
public sealed class Planks : SavedComponentState
{
    [Saved] public int Count { get; set; }
}

/// <summary>
/// What the guilds remember, saved, loaded and checksummed by the engine: the bakes on corn and the guild workshops' orders
/// served; the planks each sawmill made since its last offcut are the sawmill's component (<see cref="Planks"/>).
/// </summary>
[SimSystem("guild.ledger", After = "core.game.village")]
public sealed class GuildLedger : GameSystem
{
    /// <summary>
    /// Every how many planks a sawmill's offcuts make one wood.
    /// </summary>
    public const int OffcutEvery = 3;

    /// <summary>
    /// The pretzel bakes on corn instead of flour.
    /// </summary>
    [Saved] public int CornBakes;

    /// <summary>
    /// The settler orders of guild workshops served.
    /// </summary>
    [Saved] public int WorkshopOrdersServed;

    public override void Start(MatchSetup setup)
    {
        On<SettlerOrderServed>(e =>
        {
            if (World.Building(e.Building) is { } b && Guilds.IsWorkshop(b)) WorkshopOrdersServed++;
        });
    }

    /// <summary>
    /// A plank of the sawmill counted; true when its offcuts make a wood now.
    /// </summary>
    public bool CountPlank(Building sawmill)
    {
        if (World.Components.Ensure<Planks>(sawmill.Id, PlanksType.Name) is not { } planks) return false;
        int n = planks.Count + 1;
        planks.Count = n == OffcutEvery ? 0 : n;
        return n == OffcutEvery;
    }
}

/// <summary>
/// The guild workshops' production chains over the cycle below: a pretzel bakery without flour bakes with corn (the base
/// game's rules over the recipe with corn for flour), and keeps a little corn; a sawmill's every third plank brings a wood.
/// </summary>
[SlotImplementation(VillageNames.Production)]
public sealed class GuildWorkshops(IProductionCycle below) : ProductionCycle(below)
{
    public override bool CanStart(in ProductionContext c) =>
        base.CanStart(c) || (OnCorn(c) is { } corn && base.CanStart(c with { Recipe = corn }));

    public override void Start(in ProductionContext c)
    {
        if (!base.CanStart(c) && OnCorn(c) is { } corn && base.CanStart(c with { Recipe = corn }))
        {
            base.Start(c with { Recipe = corn });
            c.World.System<GuildLedger>().CornBakes++;
            return;
        }
        base.Start(c);
    }

    public override void RequestInputs(in ProductionContext c)
    {
        base.RequestInputs(c);
        if (c.Building.Is(Guilds.Bakery)) c.Building.RequestInput(Good(c, Guilds.Corn), Guilds.CornStock);
    }

    protected override IReadOnlyList<(RegistryEntry Good, int Amount)> Products(in ProductionContext c)
    {
        var products = base.Products(c);
        if (!c.Building.Is(Guilds.Sawmill) || !c.World.System<GuildLedger>().CountPlank(c.Building)) return products;
        return [.. products, (Good(c, Guilds.Wood), 1)];
    }

    // the bakery's recipe with corn for flour, while no flour is in its stock; null for any other building
    static List<GoodAmount>? OnCorn(in ProductionContext c)
    {
        if (!c.Building.Is(Guilds.Bakery)) return null;
        var flour = Good(c, Guilds.Flour);
        if (c.Building.InputOf(flour) > 0) return null;
        var corn = Ref<GoodDef>.To(Good(c, Guilds.Corn));
        return c.Recipe.Select(e => ReferenceEquals(e.Good?.Entry, flour) ? e with { Good = corn } : e).ToList();
    }

    static RegistryEntry Good(in ProductionContext c, string key) => c.World.Registry!.Get("good", key);
}

/// <summary>
/// The guild workshops first: among the waiting orders of a building or street (<see cref="OrderCategoryNames.Common"/>, the
/// original's category 0), the oldest of a guild workshop
/// is served before any other; the base game's choice among them, and among the others when no workshop waits.
/// </summary>
[SlotImplementation(VillageNames.Orders)]
public sealed class GuildWorkshopsFirst(ISettlerOrders below) : SettlerOrderService(below)
{
    public override SettlerOrder? Select(in OrderContext c, IReadOnlyList<SettlerOrder> orders, Flag node)
    {
        if (c.Category.Name == OrderCategoryNames.Common)
        {
            var workshops = orders.Where(o => o.Building is { } b && Guilds.IsWorkshop(b)).ToList();
            if (workshops.Count > 0 && base.Select(c, workshops, node) is { } first) return first;
        }
        return base.Select(c, orders, node);
    }
}

/// <summary>
/// The planks per sawmill of a save made before 0.4, a member of the ledger's section there.
/// </summary>
public sealed class PlanksBefore04 : ISaveUpgrade
{
    [Saved] public Dictionary<long, int> Planks = new();

    public void Upgrade(SaveLoad load)
    {
        if (load.Former("guild.ledger") is not { } r) return;
        SavedFields.Load(this, r, null);      // the ledger reads its other members itself
        foreach (var (sawmill, count) in Planks.OrderBy(p => p.Key))
            if (load.World.Components.Ensure<Planks>(new EntityId(sawmill), PlanksType.Name) is { } planks) planks.Count = count;
    }
}
