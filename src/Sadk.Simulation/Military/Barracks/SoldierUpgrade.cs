using Core.Game.MapScript;
using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

/// <summary>
/// The promotion part of a barracks (<c>ai::village::SoldierUpgrade</c>, embedded at <c>SoldierTraining+0x10</c>,
/// military.md §2.5, §3.4): switched on (+0x04), the round-robin soldier kind (+0x08), whether a promotion is due at the end
/// of the running cycle (+0x0c), and the cost list (+0x10) <c>{the owner tribe's soldier upgrade good, 1}</c> (the coin). The
/// constructor S 00569ba0 makes it on, kind 1 (so the first promotion tries kind 0), inactive, with the coin of the owner's
/// tribe at placement.
/// </summary>
public sealed class SoldierUpgrade
{
    internal SoldierUpgrade(Ref<GoodDef>? coin) => Cost = new[] { new GoodAmount(coin, 1) };

    /// <summary>
    /// +0x04: switched on (command 0x20019 toggles it).
    /// </summary>
    public bool Enabled { get; internal set; } = true;

    /// <summary>
    /// +0x08: the soldier kind the last promotion tried (0 sword, 1 bow); flipped before each try.
    /// </summary>
    public int SoldierType { get; internal set; } = 1;

    /// <summary>
    /// +0x0c: a promotion is due when the running cycle finishes.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x10: <c>{coin, 1}</c>; a tribe without <c>tp_setSoldierUpgradeGoodId</c> has an entry without a good, which no stock
    /// holds.
    /// </summary>
    public IReadOnlyList<GoodAmount> Cost { get; }

    /// <summary>
    /// <c>SoldierUpgrade::FindUpgradableSoldier(kind)</c> S 005698a0: for the levels <c>0 .. max − 1</c> of the kind (the
    /// highest level cannot rise; nothing when <c>max</c> is below 1), the first soldier good that is not locked for the owner
    /// (<c>Player::IsLocked(3, good)</c>, <paramref name="locks"/>) and that the <b>output</b> stock holds; null for none.
    /// </summary>
    public static RegistryEntry? FindUpgradableSoldier(MilitaryConfigDef config, RegistryEntry? tribe, Stock output, int kind, JobLocks locks)
    {
        if (tribe is null) return null;
        int max = SoldierTable.GetMaxSoldierLevel(config, tribe, kind);
        for (int level = 0; level < max; level++)
            if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry is { } soldier && !locks.IsLocked(soldier)
                && output.HasGood(soldier))
                return soldier;
        return null;
    }

    /// <summary>
    /// <c>SoldierUpgrade::HasUpgradableSoldier</c> S 00569940: <see cref="FindUpgradableSoldier"/> finds one for kind 0 or 1.
    /// </summary>
    public static bool HasUpgradableSoldier(MilitaryConfigDef config, RegistryEntry? tribe, Stock output, JobLocks locks) =>
        FindUpgradableSoldier(config, tribe, output, 0, locks) is not null || FindUpgradableSoldier(config, tribe, output, 1, locks) is not null;

    /// <summary>
    /// <c>VillageSoldierUpgrade_CanStart</c> S 00569b60: switched on, the input stock holds the cost (a coin) and the output
    /// stock a soldier that can rise (<see cref="HasUpgradableSoldier"/>).
    /// </summary>
    public bool CanStart(MilitaryConfigDef config, RegistryEntry? tribe, Stock input, Stock output, JobLocks locks) =>
        Enabled && input.HasAll(Cost) && HasUpgradableSoldier(config, tribe, output, locks);

    /// <summary>
    /// <c>VillageSoldierUpgrade_Finish</c> S 00569970, read 2026-10-16:
    /// <list type="number">
    /// <item><description>the cost (the coin) moves from the input to the output stock (<c>Stock::TransferList</c>: what is
    /// there);</description></item>
    /// <item><description>up to two tries while the promotion is due: the kind flips (<c>(kind + 1) mod 2</c>), then for the
    /// levels from the first one <paramref name="rule"/> gives for <paramref name="owner"/> and the kind
    /// (<c>military.soldierUpgrade</c>; the original's <b>0</b>) .. max of that kind the first soldier good whose cost the output
    /// stock can pay
    /// (<c>SettlerSpawn::CanAffordGoodCost</c> S 00564320, an empty cost list always) is made there
    /// (<c>ExchangeCostForGood</c> S 00564340: the cost removed, one unit added), the cost is requested again, the statistics
    /// count the new soldier and the promotion is done;</description></item>
    /// <item><description>still due after two tries: when switched on, the cost goes back from the output to the input stock;
    /// the promotion is no longer due.</description></item>
    /// </list>
    /// The loop starts at level 0, whose cost is weapon and drink, so with those in the <b>output</b> stock a level-0 soldier
    /// is made here and the coin stays in the output stock ([original-bug] S 00569970, military.md §3.4: core.game's
    /// <see cref="OriginalSoldierUpgrade"/>; the Refined mod starts at level 1). A level the data skips (a gap below
    /// <c>max</c>) is passed over ([deviation: crash] S 00569970: the original reads it unchecked).
    /// </summary>
    internal void Finish(MilitaryConfigDef config, RegistryEntry? tribe, Stock input, Stock output, Village.Kernels.IWareRequests requests,
        Action<RegistryEntry> produced, ISoldierUpgradeRule rule, int owner)
    {
        input.TransferList(output, Cost);
        for (int tries = 0; ; )
        {
            if (!Active) return;
            SoldierType = (SoldierType + 1) % 2;
            int max = tribe is null ? -1 : SoldierTable.GetMaxSoldierLevel(config, tribe, SoldierType);
            for (int level = Math.Max(0, rule.FirstLevel(new SoldierUpgradeQuery(owner, SoldierType))); level <= max; level++)
            {
                if (SoldierTable.GetSoldier(config, tribe!, SoldierType, level)?.Entry is not { Definition: GoodDef def } soldier) continue;
                if (!output.CanAffordCost(def.Costs)) continue;
                output.ExchangeCostForGood(soldier, def.Costs);
                foreach (var entry in Cost)
                    if (GoodLists.GoodOf(entry) is { } good)
                        for (int i = 0; i < entry.Amount; i++) requests.AddRequest(good);
                produced(soldier);
                Active = false;
                break;
            }
            if (++tries > 1)
            {
                if (Active)
                {
                    if (Enabled) output.TransferList(input, Cost);
                    Active = false;
                }
                return;
            }
        }
    }

    /// <summary>
    /// <c>SoldierUpgrade::Store</c> S 00569ac0 (<c>VillageUpgrading</c> v0): enabled, the soldier kind, active.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("VillageUpgrading", 0);
        w.Bool(Enabled);
        w.Int32(SoldierType);
        w.Bool(Active);
    }

    /// <summary>
    /// The load of <see cref="Save"/>.
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("VillageUpgrading", 0);
        Enabled = r.Bool();
        SoldierType = r.Int32();
        Active = r.Bool();
    }
}
