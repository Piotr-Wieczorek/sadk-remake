using Core.Game.AI.Construction;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Economy;

/// <summary>
/// <c>NAI::DestructionSystem</c> (ai-player.md §3.9; <c>Update</c> S 0058de80, read 2026-10-16): one branch per tick: every 41
/// ticks the next own building in Unique order is demolished when it is useless; else every 59 ticks the cells' demolish
/// requests; else the next own flag is removed when nothing uses it.
/// </summary>
public sealed class DestructionSystem
{
    readonly AiPlayer player;
    // the cells as they stood before the demolitions, reused per call
    readonly List<AiCell> cells = new();

    internal DestructionSystem(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x0c: the index of the flag step in the owner's flag list.
    /// </summary>
    public uint FlagCursor { get; private set; }

    /// <summary>
    /// +0x10: the building step's key: the lowest Unique still to visit, −1 after the last (a signed 64-bit key, so −1 starts
    /// over at the first building).
    /// </summary>
    public long BuildingCursor { get; private set; } = -1;

    /// <summary>
    /// <c>Generic_Activate_Zero0C_Invalid10_14</c> S 005a1f10: flag cursor 0, building cursor −1, active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        FlagCursor = 0;
        BuildingCursor = -1;
        Active = true;
    }

    internal void Deactivate() => Active = false;

    /// <summary>
    /// S 0058de80 with <c>t</c> the player's tick:
    /// <list type="bullet">
    /// <item><description><c>t % 41 == 0</c>: the first building of the mirror with a Unique at or above the cursor
    /// (<c>lower_bound</c>; none: the cursor becomes −1); the cursor moves past it; a building that is not military, depot,
    /// consumer, casern or working mode 9 is demolished when <see cref="CanDemolish"/> holds;</description></item>
    /// <item><description>else <c>t % 59 == 0</c>: every cell with an armed demolish trigger demolishes the first building of its
    /// default list whose type <c>size</c> (+0x3c) is the stored value and clears the request
    /// (<c>Cell::ClearDemolitionRequest</c> S 00594780);</description></item>
    /// <item><description>else: the flag at the cursor of the player's flag list (wrapping to 0 past the end) is removed
    /// (<c>NNet::System::RemoveFlag</c>) when <see cref="IsFlagRemovable"/>; the cursor advances either way.</description></item>
    /// </list>
    /// </summary>
    public void Update(uint t)
    {
        if (AiPlayer.Due(t, player.Periods.Demolition))
        {
            AiBuilding? next = null;
            foreach (var (id, b) in player.Buildings)
                if (id.Value >= BuildingCursor)
                {
                    next = b;
                    break;
                }
            if (next is null)
            {
                BuildingCursor = -1;
                return;
            }
            BuildingCursor = next.Id.Value + 1;
            if (!next.IsMilitary && !next.IsDepot && !next.IsConsumer && !next.IsCasern && !next.IsKind9 && CanDemolish(next)) Demolish(next);
        }
        else if (AiPlayer.Due(t, player.Periods.CellDemolition))
        {
            cells.Clear();
            cells.AddRange(player.Cells.All);
            foreach (var cell in cells)
            {
                if (!cell.DemolishTrigger.Active) continue;
                AiBuilding? victim = null;
                foreach (var b in cell.Default)
                    if (b.Village?.Definition.Size == cell.DemolishType)
                    {
                        victim = b;
                        break;
                    }
                if (victim is null) continue;
                Demolish(victim);
                cell.DemolishTrigger.Stop();
                cell.DemolishType = 0;
            }
            cells.Clear();
        }
        else if (player.World.TryGetSystem<StreetNetSystem>(out var net))
        {
            var flags = net.FlagsOf(player.Slot);
            if (flags.Count == 0) return;
            if (FlagCursor >= (uint)flags.Count) FlagCursor = 0;
            var flag = flags[(int)FlagCursor];
            if (IsFlagRemovable(net, flag)) net.RemoveFlag(flag.Id);
            FlagCursor++;
        }
    }

