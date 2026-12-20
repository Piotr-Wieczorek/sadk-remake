using Core.Game.Logic;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The per-building rates of the code (village-buildings.md §4, §6 "Hard-coded constants"); their values are the game
/// configuration's (<see cref="Sadk.Engine.Content.GameConfigDef.Buildings"/>).
/// </summary>
public static class BuildingTimings
{
    /// <summary>
    /// <c>Building::UpdateWorkerRequest</c> S 0055ccd0 (step 4 of <c>Building::Update</c>): the ticker always ticks; a worker
    /// order is due when it fired, <c>workerCount != workerLimit</c> and the building has no open settler order at all.
    /// </summary>
    public static bool WorkerRequestDue(Ticker workerTicker, int workerCount, int workerLimit, bool hasOpenOrders) =>
        workerTicker.Tick() && workerCount != workerLimit && !hasOpenOrders;

    /// <summary>
    /// The stock-keeping phase of a finished storage building or barracks (S 00563f40): <c>(tick + unique id) mod 30 == 0</c>,
    /// the sum in 64 bits (the period <see cref="Sadk.Engine.Content.BuildingTimingsSection.StockKeepingPeriod"/>).
    /// </summary>
    public static bool IsStockKeepingTick(int tick, ulong buildingId, int period) => unchecked((ulong)(long)tick + buildingId) % (ulong)period == 0;
}
