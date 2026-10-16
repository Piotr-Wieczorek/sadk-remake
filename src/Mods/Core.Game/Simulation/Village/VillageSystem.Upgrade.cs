using Core.Game.Logic;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// Building upgrades (NVillage::Upgrade, village-buildings.md §3.13, §3.19; game-commands.md 0x2000F, 0x20010), read in Ghidra
// 2026-10-16: GetBlockReason S 005670c0, Start S 005671a0, Update S 00567590, Complete S 005672c0, Cancel S 00567320,
// Building::SetType S 0055c110, Hitpoints::RescaleToTypeMax S 0055b990, Construction::dtor S 0055e8c0, the executors
// HandleStartUpgrade S 00781540 and HandleCancelUpgrade S 007815d0.
public sealed partial class VillageSystem : IUpgradeQueries
{
    /// <summary>
    /// <c>NVillage::Upgrade::GetBlockReason</c> S 005670c0, tested in this order:
    /// <list type="number">
    /// <item><description>4: the building's <c>variantKey</c> differs from its owner's tribe (a conquered building of another
    /// tribe);</description></item>
    /// <item><description>3: the building's own construction has work left or a builder still bound, or an upgrade runs;</description></item>
    /// <item><description>1: the type has no <c>upgrade</c>;</description></item>
    /// <item><description>2: the target's size mask differs and <c>CanPlaceBuildingTypeAt(target, anchor, owner,
    /// ignoreCentre = true)</c> S 005301c0 fails;</description></item>
    /// <item><description>0: the upgrade can start.</description></item>
    /// </list>
    /// </summary>
    public int UpgradeBlockReason(Building b)
    {
        int ownerTribe = PlayerTable.IsSlot(b.Owner) ? World.System<PlayerTable>()[b.Owner].TribeId : -1;
        if (b.VariantKey != ownerTribe) return 4;
        if (b.Construction.IsUnderConstruction || b.OwnBuilder.IsValid || b.Upgrade.Active) return 3;
        if (UpgradeTargetOf(b) is not { } target) return 1;
        var targetDef = (BuildingDef)target.Definition;
        if (targetDef.Size != b.Definition.Size
            && !World.System<MapSystem>().Query.CanPlaceBuildingTypeAt(targetDef, b.Cell, b.Owner, ignoreCentre: true))
            return 2;
        return 0;
    }

    /// <summary>
    /// The type's <c>upgrade</c> (<c>BuildingProperty+0xe8</c>, <c>bp_setUpgrade</c>), or null for −1 or an unresolved reference.
    /// </summary>
    static RegistryEntry? UpgradeTargetOf(Building b) => b.Definition.Military.Upgrade is { IsResolved: true } r ? r.Entry : null;

    /// <inheritdoc/>
    public int GetUpgradeBlockReason(EntityId building) => ById(building) is { } b ? UpgradeBlockReason(b) : -1;

    /// <summary>
    /// <c>NVillage::Upgrade::Start</c> S 005671a0 (command 0x2000f after a block reason of 0):
    /// <list type="number">
    /// <item><description><c>bActive</c> set, the target taken from the type's <c>upgrade</c>;</description></item>
    /// <item><description>a new construction (1/1, typed with the building's current type by its constructor S 0055e460) and a
    /// new bulldozing helper;</description></item>
    /// <item><description><c>Bulldozing::Begin(target)</c> S 00568040: the ground levelled for the target's size and
    /// <c>StartWithType(target)</c> on the effective construction, now the upgrade's: the <b>full</b> cost of the target
    /// requested, one request per unit into the building's single request list (<see cref="BeginBulldozing"/>);</description></item>
    /// <item><description>the footprint blocking cleared with the old size mask and set with the target's
    /// (<c>BlockingState_Clear</c> S 00566e90, <c>Blocking::Set</c> S 00566fc0);</description></item>
    /// <item><description>the construction flags within radius 4 of the anchor invalidated (S 005323b0);</description></item>
    /// <item><description>"upgrade started" (<see cref="UpgradeStarted"/>, callback slot +0x10).</description></item>
    /// </list>
    /// No owner check (the executor S 00781540 tests only the block reason).
    /// </summary>
    public void StartUpgrade(Building b)
    {
        var target = UpgradeTargetOf(b)!;
        var up = b.Upgrade;
        up.Active = true;
        up.Target = target;
        up.Site = new ConstructionSite();
        up.SiteTypeEntry = b.Type;
        up.Builder = EntityId.None;
        up.BulldozingType = target;
        var map = World.System<MapSystem>();
        BeginBulldozing(b, target, map);
        SetBlocking(b.Cell, b.BlockingSize, map, false);
        b.BlockingSize = ((BuildingDef)target.Definition).Size;
        SetBlocking(b.Cell, b.BlockingSize, map, true);
        World.MapBatch.InvalidateConstructionAround(b.Cell, map.Width, map.Height);
        World.Emit(new UpgradeStarted(b.Id, target));
    }

