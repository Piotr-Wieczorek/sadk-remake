using Sadk.Engine.Registry;

namespace Core.Game.Defs;

/// `TribeProperty` (0xc4, ctor S 00556300; properties-data.md §2.3), `tp_*`. Three records: bavarians, egyptians,
/// scots. Everything tribe-specific is expressed by these lists (§3.11).
public class TribeDef : Def
{
    string name = "Unknown";
    int menuX;
    string buildingsTextureName = "Unknown";
    Ref<GoodDef>? secondCarrier, constructionGood, soldierUpgradeGood, workerToolGood, constructor;

    /// `tp_setName`: `"Bavarian"`, …; the lookup name of `FindTribeIdByName` S 00546050 and the computer-player name key.
    public string Name { get => name; set => Set(ref name, value); }

    /// `tp_addGood`: the tribe's wares in script order; group members are enumerated in this order (§3.4).
    public DefList<Ref<GoodDef>> Goods { get; } = new();

    /// `tp_addJob`: settler goods beyond the workers (soldier ranks, `good_oxen`).
    public DefList<Ref<GoodDef>> Jobs { get; } = new();

    /// `tp_addBuilding`: the tribe's building types (build menu, AI, producer search §3.5).
    public DefList<Ref<BuildingDef>> Buildings { get; } = new();

    /// `tp_addSacrifice`: inert in the original (no reader, §2.3).
    public DefList<Ref<SacrificeDef>> Sacrifices { get; } = new();

    /// `tp_setMenuX`: x offset in the building icon texture.
    [Presentation]
    public int MenuX { get => menuX; set => Set(ref menuX, value); }

    /// `tp_setBuildingsTextureName`: `uiBuildings0..2`.
    [Presentation]
    public string BuildingsTextureName { get => buildingsTextureName; set => Set(ref buildingsTextureName, value); }

    /// `tp_addStartResources`: a map's initial goods for maps older than save format 14 and `MapInfo::Reset`.
    public GoodAmountList StartResources { get; } = new();

    /// `tp_addBonusResources`: extra headquarters stock in the default player state (`Depot::AddInitialStock` S 0055b020).
    public GoodAmountList BonusResources { get; } = new();

    /// `tp_addAllowedSacrifice`: the default of a map's per-tribe sacrifice list (`MapInfo::ResetSacrificesFromTribes`
    /// S 0052bb40, map versions ≤ 12).
    public DefList<Ref<SacrificeDef>> AllowedSacrifices { get; } = new();

    /// `tp_setSecondCarrierId`: the second carrier of an upgraded street.
    public Ref<GoodDef>? SecondCarrier { get => secondCarrier; set => Set(ref secondCarrier, value); }

    /// `tp_setConstructionGoodId`: a ware group naming the construction materials.
    public Ref<GoodDef>? ConstructionGood { get => constructionGood; set => Set(ref constructionGood, value); }

    /// `tp_setSoldierUpgradeGoodId`: the coin good.
    public Ref<GoodDef>? SoldierUpgradeGood { get => soldierUpgradeGood; set => Set(ref soldierUpgradeGood, value); }

    /// `tp_setWorkerToolGoodId`: the tool good.
    public Ref<GoodDef>? WorkerToolGood { get => workerToolGood; set => Set(ref workerToolGood, value); }

    /// `tp_setConstructor`: the builder profession.
    public Ref<GoodDef>? Constructor { get => constructor; set => Set(ref constructor, value); }

    /// The checks of properties-data.md §9 the original leaves to crash, as warnings: a good of the tribe without a
    /// transport priority for it is a fatal lookup there when queried.
    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        if (Entry is null) return;
        foreach (var g in Goods)
            if (g.IsResolved && g.Definition is GoodDef good && !good.TransportPriority.ContainsKey(Ref<TribeDef>.To(Entry)))
                ctx.Warning($"good '{g.Entry!.Key}' has no transport priority for this tribe");
    }
}
