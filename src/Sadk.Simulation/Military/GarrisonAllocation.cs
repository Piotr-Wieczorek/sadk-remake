using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>NMilitary::Allocation</c> (military.md §3.2), owned by <see cref="MilitarySystem"/>: every 21st update the garrison of each
/// territory building is brought toward its wanted size (<c>Allocation::Update</c> S 00574a00).
/// </summary>
public sealed class GarrisonAllocation : MilitaryPart
{
    internal GarrisonAllocation(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    Garrisons Garrisons => Military.Garrisons;

    /// <summary>
    /// <c>Allocation+4</c>: 20 from the constructor; a pass runs when it is 0, then it is 20 again (S 00574a00).
    /// </summary>
    public int Countdown { get; internal set; } = Period;

    /// <summary>
    /// The allocation's countdown reset (S 00574a00: <c>0x14</c>).
    /// </summary>
    public const int Period = 20;

    // ── allocation (every 21st update) ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::Allocation::Update</c> S 00574a00 (military.md §3.2): over the territory buildings that are not depots,
    /// finished and not under attack: <c>deficit = wanted − garrison − open orders</c>; above 0 one order for the level-0
    /// soldier of the building's kind; below 0 the oldest orders are cancelled, absent garrison entries unlinked (no
    /// cooldown), and when the cooldown is 0 the weakest present soldier in no fight is dismissed (cooldown 10).
    /// <para>
    /// [deviation: crash] S 00566140: the original passes the index −1 unchecked when every present soldier is in a fight and
    /// ends the process (<c>Soldiers::GetSoldierObject</c> → <c>_invalid_parameter</c>); here nobody is dismissed then
    /// (military.md §10 Q4).
    /// </para>
    /// </summary>
    internal void Update()
    {
        if (Countdown != 0)
        {
            Countdown--;
            return;
        }
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b.Definition.Depot || !b.Finished || b.Fight.IsValid) continue;
            AllocateBuilding(b);
        }
        Countdown = Period;
    }

    void AllocateBuilding(Building b)
    {
        int size = Garrisons.WantedGarrison(b);
        int pending = b.Orders.Count;
        int present = b.Military.Garrison.Count;
        int deficit = size - present - pending;
        if (deficit > 0)
        {
            if (Garrisons.TribeOf(b.Owner) is { } tribe && SoldierTable.GetSoldier(Config, tribe, b.SoldierKind, 0)?.Entry is { } good)
                Village.CreateBuildingOrder(b, good);
            return;
        }
        if (deficit == 0) return;
        while (pending != 0 && deficit < 0)
        {
            Village.RemoveOrder(b.Orders[0]);
            deficit++;
            pending--;
        }
        int i = 0;
        while (present != 0)
        {
            if (deficit >= 0 || i >= present)
            {
                if (deficit < 0 && b.Military.CooldownTicks == 0)
                {
                    int weakest = FindWeakestSoldier(b, true);
                    if (Garrisons.GarrisonAt(b, weakest) is { } s) Garrisons.ReleaseSoldier(b, s);
                }
                break;
            }
            var soldier = Garrisons.GarrisonAt(b, i);
            if (soldier is not null && Garrisons.IsPresentInBuilding(soldier, true)) i++;
            else
            {
                if (soldier is not null) Garrisons.UnlinkSoldier(b, soldier);
                else b.Military.Garrison.RemoveAt(i);
                deficit++;
                present--;
            }
        }
    }

    /// <summary>
    /// <c>Soldiers::FindWeakestSoldier(presentOnly)</c> S 00566220: the index of the lowest level (from 5 down, strict, the first
    /// of that level in list order), with <paramref name="presentOnly"/> among the soldiers present in no fight; −1 for none.
    /// </summary>
    int FindWeakestSoldier(Building b, bool presentOnly)
    {
        int bestIndex = -1, bestLevel = SoldierTable.Levels;
        for (int i = 0; i < b.Military.Garrison.Count; i++)
        {
            if (Garrisons.GarrisonAt(b, i) is not { } s) continue;
            if (presentOnly && !Garrisons.IsPresentInBuilding(s, false)) continue;
            int level = Garrisons.LevelOf(s);
            if (level < bestLevel)
            {
                bestLevel = level;
                bestIndex = i;
            }
        }
        return bestIndex;
    }

}
