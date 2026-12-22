using Godot;
using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Rendering.Panels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A box that is its frame only (the street and create-flag boxes): the headline and, for a selected building, its help tip.
/// </summary>
public sealed class FrameBoxPart : InfoBoxPart
{
}

/// <summary>
/// The flag box's content (<see cref="FlagBoxPart"/>): the goods lying at the flag.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class FlagBoxContent : BoxContent
{
    readonly List<FlagStackView> stacks = new();
    readonly List<(RegistryEntry Good, int Count)> goods = new();
    readonly List<GoodSlot> list = new();

    /// <summary>
    /// The flag's stacks that hold goods: the good and the count.
    /// </summary>
    public IReadOnlyList<(RegistryEntry Good, int Count)> Goods => goods;

    /// <summary>
    /// The flag box's good list (<see cref="InfoBoxContent.FlagGoods(IWorldView, EntityId)"/>).
    /// </summary>
    public IReadOnlyList<GoodSlot> List => list;

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        goods.Clear();
        list.Clear();
        if (target.Kind != GameSelection.Flag || !world.TryGet<IFlagView>(target.Id, out var flag)) return;
        // [known] InfoBoxFlag::UpdateHelpText S 00638a20: the selected flag's harbour unique (+0x17c, its high dword) negative →
        // !Infobox_Flag_Help, else !Infobox_Harbor_Help, through InfoBox::SetHelpText S 006314d0
        Help = flag.Harbour.IsValid ? "!Infobox_Harbor_Help" : "!Infobox_Flag_Help";
        InfoBoxContent.FlagGoods(world, target.Id, stacks, list);
        foreach (var s in stacks)
            if (s.Good is { } g && s.Count > 0) goods.Add((g, s.Count));
    }
}

/// <summary>
/// The flag box (<c>InfoBoxFlag</c>, kind 5): the goods lying at the flag (<c>InfoBoxFlag::Update</c> S 00638b10), one entry
/// per package (<see cref="List"/>) and per stack in <see cref="Goods"/>; the help text of a harbour flag or of a flag.
/// </summary>
public sealed class FlagBoxPart : InfoBoxPart<FlagBoxContent>
{
    /// <summary>
    /// The members (<c>InfoBoxFlag::ctor</c> S 00638850: <c>contGoods</c> on the box, <c>textGoods</c> and <c>listGoods</c> on
    /// <c>contGoods</c>, the list made with 12 buttons by <c>GoodList::InitWithItemCount</c> S 0064ab20 and its counts switched
    /// off).
    /// </summary>
    public static readonly BoxMember[] Members =
    {
        new("contGoods", "picture", null), new("textGoods", "label", "contGoods"), new("listGoods", InfoBoxView.GoodListKind, "contGoods", Items: 12),
    };

    /// <inheritdoc cref="FlagBoxContent.Goods"/>
    public IReadOnlyList<(RegistryEntry Good, int Count)> Goods => Shown.Goods;

    /// <inheritdoc cref="FlagBoxContent.List"/>
    public IReadOnlyList<GoodSlot> List => Shown.List;

    // InfoBoxFlag::Update S 00638b10: a package per button while the 12 buttons last, no counts
    public override void Refresh()
    {
        base.Refresh();
        View?.SetEntries("listGoods", Shown.List);
    }
}

/// <summary>
/// The construction box's content (<see cref="ConstructionBoxPart"/>): the progress, the material on the site and the builder.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ConstructionBoxContent : BoxContent
{
    readonly List<GoodSlot> list = new();

    /// <summary>
    /// The construction's progress (<see cref="InfoBoxContent.ConstructionProgress"/>), null without a selected building.
    /// </summary>
    public float? Progress { get; private set; }

    /// <summary>
    /// The material list: one entry per unit in the site's stock, in good order, amount 1; then one per open request of the
    /// building, in filing order: on its way (a package serves it) amount 1 with the arrow, else amount 0 marked "not
    /// available" (<c>GoodList::SetFromBuildingConstruction</c> S 0064b240 into <c>SetFromCountMapAndPendingGoods</c>
    /// S 0064a3b0).
    /// </summary>
    public IReadOnlyList<GoodSlot> List => list;

    /// <summary>
    /// The worker button: the tribe's builder (<c>TribeProperty+0xc0</c>, <c>tp_setConstructor</c>), maximum 1: with the
    /// effective construction's builder (<c>builderRef</c>, <c>+0x30</c>) amount 1, the builder as the unit, its slot 9 as
    /// "moving" and slot 10 as "working" (disassembly 00639a0f..00639ac7); without one amount 0 and "not available".
    /// </summary>
    public GoodSlot? Worker { get; private set; }

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        list.Clear();
        Progress = null;
        Worker = null;
        if (target.Kind != GameSelection.Building || !world.TryGet<IBuildingView>(target.Id, out var b)) return;
        Progress = InfoBoxContent.ConstructionProgress(world, b);
        foreach (var (good, n) in b.SiteStock)
            for (int i = 0; i < n; i++) list.Add(new GoodSlot(good, Amount: 1));
        InfoBoxContent.AddRequests(b, list, null);
        if (InfoBoxContent.TribeOf(world, b)?.Constructor?.Entry is { } c)
            Worker = b.Builder.IsValid ? InfoBoxContent.SettlerSlot(world, c, b.Builder)
                : new GoodSlot(c, Amount: 0, Max: 1, NotAvailable: true);
    }
}