    /// <summary>
    /// <c>DestructionSystem::CanDemolishBuilding</c> S 0058dae0: the type has a slot-0 product and is not a catapult; a hunter
    /// (working mode 7) whose first worker is in a work cycle (<c>Worker::IsInWorkCycle</c> S 0065c7d0) stays; the product has
    /// <c>enableDeposits</c> or <c>enableFields</c>, or the type hunts; the building is a construction site or has a worker; and
    /// <see cref="SiteScore.Score"/> at its position is not above 0, or, above 0, the type fishes (working mode 3) and its
    /// productivity statistic is 0. A building whose product has the <see cref="AiGoodRolesDef.Timber"/> role stays when its
    /// cell has a forester and exactly one production of that good. [deviation: crash] S 0058dae0: the original reads worker slot 0
    /// unchecked; an empty slot counts as not working.
    /// </summary>
    public bool CanDemolish(AiBuilding b)
    {
        if (b.Village is not { } v) return false;
        var d = v.Definition;
        if (!AiData.HasProduct(d, 0) || d.Military.Catapult) return false;
        bool hunting = d.Production.WorkingMode == BuildingWorkingMode.Hunting;
        if (hunting && v.WorkerCount > 0 && player.World.TryGetSystem<SettlerSystem>(out var settlers)
            && settlers.ById(v.WorkerSlots[0]) is { IsInWorkCycle: true }) return false;
        int product = AiData.Product0(d);
        var g = player.Data.Good(product);
        if (!(g is { EnableDeposits: true } || g is { EnableFields: true } || hunting)) return false;
        if (v.Finished && v.WorkerCount <= 0) return false;
        float score = player.System.ScoreSite(player.Slot, AiData.IdOf(d), v.Cell);
        if (!(score <= 0f))
        {
            if (d.Production.WorkingMode != BuildingWorkingMode.Fishing) return false;
            float productivity = player.World.TryGetSystem<StatisticsSystem>(out var stats) && stats.Productivity.TryGet((ulong)v.Id.Value, out float p) ? p : 0f;
            if (productivity != 0f) return false;
        }
        if (EconomyTribe.HasRole(player.Data, product, AiRoleNames.Timber) && b.Cell is { } cell && cell.Consumers.Count > 0 && cell.CountObjectsOfType(product) == 1)
            return false;
        return true;
    }

    /// <summary>
    /// <c>DestructionSystem::DemolishBuilding</c> S 0058dc60: for each production of the building whose served need holds a
    /// resource claim, the claim is released and the need leaves its cell; then the village removes the building with spilling
    /// (<c>NVillage::System::RemoveBuilding(unique, true)</c>, <see cref="VillageSystem.RemoveBuilding"/>), whose removal
    /// notification drops the mirror.
    /// </summary>
    public void Demolish(AiBuilding b)
    {
        foreach (var p in b.Productions.ToList())
        {
            if (p.ServedNeed is not { } n || n.ResourcePos.X < 0) continue;
            player.ReleaseResourceClaim(n);
            if (n.Cell is { } c) AiPlayer.UnlinkNeedCell(n, c);
        }
        if (b.Village is { } v) player.Village.RemoveBuilding(v, true);
    }

    /// <summary>
    /// <c>DestructionSystem::IsFlagRemovable</c> S 0058ddb0: no harbour, no building, all package stacks empty, and either no
    /// street or exactly one street whose carrier and second carrier carry no package (<c>Carrier::IsCarryingPackage</c>
    /// S 0065a770).
    /// </summary>
    public static bool IsFlagRemovable(StreetNetSystem net, Flag flag)
    {
        if (flag.Harbour.IsValid || flag.Building.IsValid || !flag.Stacks.IsEmpty) return false;
        if (flag.Links.Count != 1) return flag.Links.Count == 0;
        var street = flag.Links[0].Street;
        if (street.Carrier.IsValid && net.IsCarryingPackage(street.Carrier)) return false;
        if (street.SecondCarrier.IsValid && net.IsCarryingPackage(street.SecondCarrier)) return false;
        return true;
    }

    /// <summary>
    /// <c>DestructionSystem::Store</c> S 0058d9f0: the tag <c>Ai DestructionSystem</c> v2, active, the flag cursor (u32), the
    /// building cursor (one 64-bit write).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai DestructionSystem", 2);
        w.Bool(Active);
        w.UInt32(FlagCursor);
        w.Int64(BuildingCursor);
    }

    /// <summary>
    /// <c>DestructionSystem::Load</c> S 0058da40: up to version 1 a 64-bit value in place of the flag cursor (read and dropped,
    /// cursor 0); the building cursor only from version 1 (else −1).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        int v = r.Section("Ai DestructionSystem", 0, 1, 2);
        Active = r.Bool();
        if (v >= 2) FlagCursor = r.UInt32();
        else
        {
            r.Int64();
            FlagCursor = 0;
        }
        BuildingCursor = v >= 1 ? r.Int64() : -1;
    }
}
