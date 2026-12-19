using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// The sea link's test mod (SeaLinkTests), as a mod of owner "test" brings it: a layer over every step of military.seaLink that
// counts each step asked and answers a step itself when the test says so, through a system of the world (pieces keep no match
// state).

/// <summary>
/// What the probe layer (<see cref="ProbeSeaLink"/>) saw and what it answers: per step the times it was asked, and the answers a
/// test set (by step name; a step without one asks the link below).
/// </summary>
[SimSystem("test.seaLinkProbe")]
public sealed class SeaLinkProbe : SimSystem
{
    public Dictionary<string, int> Asked { get; } = new();

    public Dictionary<string, object?> Answers { get; } = new();

    /// <summary>
    /// Counts the step and gives the test's answer when it set one.
    /// </summary>
    public bool Answer<T>(string step, out T answer)
    {
        Asked[step] = Asked.GetValueOrDefault(step) + 1;
        if (Answers.TryGetValue(step, out var a))
        {
            answer = (T)a!;
            return true;
        }
        answer = default!;
        return false;
    }
}

/// <summary>
/// A mod's sea link over core.game's that changes nothing unless its world's <see cref="SeaLinkProbe"/> holds an answer.
/// </summary>
[SlotImplementation(MilitaryNames.SeaLink)]
public sealed class ProbeSeaLink(ISeaLink below) : SeaLink(below)
{
    static SeaLinkProbe? Probe(in SeaLinkContext c) => c.Military.World.TryGetSystem<SeaLinkProbe>(out var p) ? p : null;

    public override bool CountsAsReady(in SeaLinkContext c, Ship ship) =>
        Probe(c) is { } p && p.Answer(nameof(CountsAsReady), out bool a) ? a : base.CountsAsReady(c, ship);

    public override Harbour? NearestLanding(in SeaLinkContext c, Building target, int player) =>
        Probe(c) is { } p && p.Answer(nameof(NearestLanding), out Harbour? a) ? a : base.NearestLanding(c, target, player);

    public override Harbour? FindLanding(in SeaLinkContext c, Building target, int player) =>
        Probe(c) is { } p && p.Answer(nameof(FindLanding), out Harbour? a) ? a : base.FindLanding(c, target, player);

    public override int LandingFailure(in SeaLinkContext c, Building target, int player) =>
        Probe(c) is { } p && p.Answer(nameof(LandingFailure), out int a) ? a : base.LandingFailure(c, target, player);

    public override bool IsInReach(in SeaLinkContext c, Building target, int player) =>
        Probe(c) is { } p && p.Answer(nameof(IsInReach), out bool a) ? a : base.IsInReach(c, target, player);

    public override SeaLinkPair? FindSeaLink(in SeaLinkContext c, Building building, Building target) =>
        Probe(c) is { } p && p.Answer(nameof(FindSeaLink), out SeaLinkPair? a) ? a : base.FindSeaLink(c, building, target);

    public override float Reach(in SeaLinkContext c, Building building, Building target) =>
        Probe(c) is { } p && p.Answer(nameof(Reach), out float a) ? a : base.Reach(c, building, target);

    public override bool IsReachableBySea(in SeaLinkContext c, Building target, Building building) =>
        Probe(c) is { } p && p.Answer(nameof(IsReachableBySea), out bool a) ? a : base.IsReachableBySea(c, target, building);

    public override bool GoesBySea(in SeaLinkContext c, Building building, Building target) =>
        Probe(c) is { } p && p.Answer(nameof(GoesBySea), out bool a) ? a : base.GoesBySea(c, building, target);

    public override bool DefendsBySea(in SeaLinkContext c, Building building, Building target) =>
        Probe(c) is { } p && p.Answer(nameof(DefendsBySea), out bool a) ? a : base.DefendsBySea(c, building, target);

    public override Ship? ShipFor(in SeaLinkContext c, SeaLinkPair link, int player) =>
        Probe(c) is { } p && p.Answer(nameof(ShipFor), out Ship? a) ? a : base.ShipFor(c, link, player);

    public override Ship? PrepareShip(in SeaLinkContext c, Building building, Building target, SeaLinkPair? link) =>
        Probe(c) is { } p && p.Answer(nameof(PrepareShip), out Ship? a) ? a : base.PrepareShip(c, building, target, link);