/// <summary>
/// The construction box (<c>InfoBoxConstruction</c>, kind 4; <c>InfoBoxConstruction::Update</c> S 006397e0): the building, the
/// progress, the material list and the builder.
/// </summary>
public sealed class ConstructionBoxPart : InfoBoxPart<ConstructionBoxContent>
{
    /// <summary>
    /// The construction box's material buttons (<c>InitWithItemCount(12, contMaterial)</c>, S 00639210 at 0063974b): 6 × 2 with
    /// the layout's <c>itemsPerLine="6"</c>, all of them shown, the empty ones cleared (<c>GoodList::SetEntries</c> S 00649100).
    /// </summary>
    public const int MaterialButtons = 12;

    /// <summary>
    /// The members (disassembly of <c>InfoBoxConstruction::ctor</c> S 00639210): <c>iconHammers</c> under <c>progress</c>,
    /// <c>textInProgress</c> under <c>picBuilding</c>, <c>textWorkers</c> and <c>picWorker</c> under <c>contWorkers</c>,
    /// <c>listMaterial</c> with 12 buttons and its counts off and <c>textMaterial</c> under <c>contMaterial</c>, the rest on the
    /// box.
    /// </summary>
    public static readonly BoxMember[] Members =
    {
        new("progress", "progressbar", null), new("iconHammers", "picture", "progress"), new("textProgress", "label", null),
        new("picBuilding", "picture", null), new("separator", "picture", null), new("textInProgress", "label", "picBuilding"),
        new("verticalBar", "picture", null), new("contWorkers", "picture", null), new("textWorkers", "label", "contWorkers"),
        new("picWorker", "goodbutton", "contWorkers"), new("contMaterial", "picture", null),
        new("listMaterial", InfoBoxView.GoodListKind, "contMaterial", Items: MaterialButtons), new("textMaterial", "label", "contMaterial"),
    };

    BuildingDef? pictured;

    /// <inheritdoc cref="ConstructionBoxContent.Progress"/>
    public float? Progress => Shown.Progress;

    /// <inheritdoc cref="ConstructionBoxContent.List"/>
    public IReadOnlyList<GoodSlot> List => Shown.List;

    /// <inheritdoc cref="ConstructionBoxContent.Worker"/>
    public GoodSlot? Worker => Shown.Worker;

    public override void Build(UiElement own, Vector2 size)
    {
        base.Build(own, size);
        if (View?.Member("textProgress") is UiNode { Label: { } progressLabel }) progressLabel.Text = "";
    }

    // the refresh writes the picture, the bar and its text only for a building with its progress
    internal override bool ShowsAgain => Building is not null && Progress is not null;

    internal override void Reopened() => pictured = null;

    // S 006397e0: the building's icon and tooltip, the bar and "%.0f%%", the material list, the builder
    public override void Refresh()
    {
        base.Refresh();
        if (View is not { } view) return;
        if (view.Member("picBuilding") is UiNode pic && Building is { } def && def != pictured)
        {
            pictured = def;
            InfoBoxView.SetPicture(pic, view.Picture(view.Icons.Of(def)));
            // the building tip (TooltipCache kind 0) with the type as data, its name as description
            UiTips.SetProvider(pic, RichTipKinds.Building, def);
            pic.TooltipText = def.Name;
            pic.MouseFilter = Control.MouseFilterEnum.Pass;
        }
        if (Progress is { } progress)
        {
            if (view.Member("progress") is UiProgress bar) bar.Value = progress;
            if (view.Member("textProgress") is UiNode { Label: { } text }) text.Text = InfoBoxContent.Percent(progress);
        }
        view.SetEntries("listMaterial", List);
        view.SetWorker("picWorker", Worker);
    }
}

