using Core.Game.Logic;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A product picture of the production box (<c>product0</c>, <c>product1</c>, <c>AlphaFanPicture</c>): the good its tooltip
/// names, the icon's name in <c>iconconfig.xml &lt;Goods&gt;</c> and the fan's progress (1 full).
/// </summary>
public sealed record ProductSlot(RegistryEntry Good, string IconName, float Progress);

/// <summary>
/// What an info box shows, from the world's views (ingame-ui.md §3.6, "What each box shows"): the headline (a text key: the
/// box's own from the layout, else the building's name), the help button's tooltip, and per kind:
/// <list type="bullet">
/// <item><description>flag (<c>InfoBoxFlag::Update</c> S 00638b10): the goods lying at the flag, one entry per package
/// (<see cref="FlagGoods"/>), and per stack in <see cref="Goods"/>;</description></item>
/// <item><description>construction (<c>InfoBoxConstruction::Update</c> S 006397e0): the building, the progress, the material
/// list (<see cref="List"/>) and the builder (<see cref="Worker"/>);</description></item>
/// <item><description>production and mine (<c>InfoBoxProduction::Update</c> S 00635c50): the input list with its visible slots,
/// the worker, the products, the productivity and whether the input column is left out;</description></item>
/// <item><description>store (<c>InfoBoxDepot::Update</c> S 00633b60): the tribe's wares with their stock, the collection flags;</description></item>
/// <item><description>other buildings (<c>InfoBoxBuildingDefault::Update</c> S 00631d80): the worker.</description></item>
/// </list>
/// </summary>
public sealed record InfoBoxContent(int Kind, string Headline, string? Help, BuildingDef? Building, float? Progress,
    IReadOnlyList<(RegistryEntry Good, int Count)> Goods)
{
    /// <summary>
    /// The box's good list: the construction's material, the production's inputs, the store's wares.
    /// </summary>
    public IReadOnlyList<GoodSlot> List { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// The production's input slots shown (<c>stockLimit</c> × the inputs, S 00635c50); −1 for the other lists, which show
    /// every entry.
    /// </summary>
    public int ListSlots { get; init; } = -1;

    /// <summary>
    /// The worker button's entry (the builder of a site, the worker of a building).
    /// </summary>
    public GoodSlot? Worker { get; init; }

    public ProductSlot? Product0 { get; init; }
    public ProductSlot? Product1 { get; init; }

    /// <summary>
    /// The building's productivity statistic (<c>NLogic::Statistics::GetProductivity</c> S 005373b0: −1 for a building without
    /// an entry).
    /// </summary>
    public float? Productivity { get; init; }

    /// <summary>
    /// The production box without its input column (S 00635c50: <c>stockLimit</c> &lt; 1, or a mine whose owner's mines need
    /// no food).
    /// </summary>
    public bool NoEntry { get; init; }

    /// <summary>
    /// The military and barracks boxes' content (<see cref="InfoBoxMilitary"/>), null for the other kinds.
    /// </summary>
    public MilitaryBoxContent? Military { get; init; }

    /// <summary>
    /// The sacrifice boxes' content (<see cref="InfoBoxSacrifice"/>), null for the other kinds.
    /// </summary>
    public SacrificeBoxContent? Sacrifice { get; init; }

    /// <summary>
    /// The store's collection flags (<c>GoodFlags</c>): a ware's arrow shows while its flag is on.
    /// </summary>
    public IReadOnlyDictionary<RegistryEntry, bool> Flags { get; init; } = new Dictionary<RegistryEntry, bool>();

    /// <summary>
    /// The content of the box of <paramref name="kind"/> for the selected object; <paramref name="boxHeadline"/> is the
    /// layout's headline of that box (empty when the layout gives none).
    /// </summary>
    public static InfoBoxContent For(IWorldView world, int kind, SelectionTarget target, string boxHeadline)
    {
        var goods = new List<(RegistryEntry, int)>();
        string? help = null;
        string headline = boxHeadline;
        if (target.Kind == GameSelection.Flag && world.TryGet<IFlagView>(target.Id, out var flag))
        {
            // InfoBoxFlag S 00638b10: the goods lying at the flag; the help text of a flag or of a harbour flag
            help = flag.Harbour.IsValid ? "!Infobox_Harbor_Help" : "!Infobox_Flag_Help";
            var stacks = new List<FlagStackView>();
            if (world.View<IStreetNetView>() is { } net && net.StacksOf(target.Id, stacks))
                foreach (var s in stacks)
                    if (s.Good is { } g && s.Count > 0) goods.Add((g, s.Count));
            return new InfoBoxContent(kind, headline, help, null, null, goods) { List = FlagGoods(world, target.Id) };
        }
        else if (target.Kind == GameSelection.Building && world.TryGet<IBuildingView>(target.Id, out var b))
        {
            var building = b.Type?.Definition as BuildingDef;
            if (headline.Length == 0 && building is not null) headline = building.Name;
            var content = new InfoBoxContent(kind, headline, help, building, null, goods);
            return kind switch
            {
                // InfoBoxConstruction reads the effective construction (S 0055bf90): the upgrade's while one runs
                SelectionKind.Construction => Construction(world, b, content with
                {
                    Progress = b.Upgrading ? ProgressOf(b.UpgradeRemainingA, b.UpgradeRemainingB) : ProgressOf(b.RemainingA, b.RemainingB),
                }),
                SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine => Production(world, b, content),
                SelectionKind.Depot => Depot(world, b, content),
                SelectionKind.BuildingDefault or SelectionKind.BuildingDefaultScholar => content with { Worker = WorkerOf(b) },
                SelectionKind.TerritoryBuilding or SelectionKind.Casern => InfoBoxMilitary.Content(world, b, content),
                SelectionKind.SacrificeSelect or SelectionKind.SacrificeRunning => InfoBoxSacrifice.Content(world, b, content),
                _ => content,
            };
        }
        return new InfoBoxContent(kind, headline, help, null, null, goods);
    }

    /// <summary>
    /// The flag box's good list (<c>GoodList::SetFromFlagGoods</c> S 0064a9b0): the flag's six stacks in order, each stack's
    /// packages in order, one entry per package that lies on the flag (<c>placedOnFlag</c>, package +0x70; a package a
    /// carrier has already taken in hand stays in its stack until it is detached, and is left out): the good, amount 1, the
    /// package as the unit the button focuses. The flag box shows no counts (<c>InfoBoxFlag::ctor</c> S 00638850 clears
    /// <c>aggregate</c>), so three planks are three plank icons. The views give a stack's good and size, not its packages: a
    /// stack's entries take the placed packages of its good on the flag in id order [inferred: the order within a stack, and
    /// which of two stacks of one good a package that is in hand belongs to, are not in the views].
    /// </summary>
    public static List<GoodSlot> FlagGoods(IWorldView world, EntityId flag)
    {
        var list = new List<GoodSlot>();
        var stacks = new List<FlagStackView>();
        if (!world.TryGet<IFlagView>(flag, out var f) || world.View<IStreetNetView>() is not { } net || !net.StacksOf(flag, stacks)) return list;
        if (!stacks.Any(s => s.Good is not null && s.Count > 0)) return list;
        var ids = new List<EntityId>();
        world.Query(EntityKind.Package, new GridRect(f.Cell.X, f.Cell.Y, f.Cell.X, f.Cell.Y), ids);
        var placed = new Dictionary<RegistryEntry, Queue<EntityId>>();
        foreach (var id in ids)
            if (world.TryGet<IPackageView>(id, out var p) && p.Flag == flag && p.PlacedOnFlag)
            {
                if (!placed.TryGetValue(p.Good, out var q)) placed[p.Good] = q = new Queue<EntityId>();
                q.Enqueue(id);
            }
        foreach (var s in stacks)
        {
            if (s.Good is not { } good || !placed.TryGetValue(good, out var q)) continue;
            for (int i = 0; i < s.Count && q.Count > 0; i++) list.Add(new GoodSlot(good, Amount: 1, Unit: q.Dequeue()));
        }
        return list;
    }

    /// <summary>
    /// The construction box (S 006397e0): the material list (<c>GoodList::SetFromBuildingConstruction</c> S 0064b240 into
    /// <c>SetFromCountMapAndPendingGoods</c> S 0064a3b0): one entry per unit in the site's stock, in good order, amount 1; then
    /// one per open request of the building, in filing order: on its way (a package serves it) amount 1 with the arrow, else
    /// amount 0 marked "not available". The worker button shows the tribe's builder (<c>TribeProperty+0xc0</c>,
    /// <c>tp_setConstructor</c>).
    /// </summary>
    static InfoBoxContent Construction(IWorldView world, IBuildingView b, InfoBoxContent content)
    {
        var list = new List<GoodSlot>();
        foreach (var (good, n) in b.SiteStock)
            for (int i = 0; i < n; i++) list.Add(new GoodSlot(good, Amount: 1));
        AddRequests(b, list, null);
        GoodSlot? builder = TribeOf(world, b)?.Constructor?.Entry is { } c ? new GoodSlot(c) : null;
        return content with { List = list, Worker = builder };
    }

    /// <summary>
    /// The production box (S 00635c50). The productivity is the statistic's value (the percent text truncates it, the bar takes
    /// it as is). The input list holds the units of the input and output stock (merged in good order) and the open requests,
    /// both kept to the goods of the product's cost list when it has one (a cost good of type 3, <c>EitherGroup</c>, stands for
    /// its own cost list as often as its amount); the list is sorted [inferred: by good order; <c>nMenu_GoodList_CompareEntries</c>
    /// S 00648d10 was not read] and shows <c>stockLimit</c> × the cost entries. Product 0 is the product (its fan full: the work
    /// cycle's progress is not in the views) or, for a planter, the planted deposit's good with the <c>ForesterTree</c> icon;
    /// product 1 the second product.
    /// </summary>
    static InfoBoxContent Production(IWorldView world, IBuildingView b, InfoBoxContent content)
    {
        if (content.Building is not { } def) return content;
        var p = def.Production;
        float productivity = world.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(b.Id, out var v) ? v : -1f;
        bool minesWithoutFood = def.Size == 8 && (int)p.WorkingMode == 6
            && world.View<IPlayersView>()?.PlayerOf(b.Owner) is { MinesNeedFood: false };
        var costs = InputList(p.Product.Good?.Entry?.Definition as GoodDef);
        var filter = costs.Count > 0 ? new HashSet<RegistryEntry>(costs.Select(c => c.Good)) : null;
        var list = new List<GoodSlot>();
        var stock = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        foreach (var (good, n) in b.InputStock.Concat(b.OutputStock)) stock[good] = stock.GetValueOrDefault(good) + n;
        foreach (var (good, n) in stock)
            if (filter is null || filter.Contains(good))
                for (int i = 0; i < n; i++) list.Add(new GoodSlot(good, Amount: 1));
        AddRequests(b, list, filter);
        var sorted = list.Select((e, i) => (e, i)).OrderBy(x => x.e.Good!, GoodOrder.Instance).ThenBy(x => x.i).Select(x => x.e).ToList();
        ProductSlot? product0 = null, product1 = null;
        if (p.Product.Good?.Entry is { Definition: GoodDef pd } pe) product0 = new ProductSlot(pe, pd.Name, 1f);
        else if (p.PlantingDeposit?.Entry?.Definition is DepositDef { Good.Entry: { Definition: GoodDef } de })
            product0 = new ProductSlot(de, ForesterTreeIcon, 1f);
        if (p.SecondProduct.Good?.Entry is { Definition: GoodDef sd } se) product1 = new ProductSlot(se, sd.Name, 1f);
        return content with
        {
            List = sorted, ListSlots = p.StockLimit * costs.Count, Worker = WorkerOf(b), Product0 = product0, Product1 = product1,
            Productivity = productivity, NoEntry = p.StockLimit < 1 || minesWithoutFood,
        };
    }

    /// <summary>
    /// The icon a planter's product shows (<c>IconConfig</c>'s forester tree icon, <c>iconconfig.xml &lt;Goods&gt;&lt;ForesterTree&gt;</c>).
    /// </summary>
    public const string ForesterTreeIcon = "ForesterTree";

    /// <summary>
    /// A product's cost list as the production box filters by it: each entry, a good of type 3 replaced by its own cost list
    /// once per unit of its amount (S 00635c50).
    /// </summary>
    public static List<(RegistryEntry Good, int Amount)> InputList(GoodDef? product)
    {
        var list = new List<(RegistryEntry, int)>();
        if (product is null) return list;
        foreach (var c in product.Costs)
        {
            if (c.Good?.Entry is not { } entry) continue;
            if (entry.Definition is GoodDef { Type: GoodType.EitherGroup } group)
            {
                for (int i = 0; i < c.Amount; i++)
                    foreach (var inner in group.Costs)
                        if (inner.Good?.Entry is { } e) list.Add((e, inner.Amount));
            }
            else list.Add((entry, c.Amount));
        }
        return list;
    }

    /// <summary>
    /// The store box (S 00633b60; <c>GoodList::SetFromGoodIdVector</c> S 0064a150 with type filter 0): every good of the owner's
    /// tribe (<c>tp_addGood</c> order) of type <c>Ware</c>, with its count in the store's output stock and, after a <c>+</c>, its
    /// requests that a package serves [inferred: <c>NeedGoods::CountRequestedByAssignment</c> was not read]; the arrow shows the
    /// collection flag. The tribe's special good (the first cost of the second carrier, <c>GetSecondCarrierFirstCostGoodId</c>)
    /// counts the store's settlers of the second carrier's type after its <c>+</c> instead.
    /// </summary>
    static InfoBoxContent Depot(IWorldView world, IBuildingView b, InfoBoxContent content)
    {
        if (TribeOf(world, b) is not { } tribe) return content;
        var list = new List<GoodSlot>();
        var stock = b.OutputStock.ToDictionary(kv => kv.Key, kv => kv.Value);
        var requests = b.Requests;
        var second = tribe.SecondCarrier?.Entry;
        var special = second?.Definition is GoodDef carrier ? carrier.Costs.FirstOrDefault()?.Good?.Entry : null;
        foreach (var r in tribe.Goods)
        {
            if (r.Entry is not { Definition: GoodDef { Type: GoodType.Ware } } good) continue;
            int extra = requests.Count(q => q.Good == good && q.OnTheWay);
            if (good == special)
                extra = b.DepotSettlers.Count(id => world.TryGet<ISettlerView>(id, out var s) && s.Type == second);
            list.Add(new GoodSlot(good, Amount: stock.GetValueOrDefault(good), Extra: extra));
        }
        return content with { List = list, Flags = b.GoodFlags.ToDictionary(kv => kv.Key, kv => kv.Value) };
    }

    // the building's open requests (the depot's NeedGoods +0x44), in filing order, kept to the filter's goods
    static void AddRequests(IBuildingView b, List<GoodSlot> list, HashSet<RegistryEntry>? filter)
    {
        foreach (var r in b.Requests)
        {
            if (filter is not null && !filter.Contains(r.Good)) continue;
            list.Add(r.OnTheWay ? new GoodSlot(r.Good, Amount: 1, Arrow: true, Unit: r.Package) : new GoodSlot(r.Good, NotAvailable: true));
        }
    }

    /// <summary>
    /// <c>GoodButton::SetFromBuildingWorker</c> S 006308b0: the type's worker (<c>BuildingProperty+0x90</c>), amount 1 with a
    /// worker, else 0 and marked "not available"; the unit is the first worker.
    /// </summary>
    static GoodSlot? WorkerOf(IBuildingView b)
    {
        if ((b.Type?.Definition as BuildingDef)?.Production.Worker?.Entry is not { } worker) return null;
        bool has = b.WorkerCount > 0;
        var unit = has && b.Workers.Count > 0 ? b.Workers[0] : EntityId.None;
        return new GoodSlot(worker, Amount: has ? 1 : 0, NotAvailable: !has, Unit: unit);
    }

    static TribeDef? TribeOf(IWorldView world, IBuildingView b) => world.View<IPlayersView>()?.PlayerOf(b.Owner).Tribe?.Definition as TribeDef;

    /// <summary>
    /// The construction box's progress (<c>InfoBoxConstruction</c> S 006397e0): <c>((1 − a) + (1 − b)) / 2</c> of the two
    /// remaining fractions.
    /// </summary>
    public static float ProgressOf(float remainingA, float remainingB) => ((1f - remainingA) + (1f - remainingB)) / 2f;

    /// <summary>
    /// The construction's progress as the box writes it (S 006397e0: <c>"%.0f%%"</c> of progress × 100, rounded [inferred:
    /// half away from zero, as the CRT's <c>printf</c> of the time]).
    /// </summary>
    public static string Percent(float progress) =>
        Math.Round((double)(progress * 100f), MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The production box's percent text (S 00635c50): the productivity × 100 truncated (<c>__ftol2</c>), then <c>%</c>.
    /// </summary>
    public static string ProductivityPercent(float productivity) => $"{(long)(productivity * 100f)}%";
}
