using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Rendering.Panels;
using Core.Game.Settlers;
using Core.Game.Village;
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
/// <item><description>other buildings (<c>InfoBoxBuildingDefault::Update</c> S 00631d80): the worker;</description></item>
/// <item><description>ship and ship route (<c>InfoBoxShip::Update</c> S 0063c100, <c>InfoBoxShipRoute::Update</c> S 0063cb70):
/// <see cref="Ship"/>.</description></item>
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
    /// The castle's soldier tab (S 00633b60): shown only for a type that is a store, a barracks and a territory building
    /// (property bytes <c>+0x54</c>, <c>+0xf1</c>, <c>+0xf5</c>).
    /// </summary>
    public bool SoldiersTab { get; init; }

    /// <summary>
    /// The castle's soldier lists <c>soldiers0</c> (sword) and <c>soldiers1</c> (bow), one entry per level of the tribe
    /// (<c>SoldierLevelRange</c> ascending): the soldier good, its count in the store plus the castle's soldiers of that level and
    /// kind that are in it (<c>Soldiers::CountSoldiersOfLevelAndKind</c> S 00566380, fights ignored), and after a <c>+</c> the
    /// settlers of that good the building references (<c>ReferencesSettler::CountByPropertyId</c>); empty when the tab is hidden.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<GoodSlot>> DepotSoldiers { get; init; } = Array.Empty<IReadOnlyList<GoodSlot>>();

    /// <summary>
    /// The catapult box's content (<see cref="InfoBoxCatapult"/>), null for the other kinds.
    /// </summary>
    public CatapultBoxContent? Catapult { get; init; }

    /// <summary>
    /// The fight box's content (<see cref="InfoBoxFight"/>), null for the other kinds.
    /// </summary>
    public FightBoxContent? Fight { get; init; }

    /// <summary>
    /// The ship box's and the ship-route box's content (<see cref="InfoBoxShips"/>), null for the other kinds.
    /// </summary>
    public ShipBoxContent? Ship { get; init; }

    /// <summary>
    /// The content of the box of <paramref name="kind"/> for the selected object; <paramref name="boxHeadline"/> is the
    /// layout's headline of that box (empty when the layout gives none); <paramref name="local"/> is the local player (the fight
    /// box shows its name).
    /// </summary>
    public static InfoBoxContent For(IWorldView world, int kind, SelectionTarget target, string boxHeadline, int local = -1)
    {
        var goods = new List<(RegistryEntry, int)>();
        string? help = null;
        string headline = boxHeadline;
        if (target.Kind == GameSelection.Flag && world.TryGet<IFlagView>(target.Id, out var flag))
        {
            // InfoBoxFlag S 00638b10: the goods lying at the flag; the help text of a harbour flag or of a flag
            // [known] InfoBoxFlag::UpdateHelpText S 00638a20: the selected flag's harbour unique (+0x17c, its high dword) negative →
            // !Infobox_Flag_Help, else !Infobox_Harbor_Help, through InfoBox::SetHelpText S 006314d0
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
            if (building is not null && (HeadlineFromBuilding(kind) || headline.Length == 0)) headline = building.Name;
            var content = new InfoBoxContent(kind, headline, help, building, null, goods);
            return kind switch
            {
                SelectionKind.Construction => Construction(world, b, content with { Progress = ConstructionProgress(world, b) }),
                SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine => Production(world, b, content),
                SelectionKind.Depot => Depot(world, b, content),
                SelectionKind.Catapult => InfoBoxCatapult.Content(world, b, content),
                SelectionKind.BuildingDefault or SelectionKind.BuildingDefaultScholar => content with { Worker = WorkerOf(world, b) },
                SelectionKind.TerritoryBuilding or SelectionKind.Casern => InfoBoxMilitary.Content(world, b, content),
                SelectionKind.SacrificeSelect or SelectionKind.SacrificeRunning => InfoBoxSacrifice.Content(world, b, content),
                SelectionKind.Fight => InfoBoxFight.Content(world, b, content, local),
                _ => content,
            };
        }
        if (kind is SelectionKind.Ship or SelectionKind.ShipRoute) return InfoBoxShips.Content(world, kind, target, headline, local);
        return new InfoBoxContent(kind, headline, help, null, null, goods);
    }

    /// <summary>
    /// The boxes whose per-frame update writes the selected building's type name into the headline
    /// (<c>InfoBox::SetHeadlineFromBuilding</c> S 006312f0, called by the updates of BuildingDefault S 00631d80, Catapult S 006329f0,
    /// Depot S 00633b60, Production S 00635c50, TerritoryBuilding S 0063a4b0 and Casern S 0063b590): their headline is the
    /// building's name whatever the layout gives (the barracks' <c>!CASERN</c> is overwritten in the first frame), and it follows
    /// the selection when another building of the same kind is selected, since the box stays (<c>SetSelectionKind</c> S 00616f40
    /// initialises a box only when the kind's box changes). The other boxes keep the layout's headline, a building's name when
    /// the layout gives none.
    /// </summary>
    public static bool HeadlineFromBuilding(int kind) => kind is SelectionKind.BuildingDefault or SelectionKind.BuildingDefaultScholar
        or SelectionKind.Catapult or SelectionKind.Depot or SelectionKind.Production or SelectionKind.ProductionPlain or SelectionKind.Mine
        or SelectionKind.TerritoryBuilding or SelectionKind.Casern;

    /// <summary>
    /// The flag box's good list (<c>GoodList::SetFromFlagGoods</c> S 0064a9b0): the flag's six stacks in order, each stack's
    /// packages in order, one entry per package that lies on the flag (<c>placedOnFlag</c>, package +0x70; a package a
    /// carrier has already taken in hand stays in its stack until it is detached, and is left out): the good, amount 1, the
    /// package as the unit the button focuses. The flag box shows no counts (<c>InfoBoxFlag::ctor</c> S 00638850 clears
    /// <c>aggregate</c>), so three planks are three plank icons. The list is not sorted: <c>SetEntries</c> S 00649100 sorts only
    /// with <c>GoodList+0x1ac</c> set, which the constructor clears (00649543) and the flag box's <c>listGoods</c> (template
    /// <c>goodList</c>) does not set, so the order is stacks 0..5, then push order [known] S 0064a9b0.
    /// </summary>
    public static List<GoodSlot> FlagGoods(IWorldView world, EntityId flag)
    {
        var list = new List<GoodSlot>();
        var stacks = new List<FlagStackView>();
        if (world.View<IStreetNetView>() is not { } net || !net.StacksOf(flag, stacks)) return list;
        foreach (var s in stacks)
            foreach (var id in s.Packages)
                if (world.TryGet<IPackageView>(id, out var p) && p.PlacedOnFlag) list.Add(new GoodSlot(p.Good, Amount: 1, Unit: id));
        return list;
    }

    /// <summary>
    /// The construction box (S 006397e0): the material list (<c>GoodList::SetFromBuildingConstruction</c> S 0064b240 into
    /// <c>SetFromCountMapAndPendingGoods</c> S 0064a3b0): one entry per unit in the site's stock, in good order, amount 1; then
    /// one per open request of the building, in filing order: on its way (a package serves it) amount 1 with the arrow, else
    /// amount 0 marked "not available". The worker button shows the tribe's builder (<c>TribeProperty+0xc0</c>,
    /// <c>tp_setConstructor</c>), maximum 1: with the effective construction's builder (<c>builderRef</c>, <c>+0x30</c>) amount 1,
    /// the builder as the unit, its slot 9 as "moving" and slot 10 as "working" (disassembly 00639a0f..00639ac7); without one
    /// amount 0 and "not available".
    /// </summary>
    static InfoBoxContent Construction(IWorldView world, IBuildingView b, InfoBoxContent content)
    {
        var list = new List<GoodSlot>();
        foreach (var (good, n) in b.SiteStock)
            for (int i = 0; i < n; i++) list.Add(new GoodSlot(good, Amount: 1));
        AddRequests(b, list, null);
        GoodSlot? builder = null;
        if (TribeOf(world, b)?.Constructor?.Entry is { } c)
            builder = world.TryGet<Building>(b.Id, out var site) && site.Builder.IsValid ? SettlerSlot(world, c, site.Builder)
                : new GoodSlot(c, Amount: 0, Max: 1, NotAvailable: true);
        return content with { List = list, Worker = builder };
    }

    /// <summary>
    /// The production box (<c>InfoBoxProduction::Update</c> S 00635c50). The productivity is the statistic's value (the percent
    /// text truncates it, the bar takes it as is). The input list (<c>GoodList::SetFromCountMapAndPendingGoods</c> S 0064a3b0)
    /// holds one unit per good of the input and output stock (merged in good order) and the open requests, both kept to the goods
    /// of the product's inputs (<see cref="ProductInputs"/>, <see cref="LacksGood"/>) when it has any; the list sorts its entries
    /// (the constructor S 00635710 sets <c>sort</c>, <see cref="CompareEntries"/>) and shows <c>stockLimit</c> × the inputs' entries
    /// of its 12 buttons. Product 0 is the product or, for a planter, the planted deposit's good with the <c>ForesterTree</c> icon
    /// (its fan full); product 1 the product again when slot 0 makes more than one unit (<c>GetGoods(0)→amount &gt; 1</c>), else the
    /// second product; both fans show <see cref="ProductProgress"/>.
    /// </summary>
    static InfoBoxContent Production(IWorldView world, IBuildingView b, InfoBoxContent content)
    {
        if (content.Building is not { } def) return content;
        var p = def.Production;
        float productivity = world.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(b.Id, out var v) ? v : -1f;
        bool minesWithoutFood = world.View<IWorkBehaviourView>()?.TraitsOf(def).Mine == true
            && world.View<IPlayersView>()?.PlayerOf(b.Owner) is { MinesNeedFood: false };
        // the inputs exist only for a building with a product (HasGoods(0)); an empty list filters nothing
        var inputs = p.Product.Good?.Entry is { Definition: GoodDef product } ? ProductInputs(product) : new List<(RegistryEntry? Good, int Amount)>();
        var list = new List<GoodSlot>();
        var stock = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
        foreach (var (good, n) in b.InputStock.Concat(b.OutputStock)) stock[good] = stock.GetValueOrDefault(good) + n;
        foreach (var (good, n) in stock)
            if (inputs.Count == 0 || !LacksGood(good, inputs))
                for (int i = 0; i < n; i++) list.Add(new GoodSlot(good, Amount: 1));
        foreach (var r in b.Requests)
            if (inputs.Count == 0 || !LacksGood(r.Good, inputs))
                list.Add(r.OnTheWay ? new GoodSlot(r.Good, Amount: 1, Arrow: true, Unit: r.Package) : new GoodSlot(r.Good, NotAvailable: true));
        float progress = ProductProgress(world, b, def);
        ProductSlot? product0 = null, product1 = null;
        if (p.Product.Good?.Entry is { Definition: GoodDef pd } pe) product0 = new ProductSlot(pe, pd.Name, progress);
        else if (p.PlantingDeposit?.Entry?.Definition is DepositDef { Good.Entry: { Definition: GoodDef } de })
            product0 = new ProductSlot(de, ForesterTreeIcon, 1f);
        if (p.Product.Good?.Entry is { Definition: GoodDef again } ae && p.Product.Amount > 1) product1 = new ProductSlot(ae, again.Name, progress);
        else if (p.SecondProduct.Good?.Entry is { Definition: GoodDef sd } se) product1 = new ProductSlot(se, sd.Name, progress);
        return content with
        {
            List = SortEntries(list), ListSlots = p.StockLimit * inputs.Count, Worker = WorkerOf(world, b), Product0 = product0, Product1 = product1,
            Productivity = productivity, NoEntry = p.StockLimit < 1 || minesWithoutFood,
        };
    }

    /// <summary>
    /// The product fans' progress (S 00635c50): 1, or while the type makes goods and is no catapult
    /// (<c>Production::ProducesGoods</c> S 00565550) and its first worker is in a work cycle (<c>Production::IsWorkerInWorkCycle</c>
    /// S 00565740: <c>Worker::IsInWorkCycle</c> S 0065c7d0) that worker's <see cref="Worker.WorkProgress"/>
    /// (<c>Production::GetWorkProgress</c> S 00565770). A presentation read of core.game's settler (no engine view carries it).
    /// </summary>
    public static float ProductProgress(IWorldView world, IBuildingView b, BuildingDef def)
    {
        if (def.Production.Product.Good?.Entry is null || def.Military.Catapult) return 1f;
        if (b.WorkerCount <= 0 || b.Workers.Count == 0 || !world.TryGet<Worker>(b.Workers[0], out var worker) || !worker.IsInWorkCycle) return 1f;
        return worker.WorkProgress;
    }

    /// <summary>
    /// The icon a planter's product shows (<c>IconConfig</c>'s forester tree icon, <c>iconconfig.xml &lt;Goods&gt;&lt;ForesterTree&gt;</c>).
    /// </summary>
    public const string ForesterTreeIcon = "ForesterTree";

    /// <summary>
    /// The product's inputs as the production box builds them (S 00635c50): a copy of the product's cost list
    /// (<c>GoodAmountList_Assign</c> S 0052a530), then for each index in turn an entry whose good is of type 3 (<c>EitherGroup</c>)
    /// is taken out (<c>GoodAmountList_RemoveAmount</c> S 005525b0: its amount subtracted from the first entry of that good, an
    /// entry at 0 replaced by the last one) and the group's own cost list added as often as its amount
    /// (<c>GoodAmountList_AddList</c> S 00552bb0 → <c>AddAmount</c> S 00552aa0: an entry of the same good grows, else one is
    /// appended). The index goes on after a removal, so the entry moved into its place is not looked at. Bavarian gold:
    /// <c>Food Bav Gold</c> × 2 of {pretzel 1, ham 1} gives {pretzel 2, ham 2}, two entries.
    /// </summary>
    public static List<(RegistryEntry? Good, int Amount)> ProductInputs(GoodDef product)
    {
        var list = product.Costs.Select(c => (Good: c.Good?.Entry, c.Amount)).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var (good, amount) = list[i];
            if (good?.Definition is not GoodDef { Type: GoodType.EitherGroup } group) continue;
            RemoveAmount(list, good, amount);
            for (int k = 0; k < amount; k++)
                foreach (var inner in group.Costs) AddAmount(list, inner.Good?.Entry, inner.Amount);
        }
        return list;
    }

    // GoodAmountList_RemoveAmount S 005525b0: the first entry of the good loses the count; at exactly 0 the last entry takes its place
    static void RemoveAmount(List<(RegistryEntry? Good, int Amount)> list, RegistryEntry good, int count)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Good != good) continue;
            int left = list[i].Amount - count;
            list[i] = (good, left);
            if (left == 0)
            {
                list[i] = list[^1];
                list.RemoveAt(list.Count - 1);
            }
            return;
        }
    }

    // GoodAmountList_AddAmount S 00552aa0: an entry of the same good (not −1) grows, else the pair is appended
    static void AddAmount(List<(RegistryEntry? Good, int Amount)> list, RegistryEntry? good, int count)
    {
        for (int i = 0; i < list.Count; i++)
            if (good is not null && list[i].Good == good)
            {
                list[i] = (good, list[i].Amount + count);
                return;
            }
        list.Add((good, count));
    }

    /// <summary>
    /// <c>GoodAmountList_LacksGood</c> S 00649050, the filter of <c>SetFromCountMapAndPendingGoods</c>: true when the list holds no
    /// positive amount of the good (<c>GoodAmountList_HasPositiveAmount</c> S 005523e0); when the list's first entry is a group
    /// (type 2 or 3), the group's own cost list is searched instead; an empty list lacks every good.
    /// </summary>
    public static bool LacksGood(RegistryEntry good, IReadOnlyList<(RegistryEntry? Good, int Amount)> list)
    {
        if (list.Count == 0) return true;
        if (list[0].Good?.Definition is GoodDef { Type: GoodType.WareGroup or GoodType.EitherGroup } group)
            return !group.Costs.Any(c => c.Good?.Entry == good && c.Amount > 0);
        return !list.Any(e => e.Good == good && e.Amount > 0);
    }

    /// <summary>
    /// <c>nMenu_GoodList_CompareEntries</c> S 00648d10, the order <c>GoodList::SetEntries</c> S 00649100 sorts by: the good's id
    /// (signed, <see cref="GoodOrder"/>), then the amount (a "not available" entry, amount 0, before the units), then the arrow
    /// (a unit in stock before one on its way).
    /// </summary>
    public static int CompareEntries(GoodSlot a, GoodSlot b)
    {
        int c = GoodOrder.Instance.Compare(a.Good, b.Good);
        if (c != 0) return c;
        if (a.Amount != b.Amount) return a.Amount < b.Amount ? -1 : 1;
        return a.Arrow == b.Arrow ? 0 : a.Arrow ? 1 : -1;
    }

    /// <summary>
    /// The entries as <c>GoodList::SetEntries</c> S 00649100 sorts them: the CRT's <c>_qsort</c> S 006f7130 (element size 0x38)
    /// with <see cref="CompareEntries"/>, ported as <see cref="CrtQsort"/>, so entries that compare equal (they differ only in
    /// the unit their button focuses) end in the original's order, not in their input order [known].
    /// </summary>
    public static List<GoodSlot> SortEntries(IEnumerable<GoodSlot> entries)
    {
        var list = entries.ToList();
        CrtQsort.Sort(list, CompareEntries);
        return list;
    }

    /// <summary>
    /// The store box (S 00633b60; <c>GoodList::SetFromGoodIdVector</c> S 0064a150 with type filter 0): every good of the owner's
    /// tribe (<c>tp_addGood</c> order) of type <c>Ware</c>, with its count in the store's output stock and, after a <c>+</c>, its
    /// requests that a package serves [known: <c>NeedGoods::CountRequestedByAssignment(needGoods, good, true)</c> S 0064e280,
    /// called from S 0064a150 with the store's <c>NeedGoods</c> (stock +0x44, S 00633b60), counts the requests of the good whose
    /// package reference +0x18/+0x1c is valid (high dword above −1)]; the arrow shows the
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
        content = content with { List = list, Flags = b.GoodFlags.ToDictionary(kv => kv.Key, kv => kv.Value) };
        if (content.Building is not { Depot: true, Military: { Casern: true, TerritoryBuilding: true } }) return content;
        return content with { SoldiersTab = true, DepotSoldiers = CastleSoldiers(world, b) };
    }

    /// <summary>
    /// The castle's two soldier lists (S 00633b60, <see cref="DepotSoldiers"/>): for kind 0 and 1, per level of
    /// <c>SoldierLevelRange(tribe, kind, ascending)</c> the soldier good of <c>MilitaryConfig::GetSoldierId</c>. A presentation read
    /// of core.game's garrison (<see cref="MilitarySystem.IsPresentInBuilding"/>, <see cref="MilitarySystem.LevelOf"/>).
    /// </summary>
    static IReadOnlyList<IReadOnlyList<GoodSlot>> CastleSoldiers(IWorldView world, IBuildingView b)
    {
        var lists = new List<IReadOnlyList<GoodSlot>>();
        var military = world.View<MilitarySystem>();
        var owner = world.View<IPlayersView>()?.PlayerOf(b.Owner).Tribe;
        var stock = b.OutputStock.ToDictionary(kv => kv.Key, kv => kv.Value);
        world.TryGet<Building>(b.Id, out var building);
        for (int kind = 0; kind < 2; kind++)
        {
            var entries = new List<GoodSlot>();
            if (military is not null && owner is not null)
                foreach (int level in SoldierTable.LevelRange(military.Config, owner, kind, true))
                {
                    var good = SoldierTable.GetSoldier(military.Config, owner, kind, level)?.Entry;
                    int present = 0;
                    if (building is not null)
                        foreach (var id in building.Military.Garrison)
                            if (military.SoldierById(id) is { } s && military.IsPresentInBuilding(s, true)
                                && (int?)(s.Profession.Definition as GoodDef)?.Soldier.SoldierType == kind && military.LevelOf(s) == level)
                                present++;
                    int referenced = good is null ? 0 : b.DepotSettlers.Count(id => world.TryGet<IEntityView>(id, out var e) && e.Type == good);
                    entries.Add(new GoodSlot(good, Amount: (good is null ? 0 : stock.GetValueOrDefault(good)) + present, Extra: referenced));
                }
            lists.Add(entries);
        }
        return lists;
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
    /// <c>GoodButton::SetFromBuildingWorker</c> S 006308b0: the type's worker (<c>BuildingProperty+0x90</c>), maximum 1; with a
    /// worker amount 1, the first worker as the unit, "moving" from its slot 9 (<see cref="Settler.HasNotArrived"/>) and "working"
    /// from its slot 10 (<see cref="Settler.IsInWorkCycle"/>); without one amount 0 and marked "not available". The button shows
    /// no count (<c>SetEntry(…, false)</c>).
    /// </summary>
    internal static GoodSlot? WorkerOf(IWorldView world, IBuildingView b)
    {
        if ((b.Type?.Definition as BuildingDef)?.Production.Worker?.Entry is not { } worker) return null;
        if (b.WorkerCount < 1 || b.Workers.Count == 0) return new GoodSlot(worker, Amount: 0, Max: 1, NotAvailable: true);
        return SettlerSlot(world, worker, b.Workers[0]);
    }

    // a present settler on a worker button: amount 1 of 1, its unit, moving (slot 9) and working (slot 10) as the original's
    // virtual calls give them (a presentation read of core.game's settler)
    static GoodSlot SettlerSlot(IWorldView world, Sadk.Engine.Registry.RegistryEntry good, EntityId id)
    {
        world.TryGet<Settler>(id, out var s);
        return new GoodSlot(good, Amount: 1, Max: 1, Moving: s?.HasNotArrived ?? false, Working: s?.IsInWorkCycle ?? false, Unit: id);
    }

    static TribeDef? TribeOf(IWorldView world, IBuildingView b) => world.View<IPlayersView>()?.PlayerOf(b.Owner).Tribe?.Definition as TribeDef;

    /// <summary>
    /// The construction box's progress (<c>InfoBoxConstruction::Update</c> S 006397e0) of the effective construction
    /// (<c>Building::GetConstruction</c> S 0055bf90: the upgrade's while one runs): of a ship-building site whose construction
    /// references a ship (<c>shipRef</c>, <c>Construction +0x50</c>) the ship's two remaining values (<c>(1 − ship+0x4c) +
    /// (1 − ship+0x48)</c>), else the construction's own (<c>(1 − remainingB) + (1 − remainingA)</c>), halved. The ship is a
    /// presentation read of core.game's village (<see cref="VillageSystem.SiteShip"/>).
    /// <para>[TODO] S 006397e0: the box's second branch, a selected ship under construction (game selection kind 5: the progress
    /// of the ship at <c>selection+0x88</c>, the tribe's builder, and the material list of the site the ship's builder works for,
    /// hidden without one) is not built. A click never reaches it: a ship on its slipway selects its site
    /// (<c>MenuSelection_MakeUniqueFromState</c> S 00615a10, <see cref="SelectionRules.Resolve"/>) and a ship's selection kind is 1
    /// or −1 (S 006156a0), never this box's 4.</para>
    /// </summary>
    public static float ConstructionProgress(IWorldView world, IBuildingView b)
    {
        if (b.Upgrading) return ProgressOf(b.UpgradeRemainingB, b.UpgradeRemainingA);
        if (world.TryGet<Building>(b.Id, out var site) && world.View<VillageSystem>()?.SiteShip(site) is { } ship)
            return ProgressOf(ship.RemainingFrame, ship.RemainingMain);
        return ProgressOf(b.RemainingB, b.RemainingA);
    }

    /// <summary>
    /// <c>((1 − a) + (1 − b)) × 0.5</c> of two remaining fractions (S 006397e0).
    /// </summary>
    public static float ProgressOf(float remainingA, float remainingB) => ((1f - remainingA) + (1f - remainingB)) * 0.5f;

    /// <summary>
    /// The construction's progress as the box writes it [known]: S 006397e0 multiplies the float progress by the double 100.0
    /// (007d8ff0) and formats it with <c>vsprintf_s(buf, 0x20, "%.0f%%")</c> (<c>Str_Format32</c> S 0062fda0); the VS2005 CRT's
    /// <c>__fptostr</c> S 00710d2c rounds up when the next digit is 5 or more, half away from zero on these non-negative values.
    /// The x87 runs at 24-bit precision in a match (<c>Fpu_SetDefaultControlWord</c> S 0057b9b0 sets <c>_PC_24</c> every in-game
    /// frame, <c>FrameTick_InGame</c> S 004018e0; the device is created with <c>D3DCREATE_FPU_PRESERVE</c>, S 004d5bf0), so the
    /// product is the float product widened to double.
    /// </summary>
    public static string Percent(float progress) =>
        Math.Round((double)(progress * 100f), MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The production box's percent text (S 00635c50): the productivity × 100 truncated (<c>__ftol2</c>), then <c>%</c>.
    /// </summary>
    public static string ProductivityPercent(float productivity) => $"{(long)(productivity * 100f)}%";
}
