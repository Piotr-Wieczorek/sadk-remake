using Sadk.Engine.Simulation;

namespace NavalCombatFix.Combat;

/// <summary>
/// A defenders' ship waiting at its landing for the defence to be decided (<c>combat.cpp</c> <c>DefenceHold</c>,
/// <see cref="NavalMission"/>): the landing it waits at and since when the attacked building is no longer its player's.
/// </summary>
public sealed class DefenceHold
{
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
/// What the combat half of navalcombatfix remembers about ships between ticks (<c>combat.cpp</c> <c>g_lent</c> and
/// <c>g_holds</c>, <c>retreat.cpp</c> <c>g_pickups</c>): the route ships lent to a fight with the sea street each served, the
/// defenders' ships waiting at their landing, and the start of each pickup's wait. The original mod kept these in memory, not
/// in the game's save ("after loading a game the wait starts again"); here they are <see cref="SavedAttribute"/> members, so a
/// save made mid-pickup or mid-defence loads and runs on as the uninterrupted match does, and they are in the lockstep checksum.
/// Pieces keep no match state; they read and write this system.
/// <para>
/// A ship's entries go when it is removed on any path (<see cref="EntityRemoved"/>, the original mod's hook on
/// <c>NNavy::Ship::dtor</c> S 005baf20 <c>ship_dtor</c>); a defence's wait goes when its fight ends (<see cref="FightEnded"/>,
/// where <c>hold_for_defence</c> found no fight). The original's tables held 64 entries each; these have no limit.
/// </para>
/// </summary>
[SimSystem("navalcombatfix.combat", After = "core.game.navy")]
public sealed class CombatBook : SimSystem
{
    /// <summary>
    /// The route ships lent to a fight (<c>take_route_ship</c>, <c>take_street_ship</c>): ship → the sea street's route it served,
    /// which <see cref="NavalFerry"/> gives it back to when its mission is over (<c>give_back</c>).
    /// </summary>
    [Saved] public Dictionary<EntityId, EntityId> LentShips { get; set; } = new();

    /// <summary>
    /// The defenders' ships waiting at their landing (<c>hold_for_defence</c>): ship → its wait.
    /// </summary>
    [Saved] public Dictionary<EntityId, DefenceHold> Holds { get; set; } = new();

    /// <summary>
    /// The pickups waiting at their harbour (<c>retreat.cpp</c> <c>Pickup</c>): ship → the tick its wait began.
    /// </summary>
    [Saved] public Dictionary<EntityId, int> WaitSince { get; set; } = new();

    /// <inheritdoc/>
    public override void Start(MatchSetup setup)
    {
        On<EntityRemoved>(e =>
        {
            if (e.Kind == EntityKind.Ship) Forget(e.Id);
        });
        On<FightEnded>(e => EndHoldsOf(e.Fight));
    }

    /// <summary>
    /// Drops everything kept about a ship that is gone (<c>ship_dtor</c>: <c>forget_lent</c>, <c>end_hold</c>,
    /// <c>retreat_forget_ship</c>).
    /// </summary>
    public void Forget(EntityId ship)
    {
        LentShips.Remove(ship);
        Holds.Remove(ship);
        WaitSince.Remove(ship);
    }

    // ── lent ships ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Remembers the route a ship served when it is lent to a fight; a ship lent already keeps the route it was first taken
    /// from (<c>if (lent_index(ship) &lt; 0) …</c>).
    /// </summary>
    public void Lend(EntityId ship, EntityId route) => LentShips.TryAdd(ship, route);

    /// <summary>
    /// Whether the ship is lent to a fight.
    /// </summary>
    public bool IsLent(EntityId ship) => LentShips.ContainsKey(ship);

    /// <summary>
    /// Takes the ship's lending out of the book (<c>give_back</c>'s first step): the route it served, or none when it was not
    /// lent.
    /// </summary>
    public EntityId TakeLent(EntityId ship) => LentShips.Remove(ship, out var route) ? route : EntityId.None;

    /// <summary>
    /// Forgets a lending without giving the ship back (<c>forget_lent</c>: a ship that sinks).
    /// </summary>
    public void ForgetLent(EntityId ship) => LentShips.Remove(ship);

    // ── defence holds ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The ship's wait (<c>hold_of(ship, true)</c>): the existing one, or a new one at <paramref name="landing"/> for
    /// <paramref name="fight"/>, the building still held.
    /// </summary>
    public DefenceHold HoldOf(EntityId ship, EntityId landing, EntityId fight)
    {
        if (!Holds.TryGetValue(ship, out var hold))
            Holds[ship] = hold = new DefenceHold { Landing = landing, Fight = fight };
        return hold;
    }

    /// <summary>
    /// The harbour the ship waits at for a defence (<c>hold_of(ship, false)->landing</c>), or none without a wait.
    /// </summary>
    public EntityId HoldLanding(EntityId ship) => Holds.TryGetValue(ship, out var hold) ? hold.Landing : EntityId.None;

    /// <summary>
    /// Ends the ship's wait (<c>end_hold</c>).
    /// </summary>
    public void EndHold(EntityId ship) => Holds.Remove(ship);

    // the waits of a fight that ended, in the order of their ships' ids (no dictionary order in a decision)
    void EndHoldsOf(EntityId fight)
    {
        foreach (var ship in Holds.Where(h => h.Value.Fight == fight).Select(h => h.Key).Order().ToArray()) Holds.Remove(ship);
    }

    // ── pickup waits ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The tick the ship's pickup began waiting (<c>pickup(m)</c>): a ship seen waiting for the first time begins now.
    /// </summary>
    public int WaitStart(EntityId ship)
    {
        if (!WaitSince.TryGetValue(ship, out int since)) WaitSince[ship] = since = World.Tick;
        return since;
    }

    /// <summary>
    /// Ends the ship's pickup wait (<c>forget_pickup</c>).
    /// </summary>
    public void EndWait(EntityId ship) => WaitSince.Remove(ship);
}
