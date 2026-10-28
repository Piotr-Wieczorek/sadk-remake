using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// <c>TribeProperty</c> (0xc4, ctor S 00556300; properties-data.md §2.3), <c>tp_*</c>. Three records: bavarians, egyptians,
/// scots. Everything tribe-specific is expressed by these lists (§3.11).
/// </summary>
[ModApi]
public class TribeDef : Def
{
    string name = "Unknown";
    int menuX;
    string buildingsTextureName = "Unknown";
    Ref<GoodDef>? secondCarrier, constructionGood, soldierUpgradeGood, workerToolGood, constructor;

    /// <summary>
    /// <c>tp_setName</c>: <c>"Bavarian"</c>, …; the lookup name of <c>FindTribeIdByName</c> S 00546050 and the computer-player name key.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>tp_addGood</c>: the tribe's wares in script order; group members are enumerated in this order (§3.4).
    /// </summary>
    public DefList<Ref<GoodDef>> Goods { get; } = new();

    /// <summary>
    /// <c>tp_addJob</c>: settler goods beyond the workers (soldier ranks, <c>good_oxen</c>).
    /// </summary>
    public DefList<Ref<GoodDef>> Jobs { get; } = new();

    /// <summary>
    /// <c>tp_addBuilding</c>: the tribe's building types (build menu, AI, producer search §3.5).
    /// </summary>
    public DefList<Ref<BuildingDef>> Buildings { get; } = new();

    /// <summary>
    /// <c>tp_addSacrifice</c>: inert in the original (no reader, §2.3).
    /// </summary>
    public DefList<Ref<SacrificeDef>> Sacrifices { get; } = new();

    /// <summary>
    /// <c>tp_setMenuX</c>: x offset in the building icon texture.
    /// </summary>
    [Presentation]
    public int MenuX { get => menuX; set => Set(ref menuX, value); }

    /// <summary>
    /// <c>tp_setBuildingsTextureName</c>: <c>uiBuildings0..2</c>.
    /// </summary>
    [Presentation]
    public string BuildingsTextureName { get => buildingsTextureName; set => Set(ref buildingsTextureName, value); }

    /// <summary>
    /// <c>tp_addStartResources</c>: a map's initial goods for maps older than save format 14 and <c>MapInfo::Reset</c>.
    /// </summary>
    public GoodAmountList StartResources { get; } = new();

    /// <summary>
    /// <c>tp_addBonusResources</c>: extra headquarters stock in the default player state (<c>Depot::AddInitialStock</c> S 0055b020).
    /// </summary>
    public GoodAmountList BonusResources { get; } = new();

    /// <summary>
    /// <c>tp_addAllowedSacrifice</c>: the default of a map's per-tribe sacrifice list (<c>MapInfo::ResetSacrificesFromTribes</c>
    /// S 0052bb40, map versions ≤ 12).
    /// </summary>
    public DefList<Ref<SacrificeDef>> AllowedSacrifices { get; } = new();

    /// <summary>
    /// The sacrifices offered to the tribe's players beside the map's list (remake addition, mods.md §14.4): a mod's sacrifice
    /// becomes choosable at the temple by naming it here (<c>&lt;Update kind="tribe" key="bavarians"&gt;&lt;OfferedSacrifices&gt;
    /// &lt;Add&gt;alchemy.mineralBav&lt;/Add&gt;&lt;/OfferedSacrifices&gt;&lt;/Update&gt;</c>), where the original takes the list from the
    /// map file alone (<c>MapInfo +0x204</c>).
    /// </summary>
    [OmitWhenEmpty]
    public DefList<Ref<SacrificeDef>> OfferedSacrifices { get; } = new();

    /// <summary>
    /// <c>tp_setSecondCarrierId</c>: the second carrier of an upgraded street.
    /// </summary>
    public Ref<GoodDef>? SecondCarrier { get => secondCarrier; set => Set(ref secondCarrier, value); }

    /// <summary>
    /// <c>tp_setConstructionGoodId</c>: a ware group naming the construction materials.
    /// </summary>
    public Ref<GoodDef>? ConstructionGood { get => constructionGood; set => Set(ref constructionGood, value); }

    /// <summary>
    /// <c>tp_setSoldierUpgradeGoodId</c>: the coin good.
    /// </summary>
    public Ref<GoodDef>? SoldierUpgradeGood { get => soldierUpgradeGood; set => Set(ref soldierUpgradeGood, value); }

    /// <summary>
    /// <c>tp_setWorkerToolGoodId</c>: the tool good.
    /// </summary>
    public Ref<GoodDef>? WorkerToolGood { get => workerToolGood; set => Set(ref workerToolGood, value); }

    /// <summary>
    /// <c>tp_setConstructor</c>: the builder profession.
    /// </summary>
    public Ref<GoodDef>? Constructor { get => constructor; set => Set(ref constructor, value); }

    /// <summary>
    /// The checks of properties-data.md §9 the original leaves to crash, as warnings: a good of the tribe without a
    /// transport priority for it is a fatal lookup there when queried.
    /// </summary>
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (Entry is null) return;
        foreach (var g in Goods)
            if (g.IsResolved && g.Definition is GoodDef good && !good.TransportPriority.ContainsKey(Ref<TribeDef>.To(Entry)))
                ctx.Warning($"good '{g.Entry!.Key}' has no transport priority for this tribe");
    }
}
