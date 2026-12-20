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
    /// <c>Allocation+4</c>: 20 from the constructor (<see cref="MilitaryLimitsSection.GarrisonAllocationPeriod"/> when the military
    /// starts); a pass runs when it is 0, then it is the period again (S 00574a00).
    /// </summary>
    public int Countdown { get; internal set; } = 20;

    // ── allocation (every 21st update) ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::Allocation::Update</c> S 00574a00 (military.md §3.2): over the territory buildings that are not depots,
    /// finished and not under attack: <c>deficit = wanted − garrison − open orders</c> (<c>wanted</c> the building's garrison
    /// policy's, <see cref="IGarrisonPolicy.WantedSize"/>); above 0 one order for the policy's good
    /// (<see cref="IGarrisonPolicy.NextOrder"/>: the level-0 soldier of the building's kind); below 0 the oldest orders are
    /// cancelled, absent garrison entries unlinked (no cooldown), and when the cooldown is 0 the policy's surplus soldier
    /// (<see cref="IGarrisonPolicy.Surplus"/>: the weakest present soldier in no fight) is dismissed (cooldown 10).
    /// <para>
    /// [deviation: crash] S 00566140: the original passes the index −1 unchecked when every present soldier is in a fight and
    /// ends the process (<c>Soldiers::GetSoldierObject</c> → <c>_invalid_parameter</c>); here nobody is dismissed then
    /// (military.md §10 Q4).
    /// </para>
    /// [decision: closed — a step of the military's tick; the wanted size is the garrison policy's]
    /// </summary>
    internal void Update()
    {
        if (Countdown != 0)
        {
            Countdown--;
            return;
        }
        // the buildings as they were at the start (an allocation may remove one), in a list of its own
        var buildings = updateBuildings;
        buildings.AddRange(Village.TerritoryBuildings);
        try
        {
            foreach (var b in buildings)
            {
                if (b.Definition.Depot || !b.Finished || b.Fight.IsValid) continue;
                AllocateBuilding(b);
            }
        }
        finally
        {
            buildings.Clear();
        }
        Countdown = Config.Limits.GarrisonAllocationPeriod;
    }

    readonly List<Building> updateBuildings = new();

    void AllocateBuilding(Building b)
    {
        var (policy, g) = Garrisons.PolicyOf(b);
        int size = policy.WantedSize(g);
        int pending = b.Orders.Count;
        int present = b.Military.Garrison.Count;
        int deficit = size - present - pending;
        if (deficit > 0)
        {
            if (policy.NextOrder(g) is { } good) Village.CreateBuildingOrder(b, good);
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
                    if (policy.Surplus(g) is { } s) Garrisons.ReleaseSoldier(b, s);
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

}
