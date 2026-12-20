using Sadk.Engine.Registry;

namespace Core.Game.Statistics;

/// <remarks>
/// <para>
/// The counters other subsystems feed (players-victory.md §3.11): the village's produced goods (production delivery, the
/// soldier training and promotion, the worker's released settlers; the package put-down and the good-exchange sacrifice
/// later) and the military's kills.
/// </para>
/// </remarks>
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

    /// <summary>
    /// <c>Statistics::AddGoodAmount</c> S 00537230: when the good is the soldier upgrade good of the player's tribe
    /// (<c>Player+0x48 → TribeProperty+0xb8</c>) the coin counter counts one, then the player's record adds the amount to the
    /// good's history (<see cref="PlayerStatistics.AddGoodAmount"/>). [deviation: crash] S 00537230: a player index outside the
    /// table changes nothing (the original indexes unchecked).
    /// [decision: closed — the body of AddGoodAmount, which is open]
    /// </summary>
    void GoodAmountAdded(int player, RegistryEntry good, int amount)
    {
        if (!PlayerTable.IsSlot(player)) return;
        var stats = players[player];
        if (World.System<PlayerTable>()[player].TribeDef?.SoldierUpgradeGood?.Entry is { } coin && ReferenceEquals(coin, good)) stats.CoinCount++;
        stats.AddGoodAmount(good, amount);
    }

    /// <summary>
    /// The kill of <c>Livepoints::TakeDamage</c> S 00659260: the credited player's kill count +1 (sampled into series 7 at the
    /// period's end).
    /// [decision: closed — the body of AddKill, which is open]
    /// </summary>
    void KillAdded(int player)
    {
        if (PlayerTable.IsSlot(player)) players[player].KillCount++;
    }
}
