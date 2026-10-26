namespace Core.Game.Navy;

// A player's fleet changes hands (navy.md §3.2, "Ownership transfer"). Read 2026-10-16: TransferShipsOfPlayer S 005b44e0 and its one
// caller, NLogic::System::TransferPlayerAssets S 00529040 (the script's pl_changePlayer, Lua binding S 005ad4e0), which hands over
// the buildings, removes the old owner's settlers, re-places flags and streets for the new owner and, last, the ships.
public sealed partial class NavySystem
{
    /// <summary>
    /// <c>NNavy::System::TransferShipsOfPlayer(from, to)</c> S 005b44e0, the last step of <c>TransferPlayerAssets</c> S 00529040: every
    /// ship of <paramref name="from"/> in vector order is erased (<see cref="EraseShip"/>, the loop going on at the erase position); an
    /// unfinished one is simply gone, a finished one is re-created for <paramref name="to"/> on its cell (<see cref="CreateShip"/>: a
    /// new id and name number, no cargo, state 0, appended at the end, where the loop meets it again and skips it). Route, cargo,
    /// expedition and mission are not carried over. The temporary <c>NLogic::Stock</c> the original makes and resets has no effect.
    /// <para>
    /// With <paramref name="from"/> equal to <paramref name="to"/> the original never ends (each re-created ship is met again as a
    /// ship of <paramref name="from"/>); the remake does nothing then.
    /// </para>
    /// </summary>
    public void TransferShipsOfPlayer(int from, int to)
    {
        if (from == to) return;
        for (int i = 0; i < ships.Count;)
        {
            var s = ships[i];
            if (s.Owner != from)
            {
                i++;
                continue;
            }
            // unfinished: Construction +0x48 or +0x4c above 0
            bool unfinished = s.RemainingMain > 0f || s.RemainingFrame > 0f;
            var cell = s.Movement.Cell;
            EraseShip(s.Id);
            if (!unfinished) CreateShip(to, cell);
        }
    }
}
