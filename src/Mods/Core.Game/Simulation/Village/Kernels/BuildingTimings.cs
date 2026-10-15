using Core.Game.Logic;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The per-building rates that are constants of the code (village-buildings.md §4, §6 "Hard-coded constants").
/// </summary>
public static class BuildingTimings
{
    /// <summary>
    /// The period of the building's worker ticker (S 0055d980, S 0055c8b0, S 0055d4e0); it fires on every 101st update
    /// of the finished branch.
    /// </summary>
    public static int WorkerTickerPeriod => 100;

    /// <summary>
    /// The spawn cooldown in ticks after a settler leaves a building (<c>ConsumeSettlerGood</c> S 00564360).
    /// </summary>
    public static int SpawnCooldown => 10;

    /// <summary>
    /// The stock-keeping period of storage buildings and barracks (S 00563f40).
    /// </summary>
    public static int StockKeepingPeriod => 30;

    /// <summary>
    /// A new worker ticker (<see cref="WorkerTickerPeriod"/>, counter 0).
    /// </summary>
    public static Ticker NewWorkerTicker() => new(WorkerTickerPeriod);

    /// <summary>
    /// <c>Building::UpdateWorkerRequest</c> S 0055ccd0 (step 4 of <c>Building::Update</c>): the ticker always ticks; a worker
    /// order is due when it fired, <c>workerCount != workerLimit</c> and the building has no open settler order at all.
    /// </summary>
    public static bool WorkerRequestDue(Ticker workerTicker, int workerCount, int workerLimit, bool hasOpenOrders) =>
        workerTicker.Tick() && workerCount != workerLimit && !hasOpenOrders;

    /// <summary>
    /// The stock-keeping phase of a finished storage building or barracks (S 00563f40): <c>(tick + unique id) mod 30 == 0</c>,
    /// the sum in 64 bits.
    /// </summary>
    public static bool IsStockKeepingTick(int tick, ulong buildingId) => unchecked((ulong)(long)tick + buildingId) % (ulong)StockKeepingPeriod == 0;
}