    public override int SeaDistanceToEnemy(in SeaLinkContext c, MapPos cell, int player, bool useIgnoreFlags, int best) =>
        Probe(c) is { } p && p.Answer(nameof(SeaDistanceToEnemy), out int a) ? a : base.SeaDistanceToEnemy(c, cell, player, useIgnoreFlags, best);
}

/// <summary>
/// A mod's <c>military.attackReach</c>: half the reach by sea, the overland reach unchanged.
/// </summary>
[SlotImplementation]
public sealed class HalfReachBySea(IAttackReachRule below) : AttackReachLayer(below)
{
    public override float Falloff(in AttackReachQuery query) => query.BySea ? base.Falloff(query) / 2 : base.Falloff(query);
}

/// <summary>
/// How <see cref="DefendersBySea"/> takes the ship of a defence pair (navalcombatfix's <c>route_ship</c>, combat.cpp).
/// </summary>
public enum DefenceShip
{
    /// <summary>The player's ship on the route already carries this fight.</summary>
    OnRoute,

    /// <summary>An idle ship of the player at the home harbour's exit, linked to the route and the fight.</summary>
    Idle,

    /// <summary>The route's own ship (its sea street), taken from its service and linked to the fight.</summary>
    RouteShip,

    /// <summary>The ship of another sea street of the player, taken off it and put on this route (<c>borrowStreetShips</c>).</summary>
    StreetShip,
}

/// <summary>
/// A defence pair of <see cref="DefendersBySea"/>: the core pair with the ship found for it and how to take it.
/// </summary>
public sealed record DefencePair(Harbour Home, Harbour Landing, HarbourExit Exit, ShipRoute Route, int Distance, Ship Ship, DefenceShip Kind)
    : SeaLinkPair(Home, Landing, Exit, Route, Distance);

/// <summary>
/// A mod's defence by sea, written as navalcombatfix writes it (combat.cpp: <c>own_sea_link</c>, <c>route_ship</c>,
/// <c>dispatch_defenders</c>, <c>send_by_sea</c>): a defender's building on another landmass than the target sends its soldiers
/// through the dispatch's sea slot, over the best pair of its owner's harbours (a landing on the target's landmass, a home on its
/// own, a ship for the route between them), each building its own pair; a building on the target's landmass goes overland as the
/// original sends it. The attackers stay the original's.
/// </summary>
[SlotImplementation(MilitaryNames.SeaLink)]
public sealed class DefendersBySea(ISeaLink below) : SeaLink(below)
{
    // the attack range of the reach (falloff S 00574fe0: 0 from 24)
    const int Range = 24;

    static int Continent(in SeaLinkContext c, MapPos cell)
    {
        var map = c.Military.World.System<Core.Game.Map.MapSystem>();
        return map.InMap(cell) ? map.ContinentAt(cell) : -1;
    }

    // a ship in its route's service (states 0..3), no mission, no expedition
    static bool Serves(Ship s) => s.State <= ShipStates.Unloading && !s.MilitaryActive && !s.ExpeditionActive;

    public override bool DefendsBySea(in SeaLinkContext c, Building building, Building target) =>
        building.Owner == target.Owner && Continent(c, building.Cell) != Continent(c, target.Cell) || base.DefendsBySea(c, building, target);

    public override SeaLinkPair? FindSeaLink(in SeaLinkContext c, Building building, Building target)
    {
        if (building.Owner != target.Owner || c.Navy is not { } navy) return base.FindSeaLink(c, building, target);
        int player = building.Owner, here = Continent(c, building.Cell), there = Continent(c, target.Cell);
        if (here == there) return null;
        DefencePair? best = null;
        foreach (var landing in navy.Harbours)
        {
            if (landing.Owner != player || Continent(c, landing.Cell) != there) continue;
            foreach (var home in navy.Harbours)
            {
                if (home.Owner != player || Continent(c, home.Cell) != here) continue;
                int d = HexGrid.Distance(landing.Cell, target.Cell) + HexGrid.Distance(home.Cell, building.Cell);
                if (d >= Range || best is not null && d >= best.Distance) continue;
                if (navy.FindExitConnectedTo(home, landing) is not { } exit || navy.RouteById(exit.Route) is not { } route) continue;
                if (ShipFor(c, navy, exit, route, player) is not { } found) continue;
                best = new DefencePair(home, landing, exit, route, d, found.Ship, found.Kind);
            }
        }
        return best;
    }

