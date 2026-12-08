using Core.Game.Military;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The operations on a ship as mods write them (the SDK guide's "Friendly forms"): each calls the navy's operation of the
/// same name and adds nothing.
/// </summary>
public sealed partial class Ship
{
    /// <summary>
    /// The navy the ship belongs to; null for a ship no navy made.
    /// </summary>
    internal NavySystem? Navy { get; set; }

    NavySystem OwnNavy => Navy ?? throw new InvalidOperationException($"the ship {Id} belongs to no navy");

    /// <summary>
    /// <see cref="NavySystem.TakeOffRoute"/>: off its sea route, its service ended.
    /// </summary>
    [ModApi]
    public void TakeOffRoute() => OwnNavy.TakeOffRoute(this);

    /// <summary>
    /// <see cref="NavySystem.SailToHarbour"/>: to a docking position of the harbour.
    /// </summary>
    [ModApi]
    public bool SailTo(Harbour harbour) => OwnNavy.SailToHarbour(this, harbour);

    /// <summary>
    /// <see cref="NavySystem.MoveToTile"/>: to the cell, which becomes its anchorage.
    /// </summary>
    [ModApi]
    public void MoveTo(MapPos cell) => OwnNavy.MoveToTile(this, cell);

    /// <summary>
    /// <see cref="NavySystem.ReturnToOwnHarbour"/>: linked to the nearest own route with room and sent to its harbour.
    /// </summary>
    [ModApi]
    public void ReturnToOwnHarbour() => OwnNavy.ReturnToOwnHarbour(this);

    /// <summary>
    /// <see cref="NavySystem.SailToOppositeRouteEnd"/>: to the other end of its route.
    /// </summary>
    [ModApi]
    public void SailToOppositeRouteEnd() => OwnNavy.SailToOppositeRouteEnd(this);

    /// <summary>
    /// <see cref="NavySystem.StartMission"/>: a military mission on the route, for the fight when one is given.
    /// </summary>
    [ModApi]
    public void StartMission(ShipRoute route, Fight? fight) => OwnNavy.StartMission(this, route, fight);

    /// <summary>
    /// <see cref="NavySystem.FinishMilitary"/>: its mission ended, its fight, soldiers and route let go.
    /// </summary>
    [ModApi]
    public void FinishMission() => OwnNavy.FinishMilitary(this);

    /// <summary>
    /// <see cref="NavySystem.BoardMilitarySoldiers"/>: the mission's soldiers at its harbour board; true when all are aboard.
    /// </summary>
    [ModApi]
    public bool BoardMissionSoldiers(bool returning) => OwnNavy.BoardMilitarySoldiers(this, returning);

    /// <summary>
    /// <see cref="NavySystem.AllMilitarySoldiersLeftFight"/>: every soldier of its mission has left its fight.
    /// </summary>
    [ModApi]
    public bool AllMissionSoldiersLeftFight() => OwnNavy.AllMilitarySoldiersLeftFight(this);
}
