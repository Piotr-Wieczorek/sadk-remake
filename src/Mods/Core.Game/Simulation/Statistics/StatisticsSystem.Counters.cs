using Sadk.Engine.Registry;

namespace Core.Game;

// The counters other subsystems feed (players-victory.md §3.11): the village's produced goods and the military's kills. The
// signatures are fixed here so the military and the statistics can be built side by side; the statistics build fills the
// per-player series behind them.
public sealed partial class StatisticsSystem
{
    /// <summary>
    /// A player produced <paramref name="amount"/> of a good (<c>NLogic::Statistics::AddGoodAmount</c>): the coin counter
    /// counts one per call when the good is the tribe's soldier upgrade good, then the good's current history entry grows
    /// by the amount (players-victory.md §3.11).
    /// </summary>
    /// <param name="player">the player's slot</param>
    /// <param name="good">the good's registry entry</param>
    /// <param name="amount">the units produced</param>
    public void AddGoodAmount(int player, RegistryEntry good, int amount) => GoodAmountAdded(player, good, amount);

    /// <summary>
    /// A player's soldier killed an enemy (<c>NLogic::Statistics::AddKill</c>): one per credited hit (military.md, the kill
    /// test).
    /// </summary>
    /// <param name="player">the player's slot</param>
    public void AddKill(int player) => KillAdded(player);

    partial void GoodAmountAdded(int player, RegistryEntry good, int amount);

    partial void KillAdded(int player);
}
