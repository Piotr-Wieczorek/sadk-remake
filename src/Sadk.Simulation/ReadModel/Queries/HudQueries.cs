using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.ReadModel.Queries;

// The questions of the HUD's standing figures (docs/remake/sim-boundary.md §4.4, "The interface's reads"): what a bar shows all
// the time is watched, so it is answered once per publication by the thread that holds the world and never read per frame.

/// <summary>
/// A player's stock of a good and its trend, the figures of a goods bar entry
/// (<c>GameQuery_GetPlayerGoodStockAndPending</c> S 00533c40, <see cref="IPlayerStockView.StockAndPending"/>); the default
/// (0, 0) without the view.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record PlayerGoodBalance(int Player, RegistryEntry Good) : IWorldQuery<GoodBalance>
{
    public GoodBalance Answer(IWorldView live) => live.View<IPlayerStockView>()?.StockAndPending(Player, Good) ?? default;
}
