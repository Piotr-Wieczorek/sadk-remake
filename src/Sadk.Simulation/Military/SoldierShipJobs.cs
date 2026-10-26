using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Settlers;

namespace Core.Game.Military;

// A soldier on its way to a ship (an expedition's unit; NSettlers::Soldier::Update S 006594a0, states 0x26 and 0x36; the
// MoveToShip movie, Settler +0x5c: Start S 00776980, Update S 007768e0). Read 2026-10-16.
public sealed partial class MilitarySystem
{
    /// <summary>
    /// State 0x26: walking to the ship's harbour flag, waiting there, aboard (<see cref="States.ShipArrived"/>).
    /// </summary>
    public const int ShipBoarding = 0x26;

    /// <summary>
    /// State 0x36: the same, started from <c>TryCompleteOrderAtCurrentPos</c>; it becomes 0x26 on the next update.
    /// </summary>
    public const int ShipBoardingAlt = 0x36;

    /// <summary>
    /// <c>NMovie::MoveToShip</c>'s step while it street-walks (<c>MoveToStreetPosition</c>).
    /// </summary>
    public const int MoveToShipWalkStep = 0x16;

    /// <summary>
    /// <c>Soldier::TryStartGoToWorkplace</c>'s ship branch: the state written (0x26, or 0x36 from an order taken on the way), then
    /// <c>MoveToShip::Start</c> S 00776980: the soldier's ship link → the ship's harbour → its flag → the flag's cell, a street walk
    /// there (step 0x16). [deviation: crash] S 00776980: the original resolves each link unchecked; a missing one fails the
    /// start here.
    /// </summary>
    bool StartMoveToShip(Soldier s, int state)
    {
        s.State = state;
        if (!World.TryGetSystem<NavySystem>(out var navy) || navy.HarbourFlagOf(s.Ship) is not { } flag) return false;
        s.MoveToShipStep = MoveToShipWalkStep;
        return s.Movement.StartStreetMoveTo(MapGrid.Of(flag.Cell));
    }

    /// <summary>
    /// State 0x26 (S 006594a0): when <c>MoveToShip</c> finishes (S 007768e0: in step 0x16 and the movement no longer busy, so after
    /// the queue at the harbour flag, the voyage and the landing) the soldier goes to its home building (<c>GoToWorkingPlace</c>,
    /// state 4), or home without one.
    /// </summary>
    void UpdateShipBoarding(Soldier s)
    {
        if (s.MoveToShipStep != MoveToShipWalkStep || s.Movement.IsBusy) return;
        if (s.Building.IsValid) s.SetStateAndStartMovie(s.GoToWorkingPlaceMovie, States.ToBuilding);
        else s.StopAndSetState3();
    }
}
