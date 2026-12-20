using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// The navy's mission and expedition pieces' test mods (NavyPieceTests), as a mod of owner "test" brings them.

/// <summary>
/// What the navy's test pieces were asked in a match, and the answers a test gives them (not saved).
/// </summary>
[SimSystem("test.navyPieceLog", After = "core.game.navy", Before = "core.game.statistics")]
public sealed class NavyPieceLog : SimSystem
{
    public int LoadingEnds, LandingEnds, Arrivals, Positions, Foundings, Placements, Holds;

    /// <summary>
    /// The arrival a test makes the expedition answer; null: the base's.
    /// </summary>
    public ExpeditionArrival? Arrival { get; set; }

    /// <summary>
    /// The building position a test makes the expedition answer; null: the base's.
    /// </summary>
    public MapPos? Position { get; set; }
}

/// <summary>
/// A mod's mission with a state of its own: instead of sailing back at once (state 6) the ship rests in
/// <see cref="Rest"/> until the tick is a multiple of <see cref="RestPeriod"/>, then sails back as the base does; it counts
/// the route ends it is asked for.
/// </summary>
[SlotImplementation(NavyNames.MilitaryMission)]
public sealed class RestingMission(IMilitaryMission below) : MilitaryMission(below)
{
    public static readonly ModState Rest = new("test.mission.rest");
    public const int RestPeriod = 40;

    static NavyPieceLog Log(in MissionContext c) => c.Navy.World.System<NavyPieceLog>();

    protected override Harbour? LoadingEnd(in MissionContext c)
    {
        Log(c).LoadingEnds++;
        return base.LoadingEnd(c);
    }

    protected override Harbour? LandingEnd(in MissionContext c)
    {
        Log(c).LandingEnds++;
        return base.LandingEnd(c);
    }

    protected override bool OnSailBack(in MissionContext c)
    {
        c.Enter(Rest);
        return false;
    }

    protected override bool UpdateState(in MissionContext c, int state)
    {
        if (state != Rest) return base.UpdateState(c, state);
        if (c.Navy.World.Tick % RestPeriod != 0) return false;
        return base.OnSailBack(c);
    }
}

/// <summary>
/// A mod's mission with a state of its own that it never enters, for the load-order test of the mod states
/// (<c>NavyPieceTests.AModsStateLoadsInItUnderEitherLoadOrder</c>): every other state goes to the mission below.
/// </summary>
[SlotImplementation(NavyNames.MilitaryMission)]
public sealed class MarkingMission(IMilitaryMission below) : MilitaryMission(below)
{
    public static readonly ModState Mark = new("test.mission.mark");

    protected override bool UpdateState(in MissionContext c, int state) => state != Mark && base.UpdateState(c, state);
}

/// <summary>
/// A mod's mission that lands the attackers where they boarded: its landing end is the loading end.
/// </summary>
[SlotImplementation(NavyNames.MilitaryMission)]
public sealed class HomeLandingMission(IMilitaryMission below) : MilitaryMission(below)
{
    protected override Harbour? LandingEnd(in MissionContext c) => LoadingEnd(c);
}

/// <summary>
/// A mod's expedition that holds once in a state of its own (<see cref="Hold"/>) on its first tick of waiting for orders,
/// until the tick is a multiple of <see cref="HoldPeriod"/>, and counts (and, when the test says so, answers) its arrival, the
/// building position, the founding and the building's placement.
/// </summary>
[SlotImplementation(NavyNames.Expedition)]
public sealed class HoldingExpedition(IShipExpedition below) : ShipExpedition(below)
{
    public static readonly ModState Hold = new("test.expedition.hold");
    public const int HoldPeriod = 40;

    static NavyPieceLog Log(NavySystem navy) => navy.World.System<NavyPieceLog>();

    protected override ExpeditionArrival ArrivalAt(in ExpeditionContext c, Harbour harbour)
    {
        var log = Log(c.Navy);
        log.Arrivals++;
        var answer = base.ArrivalAt(c, harbour);
        return log.Arrival ?? answer;
    }

    protected override bool OnWaitingForOrders(in ExpeditionContext c)
    {
        var log = Log(c.Navy);
        if (log.Holds > 0) return base.OnWaitingForOrders(c);
        log.Holds++;
        c.Enter(Hold);
        return false;
    }

    protected override bool ReturnsOnOwnRoute(in ExpeditionContext c, int state) => state != Hold && base.ReturnsOnOwnRoute(c, state);

    protected override bool UpdateState(in ExpeditionContext c, int state)
    {
        if (state != Hold) return base.UpdateState(c, state);
        if (c.Navy.World.Tick % HoldPeriod == 0) c.Enter(ExpeditionStates.WaitingForOrders);
        return false;
    }

    public override MapPos FindBuildingPosition(NavySystem navy, Harbour harbour, BuildingDef type, int player)
    {
        var log = Log(navy);
        log.Positions++;
        var position = base.FindBuildingPosition(navy, harbour, type, player);
        return log.Position ?? position;
    }

    protected override bool FoundColony(in ExpeditionContext c, MapPos pos)
    {
        Log(c.Navy).Foundings++;
        return base.FoundColony(c, pos);
    }

    protected override Building? PlaceColonyBuilding(in ExpeditionContext c, MapPos pos, RegistryEntry type)
    {
        Log(c.Navy).Placements++;
        return base.PlaceColonyBuilding(c, pos, type);
    }
}

/// <summary>
/// A mod's sea street over core.game's (Simulation/NavySeaStreetTests): player 2 serves every route, player 3 none, and player
/// 1's sea streets always stay.
/// </summary>
[SlotImplementation(NavyNames.SeaStreet)]
public sealed class ClosedSeaStreets(ISeaStreet below) : SeaStreet(below)
{
    public override bool CanServe(in SeaStreetContext c, ShipRoute route, int player) =>
        player == 2 || player != 3 && base.CanServe(c, route, player);

    public override bool IsValidFor(in SeaStreetContext c, ShipRoute route, int player) => player == 1 || base.IsValidFor(c, route, player);
}

/// <summary>
/// A mod's <c>navy.shipCapacity</c> over core.game's (Simulation/NavySeaStreetTests): half the stock limit in packages, three
/// soldiers of a mission.
/// </summary>
[SlotImplementation]
public sealed class HalfHolds(IShipCapacityRule below) : ShipCapacityLayer(below)
{
    public override int Capacity(in ShipCapacityQuery q) => q.Soldiers ? 3 : base.Capacity(q) / 2;
}

/// <summary>
/// A ferry over the base game's whose ships keep their condition: its step of <c>NavyCondition::Update</c> S 005bdc30 changes
/// nothing and lets every ship's state run (<c>NavyPieceTests</c>).
/// </summary>
[SlotImplementation(NavyNames.Ferry)]
public sealed class SteadyConditionFerry(IShipFerry below) : ShipFerry(below)
{
    protected override bool UpdateCondition(in FerryContext c) => true;
}