/// <summary>
/// The production box's content (<see cref="ProductionBoxPart"/>): the inputs in stock and requested, the worker, the products
/// with their progress and the productivity.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ProductionBoxContent : BoxContent
{
    readonly List<GoodSlot> list = new();
    readonly Dictionary<RegistryEntry, int> stock = new();
    readonly List<RegistryEntry> stocked = new();
    readonly Dictionary<BuildingDef, List<(RegistryEntry? Good, int Amount)>> inputsOf = new();
    static readonly List<(RegistryEntry? Good, int Amount)> NoInputs = new();

    public override bool HeadlineFromBuilding => true;

    /// <summary>
    /// The input list (<c>GoodList::SetFromCountMapAndPendingGoods</c> S 0064a3b0): one unit per good of the input and output
    /// stock (merged in good order) and the open requests, both kept to the goods of the product's inputs
    /// (<see cref="InfoBoxContent.ProductInputs"/>, <see cref="InfoBoxContent.LacksGood"/>) when it has any; the list sorts its
    /// entries (the constructor S 00635710 sets <c>sort</c>, <see cref="InfoBoxContent.CompareEntries"/>).
    /// </summary>
    public IReadOnlyList<GoodSlot> List => list;

    /// <summary>
    /// The input slots shown: <c>stockLimit</c> × the inputs' entries of the list's 12 buttons.
    /// </summary>
    public int ListSlots { get; private set; }

    /// <summary>
    /// The worker button (<see cref="InfoBoxContent.WorkerOf"/>).
    /// </summary>
    public GoodSlot? Worker { get; private set; }

    /// <summary>
    /// Product 0: the product or, for a planter, the planted deposit's good with the <c>ForesterTree</c> icon (its fan full).
    /// </summary>
    public ProductSlot? Product0 { get; private set; }

    /// <summary>
    /// Product 1: the product again when slot 0 makes more than one unit (<c>GetGoods(0)→amount &gt; 1</c>), else the second
    /// product. Both fans show <see cref="InfoBoxContent.ProductProgress"/>.
    /// </summary>
    public ProductSlot? Product1 { get; private set; }

    /// <summary>
    /// The building's productivity statistic (<c>NLogic::Statistics::GetProductivity</c> S 005373b0: −1 for a building without
    /// an entry); the percent text truncates it, the bar takes it as is.
    /// </summary>
    public float? Productivity { get; private set; }

    /// <summary>
    /// The box without its input column (S 00635c50: <c>stockLimit</c> &lt; 1, or a mine whose owner's mines need no food).
    /// </summary>
    public bool NoEntry { get; private set; }

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        list.Clear();
        ListSlots = 0;
        Worker = null;
        Product0 = Product1 = null;
        Productivity = null;
        NoEntry = false;
        if (Building is not { } def || !world.TryGet<IBuildingView>(target.Id, out var b)) return;
        var p = def.Production;
        float productivity = world.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(b.Id, out var v) ? v : -1f;
        bool minesWithoutFood = world.View<IWorkBehaviourView>()?.TraitsOf(def).Mine == true
            && world.View<IPlayersView>()?.PlayerOf(b.Owner) is { MinesNeedFood: false };
        // the inputs exist only for a building with a product (HasGoods(0)); an empty list filters nothing
        var inputs = p.Product.Good?.Entry is { Definition: GoodDef } ? InputsOf(def) : NoInputs;
        // the input and output stock merged in good order (nMenu_GoodList_MergeGoodCountMaps S 006497e0)
        stock.Clear();
        stocked.Clear();
        foreach (var (good, n) in b.InputStock) Add(good, n);
        foreach (var (good, n) in b.OutputStock) Add(good, n);
        stocked.Sort(GoodOrder.Instance);
        foreach (var good in stocked)
            if (inputs.Count == 0 || !InfoBoxContent.LacksGood(good, inputs))
                for (int i = 0, n = stock[good]; i < n; i++) list.Add(new GoodSlot(good, Amount: 1));
        var requests = b.Requests;
        for (int i = 0; i < requests.Count; i++)
        {
            var r = requests[i];
            if (inputs.Count == 0 || !InfoBoxContent.LacksGood(r.Good, inputs))
                list.Add(r.OnTheWay ? new GoodSlot(r.Good, Amount: 1, Arrow: true, Unit: r.Package) : new GoodSlot(r.Good, NotAvailable: true));
        }
        CrtQsort.Sort(list, InfoBoxContent.Compare);
        float progress = InfoBoxContent.ProductProgress(world, b, def);
        if (p.Product.Good?.Entry is { Definition: GoodDef pd } pe) Product0 = new ProductSlot(pe, pd.Name, progress);
        else if (p.PlantingDeposit?.Entry?.Definition is DepositDef { Good.Entry: { Definition: GoodDef } de })
            Product0 = new ProductSlot(de, InfoBoxContent.ForesterTreeIcon, 1f);
        if (p.Product.Good?.Entry is { Definition: GoodDef again } ae && p.Product.Amount > 1) Product1 = new ProductSlot(ae, again.Name, progress);
        else if (p.SecondProduct.Good?.Entry is { Definition: GoodDef sd } se) Product1 = new ProductSlot(se, sd.Name, progress);
        ListSlots = p.StockLimit * inputs.Count;
        Worker = InfoBoxContent.WorkerOf(world, b);
        Productivity = productivity;
        NoEntry = p.StockLimit < 1 || minesWithoutFood;
    }

    void Add(RegistryEntry good, int n)
    {
        if (stock.TryGetValue(good, out int had)) stock[good] = had + n;
        else
        {
            stock[good] = n;
            stocked.Add(good);
        }
    }

    // the inputs depend on the type's definition only (its recipe: ProductionSection.Inputs)
    List<(RegistryEntry? Good, int Amount)> InputsOf(BuildingDef type)
    {
        if (!inputsOf.TryGetValue(type, out var inputs)) inputsOf[type] = inputs = InfoBoxContent.ProductInputs(type.Production.Inputs());
        return inputs;
    }
}

