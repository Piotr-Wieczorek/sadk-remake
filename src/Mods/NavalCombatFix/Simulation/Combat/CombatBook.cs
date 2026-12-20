using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Combat;

/// <summary>
/// A defenders' ship waiting at its landing for the defence to be decided (<c>combat.cpp</c> <c>DefenceHold</c>,
/// <see cref="NavalMission"/>): the landing it waits at and since when the attacked building is no longer its player's. The
/// ship's component <c>navalcombatfix.hold</c>.
/// </summary>
public sealed class DefenceHold : SavedComponentState
{
    /// <summary>
    /// The component's name.
    /// </summary>
    public const string Name = "navalcombatfix.hold";

    /// <summary>
    /// The harbour the ship waits at, remembered when the wait begins: losing that harbour clears the ship's own target harbour
    /// (S 005b5370 → <c>Movement::ClearRoute</c>), and <see cref="NavalFerry"/> still needs to know where the ship lies.
    /// </summary>
    [Saved] public EntityId Landing { get; set; } = EntityId.None;

    /// <summary>
    /// The fight the ship carries defenders to; its end (<see cref="FightEnded"/>) ends the wait.
    /// </summary>
    [Saved] public EntityId Fight { get; set; } = EntityId.None;

    /// <summary>
    /// The tick the attacked building was first seen taken; −1 while it holds.
    /// </summary>
    [Saved] public int TakenSince { get; set; } = -1;
}

/// <summary>
/// A route ship lent to a fight (<c>combat.cpp</c> <c>g_lent</c>): the sea street it served, to give it back to. The ship's
/// component <c>navalcombatfix.lent</c>.
/// </summary>
public sealed class LentShip : SavedComponentState
{
    /// <summary>
    /// The component's name.
    /// </summary>
    public const string Name = "navalcombatfix.lent";

    [Saved] public EntityId Route { get; set; } = EntityId.None;
}

/// <summary>
/// A pickup waiting at its harbour (<c>retreat.cpp</c> <c>Pickup</c>): the tick its wait began. The ship's component
/// <c>navalcombatfix.pickup</c>.
/// </summary>
public sealed class PickupWait : SavedComponentState
{
    /// <summary>
    /// The component's name.
    /// </summary>
    public const string Name = "navalcombatfix.pickup";

    [Saved] public int Since { get; set; }
}

[SlotImplementation(DefenceHold.Name)]
public sealed class DefenceHoldType : IComponentType
{
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new DefenceHold();
}

[SlotImplementation(LentShip.Name)]
public sealed class LentShipType : IComponentType
{
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new LentShip();
}

[SlotImplementation(PickupWait.Name)]
public sealed class PickupWaitType : IComponentType
{
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new PickupWait();
}

/// <summary>
/// What the combat half of navalcombatfix remembers about ships between ticks (<c>combat.cpp</c> <c>g_lent</c> and
/// <c>g_holds</c>, <c>retreat.cpp</c> <c>g_pickups</c>): the route ships lent to a fight with the sea street each served, the
/// defenders' ships waiting at their landing, and the start of each pickup's wait. The original mod kept these in memory, not
/// in the game's save ("after loading a game the wait starts again"); here each is a component of its ship
/// (<see cref="LentShip"/>, <see cref="DefenceHold"/>, <see cref="PickupWait"/>) in the world's component store, so a save
/// made mid-pickup or mid-defence loads and runs on as the uninterrupted match does, and they are in the lockstep check.
/// Pieces keep no match state; they read and write the ships' components through this system.
/// <para>
/// A ship's entries go with the ship on any path (the store drops a removed entity's components; the original mod's hook on
/// <c>NNavy::Ship::dtor</c> S 005baf20 <c>ship_dtor</c>); a defence's wait goes when its fight ends (<see cref="FightEnded"/>,
/// where <c>hold_for_defence</c> found no fight). The original's tables held 64 entries each; these have no limit.
/// </para>
/// </summary>
[SimSystem("navalcombatfix.combat", After = "core.game.navy")]
public sealed class CombatBook : SimSystem
{
    ComponentStore Store => World.Components;

    /// <summary>
    /// The route ships lent to a fight (<c>take_route_ship</c>, <c>take_street_ship</c>): ship → the sea street's route it served,
    /// which <see cref="NavalFerry"/> gives it back to when its mission is over (<c>give_back</c>); read from the ships'
    /// components (<see cref="LentShip"/>).
    /// </summary>
    public IReadOnlyDictionary<EntityId, EntityId> LentShips =>
        Store.All(LentShip.Name).ToDictionary(c => c.Holder.EntityId, c => ((LentShip)c.State).Route);

