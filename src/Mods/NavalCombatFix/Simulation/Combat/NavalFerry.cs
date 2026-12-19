using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace NavalCombatFix.Combat;

/// <summary>
/// <c>navy.ferry</c> with what navalcombatfix does around a ship's update (<c>combat.cpp</c> <c>ship_update</c> over
/// <c>NNavy::Ship::Update</c> S 005bb500): before it, a defenders' ship sinks when the defence is lost with its harbour
/// (<see cref="SinkAfterLostDefence"/>); after it, a route ship lent to a fight goes back to the sea street it served once its
/// mission is over (<see cref="GiveBack"/>), and a ship left without a route mid-voyage goes home (<see cref="ReturnStranded"/>).
/// </summary>
[SlotImplementation(NavyNames.Ferry)]
public sealed class NavalFerry(IShipFerry below) : ShipFerry(below)
{
    /// <summary><c>ShipLostOnDefeat</c>: a defence by sea lost with its harbour sinks the defenders' ship.</summary>
    [MatchSetting(NavalSettings.ShipLostOnDefeat)] public bool ShipLostOnDefeat { get; set; }

    /// <inheritdoc/>
    public override void Update(in FerryContext c)
    {
        var book = c.Navy.World.System<CombatBook>();
        SinkAfterLostDefence(c, book);
        base.Update(c);
        if (!c.Ship.MilitaryActive && book.IsLent(c.Ship.Id)) GiveBack(c, book);
        ReturnStranded(c);
    }

    /// <summary>
    /// <c>ShipLostOnDefeat</c> for defenders (<c>combat.cpp</c> <c>sink_after_lost_defence</c>, maintainer's rule): a ship whose
    /// active mission carries a fight of which its player is the defender sinks when the harbour it lies at or sails to (its
    /// target harbour, or once losing the harbour has cleared that, the landing it waits at, <see cref="CombatBook.HoldLanding"/>)
    /// is no longer its player's while the attacked building is no longer its player's either. At a harbour still its player's it
    /// is safe. Checked before the ship's update: a harbour whose territory changes hands is unlinked from its ships' routes
    /// (S 005b5370), and the update would then end their missions for want of a route. Message
    /// <c>!navalcombatfix_defence_lost_sunk</c>.
    /// </summary>
    public bool SinkAfterLostDefence(in FerryContext c, CombatBook book)
    {
        var s = c.Ship;
        var navy = c.Navy;
        if (!ShipLostOnDefeat || !s.MilitaryActive || !s.MilitaryFight.IsValid || s.State >= ShipStates.Sinking) return false;
        if (navy.MissionFight(s) is not { } fight || fight.DefenderPlayer != s.Owner) return false;
        var at = navy.HarbourById(s.Movement.TargetHarbour) ?? navy.HarbourById(book.HoldLanding(s.Id));
        if (at is null || at.Owner == s.Owner) return false;
        if (navy.World.System<VillageSystem>().ById(fight.Target) is { } target && target.Owner == s.Owner) return false;
        book.ForgetLent(s.Id);   // it sinks once it lies still: not back on its route
        book.EndHold(s.Id);
        navy.ScheduleSinkingNoDelay(s);
        navy.Expeditions.ExpeditionMessage(s, "!navalcombatfix_defence_lost_sunk");
        return true;
    }

    /// <summary>
    /// A lent ship whose mission is over goes back to the sea street it served (<c>combat.cpp</c> <c>give_back</c>). Normally the
    /// ship's update has just sent it home (<c>Ship::ReturnToOwnHarbor</c> S 005bab60: a route of its nearest home harbour, state
    /// 3), not necessarily on that street. While the street still joins two harbours of the player, the ship goes back to it the
    /// same way (<c>NavyLink_LinkMovementRoute</c> S 0053c3d0, sent to the street's nearer end, the A end on ties, state 3: unload,
    /// then wait); not while it sinks, nor when the player has another ship on the street by now (a route takes one ship per
    /// player). Otherwise it is left to the game and to <see cref="ReturnStranded"/>. The lending is forgotten in every case.
    /// <para>
    /// The original mod gave back a ship whose mission ended within that one update; here any lent ship found without a mission
    /// after its update (a mission finished elsewhere, by a deleted fight, included).
    /// </para>
    /// </summary>
    public static void GiveBack(in FerryContext c, CombatBook book)
    {
        var s = c.Ship;
        var navy = c.Navy;
        var routeId = book.TakeLent(s.Id);
        if (s.State >= ShipStates.Sinking || navy.RouteById(routeId) is not { } route) return;
        if (navy.HarbourById(route.HarbourA) is not { } a || navy.HarbourById(route.HarbourB) is not { } b || a.Owner != s.Owner || b.Owner != s.Owner)
            return;
        var now = navy.RouteById(s.Movement.Route);
        if (now != route)
        {
            if (navy.HasPlayerShip(route, s.Owner)) return;
            if (now is not null) navy.SeaRoutes.UnlinkMovementRoute(s, now);
            navy.SeaRoutes.LinkMovementRoute(s, route);
        }
        var cell = s.Movement.Cell;
        s.SailTo(NavalTerms.Distance(cell, a.Cell) <= NavalTerms.Distance(cell, b.Cell) ? a : b);
        c.Enter(ShipStates.Unloading);
    }

    /// <summary>
    /// A ship left in state 0 without a route after stopping mid-voyage goes the game's own way home (<c>combat.cpp</c>
    /// <c>return_stranded</c>, <c>Ship::ReturnToOwnHarbor</c> S 005bab60: the nearest home harbour, a route of it, state 3;
    /// nothing when the player has none left). When a harbour changes hands the ships on its routes lose their missions and stop
    /// where they are, out of every idle-ship search. The test: state 0, no mission, no expedition, lying still, no route, its
    /// movement interrupted.
    /// </summary>
    public static void ReturnStranded(in FerryContext c)
    {
        var s = c.Ship;
        var m = s.Movement;
        if (s.State != ShipStates.SearchShipRoute || s.MilitaryActive || s.ExpeditionActive || !m.LyingStill || m.Route.IsValid || !m.Interrupted)
            return;
        c.Navy.ReturnToOwnHarbour(s);
    }
}