/// <summary>
/// The production box (<c>InfoBoxProduction</c>, kinds 0xa, 0xb and the mine's 0xf; <c>InfoBoxProduction::Update</c>
/// S 00635c50): the input list with its visible slots, the worker, the products, the productivity and whether the input column
/// is left out.
/// </summary>
public sealed class ProductionBoxPart : InfoBoxPart<ProductionBoxContent>
{
    /// <summary>
    /// The production box's input buttons (<c>InitWithItemCount(12, contEntry)</c>, S 00635710).
    /// </summary>
    public const int InputButtons = 12;

    /// <summary>
    /// The members, read from the disassembly of <c>InfoBoxProduction::ctor</c> S 00635710 (the argument of each <c>Create</c>
    /// and virtual create): <c>entryGoods</c> with 12 buttons, counts off and sorting on under <c>contEntry</c>, <c>worker</c>
    /// under <c>contWorker</c>, <c>product0/1</c> (<c>AlphaFanPicture</c>s, their fans inverted) under <c>contProduct</c>,
    /// <c>productivity</c> under <c>percent</c>, <c>miniIcon</c> under it.
    /// </summary>
    public static readonly BoxMember[] Members =
    {
        new("contEntry", "picture", null), new("textEntry", "label", "contEntry"),
        new("entryGoods", InfoBoxView.GoodListKind, "contEntry", Items: InputButtons),
        new("contWorker", "picture", null), new("textWorker", "label", "contWorker"), new("worker", "goodbutton", "contWorker"),
        new("contProduct", "picture", null), new("textProduct", "label", "contProduct"), new("product0", "picture", "contProduct"),
        new("product1", "picture", "contProduct"), new("percent", "label", null), new("productivity", "progressbar", "percent"),
        new("miniIcon", "picture", "productivity"),
    };

    /// <inheritdoc cref="ProductionBoxContent.List"/>
    public IReadOnlyList<GoodSlot> List => Shown.List;

    /// <inheritdoc cref="ProductionBoxContent.ListSlots"/>
    public int ListSlots => Shown.ListSlots;

    /// <inheritdoc cref="ProductionBoxContent.Worker"/>
    public GoodSlot? Worker => Shown.Worker;

