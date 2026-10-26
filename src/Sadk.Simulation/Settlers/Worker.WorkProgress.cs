using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

// The work progress the production box's product fans show (InfoBoxProduction::Update S 00635c50). A presentation read: no
// rule of the simulation reads it, so its float arithmetic changes no state.
public sealed partial class Worker
{
    /// <summary>
    /// <c>NSettlers::Worker::GetWorkProgress</c> S 0065ce80: the progress 0..1 of the work step, by the workplace's working mode
    /// (<c>Building+0x0c → +0x80</c>) and the state:
    /// <list type="bullet">
    /// <item><description>0 (foresting): state 0x1d <c>GoAfforest</c> × 0.75, state 0x21 0.75 + <c>ReturnHome</c> × 0.25;</description></item>
    /// <item><description>1, 2 (mining, farming): state 0x1d <c>GoMining</c> × 0.75, state 0x20 0.75 + <c>BringGoodHome</c> × 0.25;</description></item>
    /// <item><description>3 (fishing): state 0x1d <c>GoFishing</c> × 0.75, state 0x20 as above;</description></item>
    /// <item><description>4, 6, 10 (breeding, producing): state 0x1d the <c>ProduceGood</c> progress;</description></item>
    /// <item><description>7 (hunting): state 0x1d <c>GoHunting</c> × 0.75, state 0x20 as above;</description></item>
    /// </list>
    /// every other mode or state 1.0. A worker without a workplace has no mode and gives 1.0, a guard for a case that cannot
    /// happen ([deviation: crash] S 0065ce80): [known] S 0065ce80 reads the workplace unchecked; its only caller chain
    /// <c>InfoBoxProduction::Update</c> S 00635c50 → <c>Production::IsWorkerInWorkCycle</c> S 00565740 (needs
    /// <c>HasWorkers</c>) → <c>Production::GetWorkProgress</c> S 00565770 passes the building's workers[0], whose workplace
    /// <c>VillageLink_LinkWorker</c> S 0053c410 / <c>VillageLink_UnlinkWorker</c> S 0053c440 set and clear together with the
    /// list entry.
    /// </summary>
    public float WorkProgress
    {
        get
        {
            if (!System.World.TryGet<IBuildingView>(WorkplaceBuilding, out var b) || b.Type?.Definition is not BuildingDef def) return 1f;
            var g = Movies?.Gatherers;
            switch (def.Production.WorkingMode)
            {
                case BuildingWorkingMode.Foresting:
                    if (State == SettlerStates.Work && g is not null) return StepProgress(g.GoAfforest.CurrentStep) * 0.75f;
                    if (State == SettlerStates.ReturnHome && g is not null) return ReturnHomeProgress(g.ReturnHome.CurrentStep) * 0.25f + 0.75f;
                    break;
                case BuildingWorkingMode.Mining:
                case BuildingWorkingMode.Farming:
                    if (State == SettlerStates.Work && g is not null) return StepProgress(g.GoMining.CurrentStep) * 0.75f;
                    if (State == SettlerStates.BringGoodHome && g is not null) return BringGoodHomeProgress(g.BringGoodHome.CurrentStep) * 0.25f + 0.75f;
                    break;
                case BuildingWorkingMode.Fishing:
                    if (State == SettlerStates.Work && g is not null) return StepProgress(g.GoFishing.CurrentStep) * 0.75f;
                    if (State == SettlerStates.BringGoodHome && g is not null) return BringGoodHomeProgress(g.BringGoodHome.CurrentStep) * 0.25f + 0.75f;
                    break;
                case BuildingWorkingMode.SettlerBreeding:
                case BuildingWorkingMode.Producing:
                case BuildingWorkingMode.AnimalBreeding:
                    if (State == SettlerStates.Work) return ProduceGoodProgress(Timer.Total, Timer.Remaining);
                    break;
                case BuildingWorkingMode.Hunting:
                    if (State == SettlerStates.Work && g is not null) return StepProgress(g.GoHunting.CurrentStep) * 0.75f;
                    if (State == SettlerStates.BringGoodHome && g is not null) return BringGoodHomeProgress(g.BringGoodHome.CurrentStep) * 0.25f + 0.75f;
                    break;
            }
            return 1f;
        }
    }

    /// <summary>
    /// <c>NMovie::GetProgressFromStep8to10</c> S 0077d1f0 (<c>GoMining</c>, <c>GoAfforest</c>, <c>GoFishing</c>, <c>GoHunting</c>):
    /// step 8 (leave the building) 0.1, 9 (move to the target) 0.2, 10 (work) 0.5, any other 0.
    /// </summary>
    public static float StepProgress(int step) => step switch
    {
        MovieSteps.LeaveBuilding => 0.1f,
        MovieSteps.MoveToTarget => 0.2f,
        MovieSteps.Work => 0.5f,
        _ => 0f,
    };

    /// <summary>
    /// <c>NMovie::BringGoodHome::GetProgress</c> S 0077c7d0: step 4 (bring the good to the working place) 0.5, steps 5 and 0x0c
    /// (enter the building) 1.0, any other 0.
    /// </summary>
    public static float BringGoodHomeProgress(int step) => step switch
    {
        MovieSteps.BringGoodToWorkingPlace => 0.5f,
        5 or MovieSteps.EnterHome => 1f,
        _ => 0f,
    };

    /// <summary>
    /// <c>NMovie::ReturnHome::GetProgress</c> S 0077bf60: 0.8 in step 0x0c (enter the building; the float S 007d9c3c), else 0.
    /// </summary>
    public static float ReturnHomeProgress(int step) => step == MovieSteps.EnterHome ? 0.8f : 0f;

    /// <summary>
    /// <c>NMovie::ProduceGood::GetProgress</c> S 007774a0: <c>(total − remaining) / total</c> of the owner's action timer
    /// (<c>Settler+0x18</c>: total <c>+0x24</c>, remaining <c>+0x20</c>), 0 when the total is 0.
    /// </summary>
    public static float ProduceGoodProgress(float total, float remaining) => total != 0f ? (total - remaining) / total : 0f;
}