    /// <summary>
    /// <c>NVillage::Upgrade::Update</c> S 00567590, first in the finished branch of <c>Building::Update</c> S 0055e2f0: while an
    /// upgrade runs and its construction has work left, the builder request (<c>Construction::Update</c> S 0055ea90,
    /// <see cref="UpdateConstructionSite"/>); once no work is left and no builder is bound any more, the completion
    /// (<see cref="CompleteUpgrade"/>). The builder finishes the last unit in the settlers' step and leaves the site in the same
    /// update, so the completion comes in the village step of the next tick.
    /// </summary>
    void UpdateUpgrade(Building b)
    {
        var up = b.Upgrade;
        if (!up.Active) return;
        if (up.Site.IsUnderConstruction)
        {
            UpdateConstructionSite(b, up.Site);
            return;
        }
        if (!up.Builder.IsValid) CompleteUpgrade(b);
    }

    /// <summary>
    /// <c>NVillage::Upgrade::Complete</c> S 005672c0: the upgrade's construction deleted (<c>Construction::dtor</c> S 0055e8c0:
    /// its site stock reset, the builder released) and the bulldozing helper; <c>bActive</c> cleared; the building's type
    /// replaced by the target (<see cref="SetType"/>); the hit points rescaled to the new type (<see cref="RescaleHitpoints"/>,
    /// which clamps the input stock, §3.19); the target cleared.
    /// </summary>
    void CompleteUpgrade(Building b)
    {
        var up = b.Upgrade;
        var target = up.Target!;
        DeleteUpgradeSite(b);
        up.Active = false;
        SetType(b, target);
        RescaleHitpoints(b);
        up.Target = null;
    }