    /// <inheritdoc cref="ProductionBoxContent.Product0"/>
    public ProductSlot? Product0 => Shown.Product0;

    /// <inheritdoc cref="ProductionBoxContent.Product1"/>
    public ProductSlot? Product1 => Shown.Product1;

    /// <inheritdoc cref="ProductionBoxContent.Productivity"/>
    public float? Productivity => Shown.Productivity;

    /// <inheritdoc cref="ProductionBoxContent.NoEntry"/>
    public bool NoEntry => Shown.NoEntry;

    public override int Variant => NoEntry ? 1 : 0;

    // the box without its input column is narrower (S 00635312: width − contWorker.x + contEntry.x)
    public override Vector2 SizeOf(UiElement own, Vector2 size) => NoEntry ? new Vector2(InfoBoxView.NoEntryWidth(own, size.X), size.Y) : size;

    public override void Build(UiElement own, Vector2 size)
    {
        base.Build(own, size);
        if (View is not { } view) return;
        if (NoEntry && view.Member("percent") is { } percent && own.Attr("noEntryPercentPos") is not null && own.Child("percent") is { Exists: true } e)
        {
            // the production box without inputs moves its percent text (noEntryPercentPos, noEntryPercentOffset)
            var r = UiElement.Resolve(own.Pair("noEntryPercentPos") ?? Vector2.Zero, own.Pair("noEntryPercentOffset") ?? Vector2.Zero,
                e.DeploymentPair("size") ?? Vector2.Zero, null, e.DeploymentAttr("alignx"), e.DeploymentAttr("aligny"), size);
            percent.Position = r.Position;
        }
        if (NoEntry && view.Member("contEntry") is { } entry) entry.Visible = false;
        if (view.Member("percent") is UiNode { Label: { } label }) label.Text = "";
    }

    // the refresh writes the percent and the bar only with a productivity, and product 0 only when there is one
    internal override bool ShowsAgain => Productivity is not null && Product0 is not null;

    // S 00635c50: the percent text and bar, the inputs (the first stockLimit × inputs slots shown), the products, the worker
    public override void Refresh()
    {
        base.Refresh();
        if (View is not { } view) return;
        if (Productivity is { } p)
        {
            if (view.Member("percent") is UiNode { Label: { } text }) text.Text = InfoBoxContent.ProductivityPercent(p);
            if (view.Member("productivity") is UiProgress bar) bar.Value = p * 100f * 0.01f;
        }
        view.SetSlots("entryGoods", List, ListSlots);
        view.SetProduct("product0", Product0);
        view.SetProduct("product1", Product1);
        // a lone product sits in the middle (its offset reset to 0); with a second one it keeps its layout offset
        if (view.Member("product0") is { } p0 && view.Element?.Child("product0") is { Exists: true } p0e
            && view.Member("contProduct") is { } cont && view.Builder is { } ui)
        {
            var r = p0e.Rect(cont.Size, ui.Screen);
            p0.Position = Product1 is null ? r.Position - (p0e.DeploymentPair("offset") ?? Vector2.Zero) : r.Position;
        }
        if (view.Member("product1") is { } p1) p1.Visible = Product1 is not null;
        view.SetWorker("worker", Worker);
    }
}

