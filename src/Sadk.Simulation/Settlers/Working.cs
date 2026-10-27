using Core.Game.Settlers.Kernels;
using Core.Game.Village;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::Working</c> (<c>Start</c> S 0077eda0, <c>Update</c> S 0077ebf0): the work animation of the gatherers (kind 4, or
/// kind 5 for a farmer whose deposit is not available), then the work result by working mode (sow, harvest, catch); see
/// <see cref="VillageGathererJobs.StartWorking"/> and <see cref="VillageGathererJobs.FinishWorking"/>. It keeps nothing of its own.
/// </summary>
public sealed class Working(Worker worker, VillageSystem village) : Movie(worker)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        village.GathererJobs.StartWorking(worker);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (!Owner.Timer.RanOut) return false;
        village.GathererJobs.FinishWorking(worker);
        return true;
    }
}