    /// <summary>
    /// The upgrade's construction and bulldozing deleted (<c>Construction::dtor</c> S 0055e8c0, while the upgrade is still the
    /// effective construction): the site stock reset (<c>Stock::Reset</c>: what is left in it is gone), the builder released
    /// (<see cref="ReleaseBuilder"/>: a bound builder unlinked, else the open constructor orders cancelled).
    /// </summary>
    void DeleteUpgradeSite(Building b)
    {
        var up = b.Upgrade;
        up.Site.Stock.Reset();
        ReleaseBuilder(b);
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
    /// (<see cref="ActivateTerritory"/>: the new range's source, the sight). The building keeps its id, its category lists, its
    /// own construction (still typed with the old type) and its stocks.
    /// </summary>
    void SetType(Building b, RegistryEntry type)
    {
        b.MaxHitpoints = b.MaxHitpoints;   // Hitpoints+0x0c keeps the old type's value until the rescale
        b.Type = type;
        b.TypeId = type.OriginalId ?? -1;
        b.Destroyed = true;
        World.Emit(new BuildingRemoved(b.Id, b.Type, b.Owner, b.Cell, b.FinePos, RemoveReason.TypeChanged, false, true, b.Tribe));
        b.Destroyed = false;
        World.Emit(b.Added(AddReason.TypeChanged));
        if (b.TerritoryActive)
        {
            b.TerritoryActive = false;
            ActivateTerritory(b, World.System<MapSystem>());
        }
    }

    /// <summary>
    /// <c>Hitpoints::RescaleToTypeMax</c> S 0055b990 (disassembly: <c>FILD hp; FIDIV max; FSTP float; FLD; FIMUL health;
    /// __ftol2_sse</c>): <c>hitpoints = trunc(float(hp / maxHitpoints) × newHealth)</c>, <c>maxHitpoints = newHealth</c>, then
    /// the change handler (<see cref="OnHitpointsChanged"/>: input requests rebalanced, the input stock clamped to the new
    /// type's scaled stock limit without changing its total, a building below 1 hit point removed).
    /// </summary>
    void RescaleHitpoints(Building b)
    {
        int health = b.Definition.Health;
        float ratio = (float)b.Hitpoints / b.MaxHitpoints;
        b.Hitpoints = Ftol(ratio * health);
        b.MaxHitpoints = health;
        OnHitpointsChanged(b);
    }

    /// <summary>
    /// <c>__ftol2_sse</c> S 006f2af0: truncation toward 0; NaN and values outside the 32-bit range give the integer indefinite
    /// 0x80000000 (a type without hit points divides by 0 here).
    /// </summary>
    static int Ftol(float v) => float.IsNaN(v) || v >= 2147483648f || v < -2147483648f ? int.MinValue : (int)v;

    /// <summary>
    /// <c>NVillage::Upgrade::Cancel</c> S 00567320 (command 0x20010 while an upgrade runs):
    /// <list type="number">
    /// <item><description>a site not yet paused is aborted (<see cref="AbortAndReturnGoods"/>: requests cleared, builder released,
    /// the site stock onto the entrance flag until the flag is full for a good), even one without work left;</description></item>
    /// <item><description>the refund of the upgrade's construction (<c>CollectReturnedGoods</c> S 0055e510 with its fractions and
    /// the target's lists; <b>no</b> halving) spilled onto the entrance flag (<c>SpillGoodsOntoFlag</c> S 0064d9d0, stopping
    /// at the first full stack);</description></item>
    /// <item><description>the construction and the bulldozing deleted (<see cref="DeleteUpgradeSite"/>): units of the site stock
    /// that did not fit on the flag are deleted with it (<c>Construction::dtor</c> S 0055e8c0 resets the stock first);</description></item>
    /// <item><description><c>bActive</c> cleared, the target cleared, "upgrade cancelled" (<see cref="UpgradeCancelled"/>, slot
    /// +0x14).</description></item>
    /// </list>
    /// The blocking keeps the target's size mask (<see cref="Building.BlockingSize"/>). No owner check.
    /// </summary>
    public void CancelUpgrade(Building b)
    {
        var up = b.Upgrade;
        if (!up.Active) return;
        if (!up.Site.Paused) AbortAndReturnGoods(b);
        var type = up.SiteType;
        var refund = RemovalSpill.CollectReturnedGoods(type.Construction.FrameCost, type.Construction.Cost, up.Site.RemainingA, up.Site.RemainingB);
        if (EntranceFlagOf(b) is { } flag && TransportSys is { } transport)
        {
            var goods = new SortedDictionary<RegistryEntry, int>(GoodOrder.Instance);
            foreach (var (good, n) in refund.Entries) goods[good] = n;
            RemovalSpill.Spill(goods, g => flag.Stacks.IsFullForGood(g), g => transport.PutPackageOnFlag(flag, g));
        }
        DeleteUpgradeSite(b);
        up.Active = false;
        up.Target = null;
        World.Emit(new UpgradeCancelled(b.Id));
    }

    /// <summary>
    /// The effective construction announced after a change: <see cref="UpgradeChanged"/> for the upgrade's,
    /// <see cref="ConstructionChanged"/> for the building's own.
    /// </summary>
    void AnnounceConstruction(Building b)
    {
        var site = b.EffectiveConstruction;
        if (b.Upgrade.Active) World.Emit(new UpgradeChanged(b.Id, site.RemainingA, site.RemainingB, site.Paused));
        else World.Emit(new ConstructionChanged(b.Id, site.RemainingA, site.RemainingB, site.Paused));
    }

    /// <summary>
    /// The upgrade's part of the building checksum (<c>Upgrade::Serialize</c> S 00567410 in <c>StoreForChecksum</c> order):
    /// <c>bActive</c>; when active the target type id, the upgrade construction (remainingA, remainingB, builder, site stock,
    /// type, paused) and the bulldozing helper's type.
    /// </summary>
    static void WriteUpgradeChecksum(Building b, ChecksumWriter w)
    {
        var up = b.Upgrade;
        w.Bool(up.Active);
        if (!up.Active) return;
        w.Int32(up.Target?.OriginalId ?? -1);
        w.Single(up.Site.RemainingA);
        w.Single(up.Site.RemainingB);
        w.Int64(up.Builder.Value);
        up.Site.Stock.WriteChecksum(w);
        w.Int32(up.SiteTypeEntry?.OriginalId ?? -1);
        w.Bool(up.Site.Paused);
        w.Int32(up.BulldozingType?.OriginalId ?? -1);
    }
}

/// <summary>
/// <c>0x2000F GE_Military_Upgrade</c> (<c>EventInt64</c>: building unique; sender <c>SendStartUpgrade</c> S 00781470, action
/// 5; <c>HandleStartUpgrade</c> S 00781540): start the building's upgrade (<see cref="VillageSystem.StartUpgrade"/>) when
/// <c>Upgrade::GetBlockReason</c> is 0. No owner check. The original ignores a blocked command silently; here it is refused
/// with the reason (<c>blocked-&lt;n&gt;</c>), so the sender learns it.
/// </summary>
[GameCommand("core.game.startupgrade", Original = 0x2000F)]
public sealed record StartUpgrade(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var exists = VillageCommandChecks.Exists(ctx, Building);
        if (!exists.Accepted) return exists;
        var village = ctx.World.System<VillageSystem>();
        int reason = village.UpgradeBlockReason(village.ById(new EntityId(Building))!);
        return reason == 0 ? CommandResult.Ok : CommandResult.Refused($"blocked-{reason}");
    }

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b && village.UpgradeBlockReason(b) == 0) village.StartUpgrade(b);
    }
}

/// <summary>
/// <c>0x20010 GE_Military_CancelUpgrade</c> (<c>EventInt64</c>: building unique; sender action 30; <c>HandleCancelUpgrade</c>
/// S 007815d0): cancel the building's running upgrade (<see cref="VillageSystem.CancelUpgrade"/>). No owner check. A
/// building without a running upgrade ignores it in the original; here it is refused (<c>not-upgrading</c>).
/// </summary>
[GameCommand("core.game.cancelupgrade", Original = 0x20010)]
public sealed record CancelUpgrade(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var exists = VillageCommandChecks.Exists(ctx, Building);
        if (!exists.Accepted) return exists;
        return ctx.World.System<VillageSystem>().ById(new EntityId(Building))!.Upgrade.Active ? CommandResult.Ok : CommandResult.Refused("not-upgrading");
    }

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { Upgrade.Active: true } b) village.CancelUpgrade(b);
    }
}