/// <summary>
/// The store box's content (<see cref="DepotBoxPart"/>): the wares with their stock and switches, and a castle's soldiers.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class DepotBoxContent : BoxContent
{
    readonly List<GoodSlot> list = new();
    readonly Dictionary<RegistryEntry, int> stock = new();
    readonly Dictionary<RegistryEntry, bool> flags = new();
    readonly List<GoodSlot>[] soldiers = { new(), new() };

    public override bool HeadlineFromBuilding => true;

    /// <summary>
    /// The wares (<c>GoodList::SetFromGoodIdVector</c> S 0064a150 with type filter 0): every good of the owner's tribe
    /// (<c>tp_addGood</c> order) of type <c>Ware</c>, with its count in the store's output stock and, after a <c>+</c>, its
    /// requests that a package serves [known: <c>NeedGoods::CountRequestedByAssignment(needGoods, good, true)</c> S 0064e280,
    /// called from S 0064a150 with the store's <c>NeedGoods</c> (stock +0x44, S 00633b60), counts the requests of the good whose
    /// package reference +0x18/+0x1c is valid (high dword above −1)]; the arrow shows the collection flag. The tribe's special
    /// good (the first cost of the second carrier, <c>GetSecondCarrierFirstCostGoodId</c>) counts the second carriers whose home
    /// is the store (<see cref="IBuildingView.HomeSettlers"/>, <c>ReferencesSettler::CountByPropertyId</c> S 0053d840 over
    /// <c>Building+0x108</c>) after its <c>+</c> instead.
    /// </summary>
    public IReadOnlyList<GoodSlot> List => list;

    /// <summary>
    /// Replaces the ware entry <paramref name="index"/> of <see cref="List"/> until the next reading (a content reader's,
    /// <see cref="InfoBoxes.Extensions"/>, before the box writes its buttons).
    /// </summary>
    public void SetSlot(int index, GoodSlot slot) => list[index] = slot;

    /// <summary>
    /// The store's collection flags (<c>GoodFlags</c>): a ware's arrow shows while its flag is on.
    /// </summary>
    public IReadOnlyDictionary<RegistryEntry, bool> Flags => flags;

    /// <summary>
    /// The castle's soldier tab (S 00633b60): shown only for a type that is a store, a barracks and a territory building
    /// (property bytes <c>+0x54</c>, <c>+0xf1</c>, <c>+0xf5</c>).
    /// </summary>
    public bool SoldiersTab { get; private set; }

    /// <summary>
    /// The castle's soldier lists <c>soldiers0</c> (sword) and <c>soldiers1</c> (bow), one entry per level of the tribe
    /// (<c>SoldierLevelRange</c> ascending): the soldier good, its count in the store plus the castle's soldiers of that level and
    /// kind that are in it (<c>Soldiers::CountSoldiersOfLevelAndKind</c> S 00566380, fights ignored), and after a <c>+</c> the
    /// settlers of that good whose home is the building, on their way to it (<see cref="IBuildingView.HomeSettlers"/>,
    /// <c>ReferencesSettler::CountByPropertyId</c> S 0053d840); empty when the tab is hidden.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<GoodSlot>> DepotSoldiers => SoldiersTab ? soldiers : Array.Empty<IReadOnlyList<GoodSlot>>();

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        list.Clear();
        flags.Clear();
        SoldiersTab = false;
        if (!world.TryGet<IBuildingView>(target.Id, out var b) || target.Kind != GameSelection.Building
            || InfoBoxContent.TribeOf(world, b) is not { } tribe)
            return;
        stock.Clear();
        foreach (var (good, n) in b.OutputStock) stock[good] = n;
        var requests = b.Requests;
        var second = tribe.SecondCarrier?.Entry;
        var special = second?.Definition is GoodDef { Costs.Count: > 0 } carrier ? carrier.Costs[0].Good?.Entry : null;
        foreach (var r in tribe.Goods)
        {
            if (r.Entry is not { Definition: GoodDef { Type: GoodType.Ware } } good) continue;
            int extra = 0;
            for (int i = 0; i < requests.Count; i++)
                if (requests[i].Good == good && requests[i].OnTheWay) extra++;
            if (good == special)
            {
                // the second carriers whose home is the store (S 0053d840 over Building+0x108)
                extra = 0;
                foreach (var id in b.HomeSettlers)
                    if (world.TryGet<ISettlerView>(id, out var s) && s.Type == second) extra++;
            }
            list.Add(new GoodSlot(good, Amount: stock.GetValueOrDefault(good), Extra: extra));
        }
        foreach (var (good, on) in b.GoodFlags) flags[good] = on;
        if (Building is not { Depot: true, Military: { Casern: true, TerritoryBuilding: true } }) return;
        SoldiersTab = true;
        CastleSoldiers(world, b);
    }

    /// <summary>
    /// The castle's two soldier lists (S 00633b60, <see cref="DepotSoldiers"/>): for kind 0 and 1, per level of
    /// <c>SoldierLevelRange(tribe, kind, ascending)</c> the soldier good of <c>MilitaryConfig::GetSoldierId</c>. A presentation read
    /// of the garrison's soldiers (<see cref="ISoldierView.PresentInBuilding"/>, <see cref="ISoldierView.Level"/>).
    /// </summary>
    [ReadsWorld]
    void CastleSoldiers(IWorldView world, IBuildingView b)
    {
        var config = world.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey);
        var owner = world.View<IPlayersView>()?.PlayerOf(b.Owner).Tribe;
        world.TryGet<IMilitaryBuildingView>(b.Id, out var building);
        for (int kind = 0; kind < 2; kind++)
        {
            var entries = soldiers[kind];
            entries.Clear();
            if (config is null || owner is null) continue;
            foreach (int level in SoldierTable.LevelRange(config, owner, kind, true))
            {
                var good = SoldierTable.GetSoldier(config, owner, kind, level)?.Entry;
                int present = 0;
                if (building is not null)
                    foreach (var id in building.Garrison)
                        if (world.TryGet<ISoldierView>(id, out var s) && s.PresentInBuilding && s.SoldierKind == kind && s.Level == level)
                            present++;
                int referenced = 0;
                if (good is not null)
                    foreach (var id in b.HomeSettlers)
                        if (world.TryGet<IEntityView>(id, out var e) && e.Type == good) referenced++;
                entries.Add(new GoodSlot(good, Amount: (good is null ? 0 : stock.GetValueOrDefault(good)) + present, Extra: referenced));
            }
        }
    }
}