    /// <summary>
    /// The defenders' ships waiting at their landing (<c>hold_for_defence</c>): ship → its wait, read from the ships' components.
    /// </summary>
    public IReadOnlyDictionary<EntityId, DefenceHold> Holds =>
        Store.All(DefenceHold.Name).ToDictionary(c => c.Holder.EntityId, c => (DefenceHold)c.State);

    /// <summary>
    /// The pickups waiting at their harbour (<c>retreat.cpp</c> <c>Pickup</c>): ship → the tick its wait began, read from the
    /// ships' components (<see cref="PickupWait"/>).
    /// </summary>
    public IReadOnlyDictionary<EntityId, int> WaitSince =>
        Store.All(PickupWait.Name).ToDictionary(c => c.Holder.EntityId, c => ((PickupWait)c.State).Since);

    /// <inheritdoc/>
    public override void Start(MatchSetup setup) => On<FightEnded>(e => EndHoldsOf(e.Fight));

    /// <summary>
    /// Drops everything kept about a ship (<c>ship_dtor</c>: <c>forget_lent</c>, <c>end_hold</c>,
    /// <c>retreat_forget_ship</c>); a removed ship's components go by themselves.
    /// </summary>
    public void Forget(EntityId ship)
    {
        Store.Detach(ship, LentShip.Name);
        Store.Detach(ship, DefenceHold.Name);
        Store.Detach(ship, PickupWait.Name);
    }

    // ── lent ships ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Remembers the route a ship served when it is lent to a fight; a ship lent already keeps the route it was first taken
    /// from (<c>if (lent_index(ship) &lt; 0) …</c>).
    /// </summary>
    public void Lend(EntityId ship, EntityId route)
    {
        if (IsLent(ship)) return;
        if (Store.Ensure<LentShip>(ship, LentShip.Name) is { } lent) lent.Route = route;
    }

    /// <summary>
    /// Whether the ship is lent to a fight.
    /// </summary>
    public bool IsLent(EntityId ship) => Store.Get<LentShip>(ship, LentShip.Name) is not null;

    /// <summary>
    /// Takes the ship's lending out of the book (<c>give_back</c>'s first step): the route it served, or none when it was not
    /// lent.
    /// </summary>
    public EntityId TakeLent(EntityId ship)
    {
        if (Store.Get<LentShip>(ship, LentShip.Name) is not { } lent) return EntityId.None;
        Store.Detach(ship, LentShip.Name);
        return lent.Route;
    }

    /// <summary>
    /// Forgets a lending without giving the ship back (<c>forget_lent</c>: a ship that sinks).
    /// </summary>
    public void ForgetLent(EntityId ship) => Store.Detach(ship, LentShip.Name);

    // ── defence holds ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The ship's wait (<c>hold_of(ship, true)</c>): the existing one, or a new one at <paramref name="landing"/> for
    /// <paramref name="fight"/>, the building still held.
    /// </summary>
    public DefenceHold HoldOf(EntityId ship, EntityId landing, EntityId fight)
    {
        if (Store.Get<DefenceHold>(ship, DefenceHold.Name) is { } hold) return hold;
        hold = Store.Ensure<DefenceHold>(ship, DefenceHold.Name) ?? new DefenceHold();   // no such ship: a hold nobody keeps
        hold.Landing = landing;
        hold.Fight = fight;
        return hold;
    }

    /// <summary>
    /// The harbour the ship waits at for a defence (<c>hold_of(ship, false)->landing</c>), or none without a wait.
    /// </summary>
    public EntityId HoldLanding(EntityId ship) => Store.Get<DefenceHold>(ship, DefenceHold.Name)?.Landing ?? EntityId.None;

    /// <summary>
    /// Ends the ship's wait (<c>end_hold</c>).
    /// </summary>
    public void EndHold(EntityId ship) => Store.Detach(ship, DefenceHold.Name);

    // the waits of a fight that ended, in the order of their ships' ids (the store's order)
    void EndHoldsOf(EntityId fight)
    {
        foreach (var c in Store.All(DefenceHold.Name).ToArray())
            if (((DefenceHold)c.State).Fight == fight) Store.Detach(c.Holder, DefenceHold.Name);
    }

    // ── pickup waits ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The tick the ship's pickup began waiting (<c>pickup(m)</c>): a ship seen waiting for the first time begins now.
    /// </summary>
    public int WaitStart(EntityId ship)
    {
        if (Store.Get<PickupWait>(ship, PickupWait.Name) is { } wait) return wait.Since;
        if (Store.Ensure<PickupWait>(ship, PickupWait.Name) is { } begun) begun.Since = World.Tick;
        return World.Tick;
    }

    /// <summary>
    /// Ends the ship's pickup wait (<c>forget_pickup</c>).
    /// </summary>
    public void EndWait(EntityId ship) => Store.Detach(ship, PickupWait.Name);
}
