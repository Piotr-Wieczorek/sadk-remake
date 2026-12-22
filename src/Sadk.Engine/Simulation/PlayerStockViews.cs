using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A good's balance of one player (<c>GameQuery_GetPlayerGoodStockAndPending</c> S 00533c40, hud-panels.md §3.2.2): what the
/// goods bar and both statistics lists show.
/// </summary>
/// <param name="Amount">The good in the player's stock and in its mobile stock.</param>
/// <param name="Delta">The trend: the open orders and needs of the good taken off, the running productions of it added.</param>
[ModApi]
public readonly record struct GoodBalance(int Amount, int Delta);

/// <summary>
/// What the presentation reads of a player's goods (the player table's stocks, the village's settler orders and buildings, the
/// transport's needs; hud-panels.md §3.2.2).
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IPlayerStockView
{
    /// <summary>
    /// <c>GameQuery_GetPlayerGoodStockAndPending(player, good)</c> S 00533c40: the good's amount in the player's stocks and its
    /// trend (<see cref="GoodBalance"/>); (0, 0) for a player outside the table.
    /// </summary>
    GoodBalance StockAndPending(int player, RegistryEntry good);
}
