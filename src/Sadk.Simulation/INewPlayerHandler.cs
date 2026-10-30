using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The systems that act on each active player of a new game, in slot order, after all players exist
/// (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 step 7): first <see cref="ActivateComputer"/> for a computer, then
/// <see cref="PlaceStart"/>; the fog-of-war reveal follows. Every system that implements it is called in tick order. The
/// village system places the start building there through its normal placement path (no placement check, completed at
/// once, the depot filled with <see cref="PlayerStart.InitialGoods"/> and <see cref="PlayerStart.Bonus"/>, the player's stocks
/// recounted).
/// </summary>
[ModApi]
public interface INewPlayerHandler
{
    /// <summary>
    /// <c>NAI::System::ActivatePlayer(player, start, level)</c>: the computer player of a computer slot starts, at level
    /// 1..3 (the setup's 0, 1, 2; another stored value is 1).
    /// </summary>
    void ActivateComputer(Player player, MapPos start, int level) { }

    /// <summary>
    /// The start building at the start position, with the initial stock (<c>NVillage::System::PlaceBuilding</c>,
    /// <c>Depot::AddInitialStock</c>, <c>Player::RecountStocks</c>).
    /// </summary>
    void PlaceStart(PlayerStart start) { }
}