/// <summary>
/// The store box (<c>InfoBoxDepot</c>, kind 0xd; <c>InfoBoxDepot::Update</c> S 00633b60): the tribe's wares with their stock,
/// the collection flags, and the castle's soldier tab. A mod changes what it shows and what a click does with an extension
/// (<see cref="InfoBoxes.Extensions"/>) and a reader of its content (<see cref="InfoBoxes.Extensions"/>): the reader marks entries
/// (<see cref="DepotBoxContent.SetSlot"/>, e.g. <see cref="GoodSlot.NotAvailable"/>), the extension's
/// <see cref="InfoBoxExtension.GoodClicked"/> takes a good's click before the collection flag's toggle.
/// </summary>
public sealed class DepotBoxPart : InfoBoxPart<DepotBoxContent>
{
    /// <summary>
    /// The store's ware buttons (<c>InitWithItemCount(0x16, page 0)</c>, S 00633460): 11 × 2 with the layout's
    /// <c>itemsPerLine="11"</c>; the update clears them (<c>GoodList::ClearItems</c> S 00648f90) and writes the wares from the first
    /// free one (<c>append="true"</c>), so the buttons beyond the tribe's wares show empty.
    /// </summary>
    public const int GoodButtons = 0x16;

    /// <summary>
    /// The buttons of each castle soldier list (<c>InitWithItemCount(3, page 1)</c>, S 00633460).
    /// </summary>
    public const int CastleSoldierButtons = 3;

    /// <summary>
    /// The members (<c>InfoBoxDepot::ctor</c> S 00633460): <c>goods</c> on tab page 0, <c>soldiers0/1</c> with 3 buttons each and
    /// their counts on page 1 (each loads the shared <c>soldiers</c> first, <c>LoadFromXml</c> S 00632d50), <c>textSoldiers0/1</c>
    /// under their lists, <c>goods</c> with 22 buttons.
    /// </summary>
    public static readonly BoxMember[] Members =
    {
        new("tab", "tabcontrol", null), new("goods", InfoBoxView.GoodListKind, "tab:0", Items: GoodButtons),
        new("soldiers0", InfoBoxView.GoodListKind, "tab:1", Items: CastleSoldierButtons) { Style = "soldiers", Counts = true },
        new("soldiers1", InfoBoxView.GoodListKind, "tab:1", Items: CastleSoldierButtons) { Style = "soldiers", Counts = true },
        new("textSoldiers0", "label", "soldiers0"), new("textSoldiers1", "label", "soldiers1"),
    };

    /// <inheritdoc cref="DepotBoxContent.List"/>
    [ModApi]
    public IReadOnlyList<GoodSlot> List => Shown.List;

    /// <inheritdoc cref="DepotBoxContent.Flags"/>
    [ModApi]
    public IReadOnlyDictionary<RegistryEntry, bool> Flags => Shown.Flags;

    /// <inheritdoc cref="DepotBoxContent.SoldiersTab"/>
    public bool SoldiersTab => Shown.SoldiersTab;

    /// <inheritdoc cref="DepotBoxContent.DepotSoldiers"/>
    public IReadOnlyList<IReadOnlyList<GoodSlot>> DepotSoldiers => Shown.DepotSoldiers;

