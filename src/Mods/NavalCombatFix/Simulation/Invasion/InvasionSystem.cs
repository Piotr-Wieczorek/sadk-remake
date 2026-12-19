using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Invasion;

/// <summary>
/// The naval invasion's memory and its answers (<c>invasion.cpp</c>): when each ship began to wait for its soldiers (the
/// boarding before and after the battle, <c>g_waits</c>), forgotten when the ship goes (<c>invasion_forget_ship</c>, which
/// the original calls from the ship's destructor hook); the takeover's plan while a founding runs (<c>takeover.cpp</c>
/// <c>g_plan</c>); and the client's view (<see cref="IInvasionQueries"/>).
/// <para>
/// The original keeps the waits in memory, at most 32, and starts them again after a load; here they are saved, without
/// the cap, so a game saved while a ship waits for its soldiers loads and runs on as it would have.
/// </para>
/// </summary>
[SimSystem(SystemId, After = "core.game.navy")]
public sealed class InvasionSystem : SimSystem, IInvasionQueries
{
    /// <summary>
    /// The system's id.
    /// </summary>
    public const string SystemId = "navalcombatfix.invasion";

    /// <summary>
    /// <c>invasion.cpp</c> <c>kScoutRadius</c>: the cells around a free harbour the player must have explored for an invasion.
    /// </summary>
    public const int ScoutRadius = 3;

    /// <summary>
    /// The tick each ship began to wait for its soldiers (<c>invasion.cpp</c> <c>Wait</c>), by ship: read from the ships'
    /// components (<see cref="InvasionWait"/>), which the world's component store saves, hashes and drops with the ship.
    /// </summary>
    public IReadOnlyDictionary<EntityId, int> WaitStarts =>
        World.Components.All(InvasionWait.Name).ToDictionary(c => c.Holder.EntityId, c => ((InvasionWait)c.State).Since);

    /// <summary>
    /// The takeover being founded (<c>takeover.cpp</c> <c>g_plan</c>): set only while the expedition's founding step runs for a
    /// takeover, so the building position and the placed building follow it; null between ticks, never saved.
    /// </summary>
    internal TakeoverPlan? Plan { get; set; }

    /// <summary>
    /// <c>invasion.cpp</c> <c>waited_too_long</c>: the first call for a ship starts its wait (false); afterwards true once
    /// <paramref name="timeout"/> ticks have passed since.
    /// </summary>
    public bool WaitedTooLong(Ship ship, int timeout)
    {
        int now = World.Tick;
        if (World.Components.Get<InvasionWait>(ship.Id, InvasionWait.Name) is { } wait) return now - wait.Since >= timeout;
        if (World.Components.Ensure<InvasionWait>(ship.Id, InvasionWait.Name) is { } begun) begun.Since = now;
        return false;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>stop_waiting</c>: the ship's wait forgotten.
    /// </summary>
    public void StopWaiting(Ship ship) => World.Components.Detach(ship.Id, InvasionWait.Name);

    /// <inheritdoc/>
    public int InvasionBlockReason(EntityId route, int player)
    {
        var navy = World.System<NavySystem>();
        return navy.RouteById(route) is { } r ? (int)BlockFor(navy, r, player) : -1;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>invasion_reason</c>, the first that holds: the route does not run from one of the player's
    /// harbours to a free one (<see cref="InvasionEnds"/>); the free harbour is not explored within
    /// <see cref="ScoutRadius"/> (<c>scouted</c>, <c>Exploration::HasUnexploredInRadius</c>); a colony fits there
    /// (<see cref="ColonyFits(NavySystem, Harbour, int)"/>); no ship can be assigned
    /// (<see cref="Expeditions.GetAssignShipBlockReason"/> not 0, <c>CanAssignShip</c> S 005baa90).
    /// </summary>
    public static InvasionBlock BlockFor(NavySystem navy, ShipRoute? route, int player)
    {
        if (route is null || !InvasionEnds(navy, route, player, out _, out var landing)) return InvasionBlock.NoNeutralHarbour;
        if (navy.World.System<MapSystem>().HasUnexploredInRadius(landing.Cell, player, ScoutRadius)) return InvasionBlock.NotScouted;
        if (ColonyFits(navy, landing, player)) return InvasionBlock.ColonyFits;
        if (navy.Expeditions.GetAssignShipBlockReason(route, player) != 0) return InvasionBlock.NoShip;
        return InvasionBlock.Ready;
    }

    /// <summary>
    /// <c>invasion.cpp</c> <c>invasion_ends</c>: harbour A the player's and B free (home A, landing B), or the reverse. A player
    /// index outside the slots has no ends [deviation: crash] (the original's exploration test would read outside its
    /// table for one).
    /// </summary>
    public static bool InvasionEnds(NavySystem navy, ShipRoute route, int player, out Harbour home, out Harbour landing)
    {
        home = landing = null!;
        if (!PlayerTable.IsSlot(player) || navy.HarbourById(route.HarbourA) is not { } a || navy.HarbourById(route.HarbourB) is not { } b)
            return false;
        if (a.Owner == player && b.Owner == -1)
        {
            (home, landing) = (a, b);
            return true;
        }
        if (b.Owner == player && a.Owner == -1)
        {
            (home, landing) = (b, a);
            return true;
        }
        return false;
    }

    /// <summary>
    /// <c>landing.cpp</c> <c>colony_fits</c>: room for the player's expedition building (<see cref="Expeditions.ExpeditionBuilding"/>,
    /// <c>ShipConfig::GetExpeditionBuilding</c> S 00555510) at the harbour, by the expedition's own search
    /// (<see cref="Expeditions.FindBuildingPosition(Harbour, BuildingDef, int)"/>, S 005b7e50, which visits the cells the
    /// mod's square scan visits). No such building: false (the original's fatal error).
    /// </summary>
    public static bool ColonyFits(NavySystem navy, Harbour harbour, int player) =>
        navy.Expeditions.ExpeditionBuilding(player)?.Definition is BuildingDef type && ColonyFits(navy, harbour, type, player);

    /// <summary>
    /// Room for a building of the type at the harbour for the player (<see cref="ColonyFits(NavySystem, Harbour, int)"/> with
    /// the building given).
    /// </summary>
    public static bool ColonyFits(NavySystem navy, Harbour harbour, BuildingDef type, int player) =>
        navy.Expeditions.FindBuildingPosition(harbour, type, player).X != -1;
}

/// <summary>
/// A ship of an invasion waiting for its soldiers (<c>invasion.cpp</c> <c>Wait</c>): the tick its wait began. The ship's
/// component <c>navalcombatfix.invasionWait</c>.
/// </summary>
public sealed class InvasionWait : SavedComponentState
{
    /// <summary>
    /// The component's name.
    /// </summary>
    public const string Name = "navalcombatfix.invasionWait";

    [Saved] public int Since { get; set; }
}

[SlotImplementation(InvasionWait.Name)]
public sealed class InvasionWaitType : IComponentType
{
    public IEnumerable<string> CheckParameters(SlotUse use, Sadk.Engine.Registry.Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new InvasionWait();
}
