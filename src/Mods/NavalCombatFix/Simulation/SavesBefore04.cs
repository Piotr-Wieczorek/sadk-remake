using Core.Game.Navy;
using NavalCombatFix.Combat;
using NavalCombatFix.Invasion;
using Sadk.Engine.Simulation;

namespace NavalCombatFix;

/// <summary>
/// The combat half of a save made before 0.4: the lent ships, the holds before a defended landing and the pickup waits, which
/// the section <c>navalcombatfix.combat</c> kept by ship, and the missions in the pickup, whose state had the number 0x100.
/// </summary>
public sealed class CombatBefore04 : ISaveUpgrade
{
    const int Pickup = 0x100;

    [Saved] public Dictionary<EntityId, EntityId> LentShips = new();
    [Saved] public Dictionary<EntityId, DefenceHold> Holds = new();
    [Saved] public Dictionary<EntityId, int> WaitSince = new();

    public void Upgrade(SaveLoad load)
    {
        var navy = load.World.System<NavySystem>();
        foreach (var ship in navy.Ships)
            if (ship.MilitaryState == Pickup) new MissionContext(navy, ship).Enter(NavalMission.Pickup);
        if (load.Former("navalcombatfix.combat") is not { } r) return;
        SavedFields.Load(this, r, load);
        var store = load.World.Components;
        foreach (var (ship, route) in LentShips.OrderBy(s => s.Key.Value))
            if (store.Ensure<LentShip>(ship, LentShip.Name) is { } lent) lent.Route = route;
        foreach (var (ship, old) in Holds.OrderBy(s => s.Key.Value))
            if (store.Ensure<DefenceHold>(ship, DefenceHold.Name) is { } hold)
                (hold.Landing, hold.Fight, hold.TakenSince) = (old.Landing, old.Fight, old.TakenSince);
        foreach (var (ship, since) in WaitSince.OrderBy(s => s.Key.Value))
            if (store.Ensure<PickupWait>(ship, PickupWait.Name) is { } wait) wait.Since = since;
    }
}

/// <summary>
/// The invasion half of a save made before 0.4: the waits for soldiers, which the section <c>navalcombatfix.invasion</c> kept
/// by ship, and the ships in an invasion, whose states were numbered from 0x100 on in <see cref="InvasionStates"/>' order.
/// </summary>
public sealed class InvasionsBefore04 : ISaveUpgrade
{
    const int First = 0x100;

    [Saved] public Dictionary<EntityId, int> WaitStarts = new();

    public void Upgrade(SaveLoad load)
    {
        var navy = load.World.System<NavySystem>();
        foreach (var ship in navy.Ships)
            if (ship.ExpeditionState - First is >= 0 and var n && n < InvasionStates.InOrder.Count)
                new ExpeditionContext(navy, ship).Enter(InvasionStates.InOrder[n]);
        if (load.Former(InvasionSystem.SystemId) is not { } r) return;
        SavedFields.Load(this, r, load);
        foreach (var (ship, since) in WaitStarts.OrderBy(s => s.Key.Value))
            if (load.World.Components.Ensure<InvasionWait>(ship, InvasionWait.Name) is { } wait) wait.Since = since;
    }
}