    // route_ship: the player's ship on the route (serving it, or carrying this fight), else an idle one at the exit, else the
    // nearest ship of another of the player's sea streets
    static (Ship Ship, DefenceShip Kind)? ShipFor(in SeaLinkContext c, NavySystem navy, HarbourExit exit, ShipRoute route, int player)
    {
        if (navy.HasPlayerShip(route, player))
        {
            if (navy.PlayerShipOn(route, player) is not { } own) return null;
            if (Serves(own)) return (own, DefenceShip.RouteShip);
            return c.Dispatching is { } f && own.MilitaryActive && own.MilitaryFight == f.Id ? (own, DefenceShip.OnRoute) : null;
        }
        if (navy.FindNearestIdleShipAtHarbourExit(player, exit) is { } idle) return (idle, DefenceShip.Idle);
        Ship? street = null;
        foreach (var s in navy.Ships)
            if (s.Owner == player && Serves(s) && s.Movement.Route.IsValid
                && (street is null || HexGrid.Distance(s.Movement.Cell, exit.Cell) < HexGrid.Distance(street.Movement.Cell, exit.Cell)))
                street = s;
        return street is null ? null : (street, DefenceShip.StreetShip);
    }

    public override Ship? PrepareShip(in SeaLinkContext c, Building building, Building target, SeaLinkPair? link)
    {
        if (link is not DefencePair p || c.Dispatching is not { } fight || c.Navy is not { } navy) return base.PrepareShip(c, building, target, link);
        var ship = p.Ship;
        switch (p.Kind)
        {
            case DefenceShip.Idle:
                ship.StartMission(p.Route, fight);
                break;
            case DefenceShip.RouteShip:
                // take_route_ship: stays on its route, its passengers released, the fight linked, state 0, to the soldiers' side
                ship.UnassignPendingPassengers();
                navy.LinkMilitaryFight(fight, ship);
                new FerryContext(navy, ship).Enter(ShipStates.SearchShipRoute);
                ship.SailTo(p.Home);
                break;
            case DefenceShip.StreetShip:
                // take_street_ship: off its own street, onto this route with the fight, to the soldiers' side
                ship.TakeOffRoute();
                ship.LeaveService();
                ship.StartMission(p.Route, fight);
                ship.SailTo(p.Home);
                break;
        }
        return ship;
    }
}

/// <summary>
/// The mission half of a mod's defence by sea (<see cref="DefendersBySea"/>): both ends of a defender's route are its own, so
/// the mission of a ship of the fight's defender boards at the end away from the target's landmass and lands at the end on it.
/// A ship of the attacker keeps the base game's ends.
/// </summary>
[SlotImplementation(NavyNames.MilitaryMission)]
public sealed class DefenceMission(IMilitaryMission below) : MilitaryMission(below)
{
    // the end of the defender's route on the fight target's landmass (on == true) or the other one; null for an attacker's ship
    static Harbour? DefenceEnd(in MissionContext c, bool on)
    {
        if (c.Route is not { } route || c.Fight is not { } fight || c.Ship.Owner != fight.DefenderPlayer) return null;
        var map = c.Navy.World.System<Core.Game.Map.MapSystem>();
        if (c.Navy.World.System<VillageSystem>().ById(fight.Target) is not { } target) return null;
        foreach (var end in new[] { route.HarbourA, route.HarbourB })
            if (c.Navy.HarbourById(end) is { } h && map.ContinentAt(h.Cell) == map.ContinentAt(target.Cell) == on)
                return h;
        return null;
    }

    protected override Harbour? LoadingEnd(in MissionContext c) => DefenceEnd(c, false) ?? base.LoadingEnd(c);

    protected override Harbour? LandingEnd(in MissionContext c) => DefenceEnd(c, true) ?? base.LandingEnd(c);
}
