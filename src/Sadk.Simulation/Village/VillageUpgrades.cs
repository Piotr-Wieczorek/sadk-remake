using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Transport;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// Building upgrades (<c>NVillage::Upgrade</c>, village-buildings.md §3.13, §3.19; game-commands.md 0x2000F, 0x20010), read in
/// Ghidra 2026-10-16, owned by the <see cref="VillageSystem"/>: <c>GetBlockReason</c> S 005670c0, <c>Start</c> S 005671a0,
/// <c>Update</c> S 00567590, <c>Complete</c> S 005672c0, <c>Cancel</c> S 00567320, <c>Building::SetType</c> S 0055c110,
/// <c>Hitpoints::RescaleToTypeMax</c> S 0055b990, <c>Construction::dtor</c> S 0055e8c0, the executors
/// <c>HandleStartUpgrade</c> S 00781540 and <c>HandleCancelUpgrade</c> S 007815d0 (<see cref="StartUpgrade"/>,
/// <see cref="CancelUpgrade"/>).
/// </summary>
/// <param name="village">The village: the building's construction, blocking, territory, hit points and components.</param>
/// <param name="transport">The transport that puts a cancelled upgrade's refund on the flag; null without one.</param>
public sealed class VillageUpgrades(VillageSystem village, TransportSystem? transport) : IUpgradeQueries
{
    World World => village.World;

    /// <summary>
    /// <c>NVillage::Upgrade::GetBlockReason</c> S 005670c0, tested in this order:
    /// <list type="number">
    /// <item><description>4: the building's <c>variantKey</c> differs from its owner's tribe (a conquered building of another
    /// tribe);</description></item>
    /// <item><description>3: the building's own construction has work left or a builder still bound, or an upgrade runs;</description></item>
    /// <item><description>1: the building has no upgrade target (the rule <c>village.upgradeTarget</c>, by default the type's
    /// <c>upgrade</c>);</description></item>
    /// <item><description>2: the target's size mask differs and <c>CanPlaceBuildingTypeAt(target, anchor, owner,
    /// ignoreCentre = true)</c> S 005301c0 fails;</description></item>
    /// <item><description>0: the upgrade can start.</description></item>
    /// </list>
    /// </summary>
    public int BlockReason(Building b)
    {
        int ownerTribe = PlayerTable.IsSlot(b.Owner) ? World.System<PlayerTable>()[b.Owner].TribeId : -1;
        if (b.VariantKey != ownerTribe) return 4;
        if (b.Construction.IsUnderConstruction || b.OwnBuilder.IsValid || b.Upgrade.Active) return 3;
        if (TargetOf(b) is not { } target) return 1;
        var targetDef = (BuildingDef)target.Definition;
        if (targetDef.Size != b.Definition.Size
            && !World.System<MapSystem>().Query.CanPlaceBuildingTypeAt(targetDef, b.Cell, b.Owner, ignoreCentre: true))
            return 2;
        return 0;
    }

    /// <summary>
    /// The building's upgrade target, the rule <c>village.upgradeTarget</c> (<see cref="VillageSystem.UpgradeTargetOf"/>; the
    /// base game's is the type's <c>upgrade</c>, <c>BuildingProperty+0xe8</c>, <c>bp_setUpgrade</c>), or null for none. An
    /// answer that is no building type stops the match with the rule's name.
    /// </summary>
    RegistryEntry? TargetOf(Building b) => village.UpgradeTargetOf(b) is { } target
        ? target.Definition is BuildingDef ? target
            : throw new InvalidOperationException($"village.upgradeTarget gave '{target.Key}' for a {b.Type?.Key}: no building type")
        : null;

    /// <inheritdoc/>
    public int GetUpgradeBlockReason(EntityId building) => village.ById(building) is { } b ? BlockReason(b) : -1;