    public override void Refresh()
    {
        base.Refresh();
        if (View is not { } view) return;
        var flags = Shown.Flags;
        view.SetEntries("goods", List);
        if (view.Member("goods") is UiGoodList goods)
            foreach (var b in goods.Items)
                if (b.Entry?.Good is { } g) b.SetArrow(flags.TryGetValue(g, out var on) && on);
        RefreshCastleSoldiers(view);
    }

    // InfoBoxDepot::Update S 00633b60, the castle's part: tab button 1 shown for a castle and its two soldier lists written
    // (GoodList::SetEntries, then GoodButton::UpdateArrowFromGoodFlags S 0062fd30 on every button); for any other store the
    // button hidden and page 0 chosen when another page is active
    void RefreshCastleSoldiers(InfoBoxView view)
    {
        if (view.Member("tab") is not UiTabs tabs || tabs.Buttons.Count < 2) return;
        if (!SoldiersTab)
        {
            tabs.Buttons[1].Visible = false;
            if (tabs.Active > 0) tabs.Select(0, notify: false);
            return;
        }
        tabs.Buttons[1].Visible = true;
        var flags = Shown.Flags;
        var soldiers = Shown.DepotSoldiers;
        for (int kind = 0; kind < 2; kind++)
        {
            view.SetEntries($"soldiers{kind}", soldiers[kind]);
            if (view.Member($"soldiers{kind}") is not UiGoodList list) continue;
            foreach (var b in list.Items)
                b.SetArrow(b.Entry?.Good is { } g && flags.TryGetValue(g, out var on) && on);
        }
    }

    // InfoBoxDepot::OnChildClicked S 00632e40: a good button of the box's lists (the button's good id neither 0 nor −1)
    public override void ListClicked(UiGoodList list, int index)
    {
        if (index >= list.Items.Count || list.Items[index].Entry?.Good is not { } good) return;
        ClickGood(list.Name, good);
    }

    /// <summary>
    /// A good of the box's list <paramref name="list"/> (<c>goods</c>, <c>soldiers0</c>, <c>soldiers1</c>) clicked: an extension
    /// that takes the click (<see cref="InfoBoxExtension.GoodClicked"/>), else <c>InfoBoxDepot::OnChildClicked</c> S 00632e40,
    /// the toggle of the good's collection flag (<c>SendToggleGoodFlag</c> S 00781720, through the view's
    /// <see cref="InfoBoxView.GoodClicked"/>, or the selection's without a view).
    /// </summary>
    [ModApi]
    public void ClickGood(string list, RegistryEntry good)
    {
        if (GoodClickedByExtension(list, good)) return;
        if (View is { } view) view.ClickGood(good);
        else Selection?.ToggleGoodFlag(good);
    }
}

/// <summary>
/// The default building box's content (<see cref="BuildingDefaultBoxPart"/>): the worker.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class BuildingDefaultBoxContent : BoxContent
{
    public override bool HeadlineFromBuilding => true;

    /// <summary>
    /// The worker button (<see cref="InfoBoxContent.WorkerOf"/>).
    /// </summary>
    public GoodSlot? Worker { get; private set; }

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        Worker = target.Kind == GameSelection.Building && world.TryGet<IBuildingView>(target.Id, out var b) ? InfoBoxContent.WorkerOf(world, b) : null;
    }
}

/// <summary>
/// The other buildings' box (<c>InfoBoxBuildingDefault</c>, kinds 0x10, 0x11; <c>InfoBoxBuildingDefault::Update</c> S 00631d80):
/// the worker.
/// </summary>
public sealed class BuildingDefaultBoxPart : InfoBoxPart<BuildingDefaultBoxContent>
{
    /// <summary>
    /// The members (disassembly of <c>InfoBoxBuildingDefault::ctor</c> S 00631ed0) [known]: <c>contWorker</c> on the box
    /// (00631ff9), <c>textWorker</c> under <c>contWorker</c> (00632023), <c>worker</c> under <c>contWorker</c> through the
    /// GoodButton's vtbl+8 (<c>GoodButton::Create</c> S 00630370, 0063202d).
    /// </summary>
    public static readonly BoxMember[] Members =
    {
        new("contWorker", "picture", null), new("worker", "goodbutton", "contWorker"), new("textWorker", "label", "contWorker"),
    };

    /// <inheritdoc cref="BuildingDefaultBoxContent.Worker"/>
    public GoodSlot? Worker => Shown.Worker;

    public override void Refresh()
    {
        base.Refresh();
        View?.SetWorker("worker", Worker);
    }
}