    /// <summary>
    /// <c>NVillage::Upgrade::Start</c> S 005671a0 (command 0x2000f after a block reason of 0):
    /// <list type="number">
    /// <item><description><c>bActive</c> set, the target taken from the type's <c>upgrade</c> (here the rule
    /// <c>village.upgradeTarget</c>, whose base answer it is);</description></item>
    /// <item><description>a new construction (1/1, typed with the building's current type by its constructor S 0055e460) and a
    /// new bulldozing helper;</description></item>
    /// <item><description><c>Bulldozing::Begin(target)</c> S 00568040: the ground levelled for the target's size and
    /// <c>StartWithType(target)</c> on the effective construction, now the upgrade's: the <b>full</b> cost of the target
    /// requested, one request per unit into the building's single request list
    /// (<see cref="VillageSystem.BeginBulldozing"/>);</description></item>
    /// <item><description>the footprint blocking cleared with the old size mask and set with the target's
    /// (<c>BlockingState_Clear</c> S 00566e90, <c>Blocking::Set</c> S 00566fc0);</description></item>
    /// <item><description>the construction flags within radius 4 of the anchor invalidated (S 005323b0);</description></item>
    /// <item><description>"upgrade started" (<see cref="UpgradeStarted"/>, callback slot +0x10).</description></item>
    /// </list>
    /// No owner check (the executor S 00781540 tests only the block reason).
    /// </summary>
    public void Start(Building b)
    {
        var target = TargetOf(b)!;
        var up = b.Upgrade;
        up.Active = true;
        up.Target = target;
        up.Site = new ConstructionSite();
        up.SiteTypeEntry = b.Type;
        up.Builder = EntityId.None;
        up.BulldozingType = target;
        var map = World.System<MapSystem>();
        village.BeginBulldozing(b, target, map);
        VillageSystem.SetBlocking(b.Cell, b.BlockingSize, map, false);
        b.BlockingSize = ((BuildingDef)target.Definition).Size;
        VillageSystem.SetBlocking(b.Cell, b.BlockingSize, map, true);
        World.MapBatch.InvalidateConstructionAround(b.Cell, map.Width, map.Height);
        World.Emit(new UpgradeStarted(b.Id, target));
    }

    /// <summary>
    /// <c>NVillage::Upgrade::Update</c> S 00567590, first in the finished branch of <c>Building::Update</c> S 0055e2f0: while an
    /// upgrade runs and its construction has work left, the builder request (<c>Construction::Update</c> S 0055ea90,
    /// <see cref="VillageSystem.UpdateConstructionSite"/>); once no work is left and no builder is bound any more, the completion
    /// (<see cref="Complete"/>). The builder finishes the last unit in the settlers' step and leaves the site in the same
    /// update, so the completion comes in the village step of the next tick.
    /// [decision: closed — a step of Building::Update in the village's tick, one call per building per tick]
    /// </summary>
    internal void Update(Building b)
    {
        var up = b.Upgrade;
        if (!up.Active) return;
        if (up.Site.IsUnderConstruction)
        {
            village.UpdateConstructionSite(b, up.Site);
            return;
        }
        if (!up.Builder.IsValid) Complete(b);
    }

    /// <summary>
    /// <c>NVillage::Upgrade::Complete</c> S 005672c0: the upgrade's construction deleted (<c>Construction::dtor</c> S 0055e8c0:
    /// its site stock reset, the builder released) and the bulldozing helper; <c>bActive</c> cleared; the building's type
    /// replaced by the target (<see cref="SetType"/>); the hit points rescaled to the new type (<see cref="RescaleHitpoints"/>,
    /// done via <see cref="ChangeType"/>, which clamps the input stock, §3.19); the target cleared.
    /// [decision: closed — a step of Update when the upgrade's work is done; the type change itself is ChangeType, open]
    /// </summary>
    void Complete(Building b)
    {
        var up = b.Upgrade;
        var target = up.Target!;
        DeleteSite(b);
        up.Active = false;
        ChangeType(b, target);
        up.Target = null;
    }

    /// <summary>
    /// The upgrade's construction and bulldozing deleted (<c>Construction::dtor</c> S 0055e8c0, while the upgrade is still the
    /// effective construction): the site stock reset (<c>Stock::Reset</c>: what is left in it is gone), the builder released
    /// (<see cref="VillageSystem.ReleaseBuilder"/>: a bound builder unlinked, else the open constructor orders cancelled).
    /// [decision: closed — a step of the upgrade's completion and cancel (CancelUpgrade, open)]
    /// </summary>
    void DeleteSite(Building b)
    {
        var up = b.Upgrade;
        up.Site.Stock.Reset();
        village.ReleaseBuilder(b);
        up.Site = new ConstructionSite();
        up.SiteTypeEntry = null;
        up.BulldozingType = null;
        up.Builder = EntityId.None;
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>Building::SetType</c> S 0055c110: the property replaced; "building removed" raised with <c>destroyed</c> set for the
    /// call (<see cref="BuildingRemoved"/>, reason <see cref="RemoveReason.TypeChanged"/>; the receivers read the building's
    /// property, already the new type), then "building added" (<see cref="AddReason.TypeChanged"/>), in that order in the same
    /// tick (sim-boundary.md §5.2); then an active territory updater is activated again for the new type
    /// (<see cref="VillageSystem.ActivateTerritory"/>: the new range's source, the sight). The building keeps its id, its
    /// category lists, its own construction (still typed with the old type) and its stocks. Last, the remake's components follow
    /// the new type (<see cref="VillageSystem.SyncComponents"/>, mods.md §14.2: kept by name, the new type's made, the ones it
    /// lacks dropped).
    /// [decision: closed — a step of ChangeType, which a mod calls]
    /// </summary>
    void SetType(Building b, RegistryEntry type)
    {
        b.MaxHitpoints = b.MaxHitpoints;   // Hitpoints+0x0c keeps the old type's value until the rescale
        b.Type = type;
        b.TypeId = type.Id;
        b.Destroyed = true;
        World.Emit(new BuildingRemoved(b.Id, b.Type, b.Owner, b.Cell, b.FinePos, RemoveReason.TypeChanged, false, true, b.Tribe));
        b.Destroyed = false;
        World.Emit(b.Added(AddReason.TypeChanged));
        if (b.TerritoryActive)
        {
            b.TerritoryActive = false;
            village.ActivateTerritory(b, World.System<MapSystem>());
        }
        village.SyncComponents(b);
    }

    /// <summary>
    /// <c>Hitpoints::RescaleToTypeMax</c> S 0055b990 (disassembly: <c>FILD hp; FIDIV max; FSTP float; FLD; FIMUL health;
    /// __ftol2_sse</c>): <c>hitpoints = trunc(float(hp / maxHitpoints) × newHealth)</c>, <c>maxHitpoints = newHealth</c>, then
    /// the change handler (<see cref="VillageSystem.OnHitpointsChanged"/>: input requests rebalanced, the input stock clamped to
    /// the new type's scaled stock limit without changing its total, a building below 1 hit point removed).
    /// [decision: closed — a step of ChangeType, which a mod calls]
    /// </summary>
    void RescaleHitpoints(Building b)
    {
        int health = b.Definition.Health;
        float ratio = (float)b.Hitpoints / b.MaxHitpoints;
        b.Hitpoints = Ftol(ratio * health);
        b.MaxHitpoints = health;
        village.OnHitpointsChanged(b);
    }

    /// <summary>
    /// The type replaced in place as <see cref="Complete"/> does it: <see cref="SetType"/>, then
    /// <see cref="RescaleHitpoints"/> (which rebalances the input requests and clamps the input stock); a running upgrade is
    /// not looked at. A building without hit points (a type of health 0, every building of the original but the military
    /// ones, which alone are upgraded) cannot be rescaled: the original's division by its maximum of 0 gives the integer
    /// indefinite and the building would be removed. It takes the new type's health instead, and its inputs follow the new
    /// type (<see cref="VillageSystem.FitInputsToLimit"/>) without the removal.
    /// </summary>
    internal void ChangeType(Building b, RegistryEntry type)
    {
        bool rescalable = b.MaxHitpoints > 0;
        SetType(b, type);
        if (rescalable)
        {
            RescaleHitpoints(b);
            return;
        }
        b.Hitpoints = b.MaxHitpoints = b.Definition.Health;
        village.FitInputsToLimit(b);
        World.Emit(new HitpointsChanged(b.Id, b.Hitpoints, b.HitpointRatio));
    }

    /// <summary>
    /// <c>__ftol2_sse</c> S 006f2af0: truncation toward 0; NaN and values outside the 32-bit range give the integer indefinite
    /// 0x80000000 (a type without hit points divides by 0 here).
    /// [decision: closed — algorithm: the C runtime's conversion as the upgrade's hit points use it]
    /// </summary>
    static int Ftol(float v) => float.IsNaN(v) || v >= 2147483648f || v < -2147483648f ? int.MinValue : (int)v;

    /// <summary>
    /// <c>NVillage::Upgrade::Cancel</c> S 00567320 (command 0x20010 while an upgrade runs):
    /// <list type="number">
    /// <item><description>a site not yet paused is aborted (<see cref="VillageSystem.AbortAndReturnGoods"/>: requests cleared,
    /// builder released, the site stock onto the entrance flag until the flag is full for a good), even one without work
    /// left;</description></item>
    /// <item><description>the refund of the upgrade's construction (<c>CollectReturnedGoods</c> S 0055e510 with its fractions and
    /// the target's lists; <b>no</b> halving) spilled onto the entrance flag (<c>SpillGoodsOntoFlag</c> S 0064d9d0, stopping
    /// at the first full stack);</description></item>
    /// <item><description>the construction and the bulldozing deleted (<see cref="DeleteSite"/>): units of the site stock
    /// that did not fit on the flag are deleted with it (<c>Construction::dtor</c> S 0055e8c0 resets the stock first);</description></item>
    /// <item><description><c>bActive</c> cleared, the target cleared, "upgrade cancelled" (<see cref="UpgradeCancelled"/>, slot
    /// +0x14).</description></item>
    /// </list>
    /// [original-bug] S 00567320: the original leaves the blocking alone, so the footprint stays blocked with the target's size
    /// mask that <see cref="Start"/> set. A cancelled tower → fortress upgrade (0x46 → 0x44) then keeps the building bit 0x100 on
    /// the three cells the fortress's footprint adds (directions 3, 5 and 0 of the anchor): no street, flag or building can use
    /// them, and the upgrade's own placement test (block reason 2, <see cref="BlockReason"/>) fails on them, so the building can
    /// never be upgraded again. Here the cancel puts the blocking back to the building's own type: the target's footprint
    /// cleared, the type's set (<see cref="RestoreBlocking"/>), the construction flags around the anchor invalidated as
    /// <see cref="Start"/> does. No owner check in the original (core.game's command refuses another player's building).
    /// </summary>
    public void Cancel(Building b)
    {
        var up = b.Upgrade;
        if (!up.Active) return;
        if (!up.Site.Paused) village.AbortAndReturnGoods(b);
        var type = up.SiteType;
        var refund = RemovalSpill.CollectReturnedGoods(type.Construction.FrameCost, type.Construction.Cost, up.Site.RemainingA, up.Site.RemainingB);
        if (village.EntranceFlagOf(b) is { } flag && transport is not null)
        {
            var goods = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
            foreach (var (good, n) in refund.Entries) goods[good] = n;
            var collected = World.Wants<GoodsSpilled>() ? RemovalSpill.Amounts(goods) : null;
            RemovalSpill.Spill(goods, g => flag.Stacks.IsFullForGood(g), g => transport.PutPackageOnFlag(flag, g));
            if (collected is not null) village.EmitSpilled(b, flag, collected, goods, true);
        }
        DeleteSite(b);
        RestoreBlocking(b);
        up.Active = false;
        up.Target = null;
        World.Emit(new UpgradeCancelled(b.Id));
    }

    /// <summary>
    /// The fix of <see cref="Cancel"/>: the footprint blocked with the target's size mask (<see cref="Building.BlockingSize"/>)
    /// cleared and blocked again with the building's own type's size, the reverse of <see cref="Start"/>'s re-blocking, then
    /// the construction flags within radius 4 of the anchor invalidated as <see cref="Start"/> invalidates them. Nothing happens
    /// when the sizes agree.
    /// </summary>
    void RestoreBlocking(Building b)
    {
        int own = b.Definition.Size;
        if (b.BlockingSize == own) return;
        var map = World.System<MapSystem>();
        VillageSystem.SetBlocking(b.Cell, b.BlockingSize, map, false);
        b.BlockingSize = own;
        VillageSystem.SetBlocking(b.Cell, own, map, true);
        World.MapBatch.InvalidateConstructionAround(b.Cell, map.Width, map.Height);
    }
}
