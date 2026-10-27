using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The gatherers' job movies of one worker (<c>NSettlers::Worker</c> ctor S 0065d080: <c>GoMining</c> <c>+0x168</c>,
/// <c>GoFishing</c> <c>+0x1b0</c>, <c>GoHunting</c> <c>+0x1fc</c>, <c>BringGoodHome</c> <c>+0x244</c>, <c>ReturnHome</c>
/// <c>+0x32c</c>, <c>GoAfforest</c> <c>+0x368</c>), made with the worker's other movies when the world has a transport.
/// <para>
/// The gatherers' movies (settlers-jobs.md §3.5.5; read in Ghidra 2026-10-16): GoMining (modes 1, 2), GoAfforest (0, 2),
/// GoFishing (3), GoHunting (7), and the way home with a product (BringGoodHome) or without one (ReturnHome). Each package
/// keeps the original's sub-movies, step numbers and Store fields; the calls into the workplace and the living map are the
/// village's (<see cref="VillageGathererJobs"/>). The leaf walks are the kernel's (WalkMovies.cs), the carrying the transport's
/// (CarryMovies.cs).
/// </para>
/// </summary>
public sealed class GathererMovies
{
    internal GathererMovies(Worker worker, VillageSystem village, ICarryWorld carry)
    {
        var times = HandlingTimes.From(worker.System.Config);
        GoMining = new GoMining(worker, village);
        GoFishing = new GoFishing(worker, village);
        BringGoodHome = new BringGoodHome(worker, village, carry, times);
        ReturnHome = new ReturnHome(worker, village, carry);
        GoAfforest = new GoAfforest(worker, village);
        GoHunting = new GoHunting(worker, village);
        var (leave, fromIdle) = NewLeaveBuilding(worker, village);
        GoDigging = new GoDigging(worker, leave, fromIdle);
    }

    /// <summary>
    /// <c>GoMining</c> (state 0x1d of modes 1 and 2).
    /// </summary>
    public GoMining GoMining { get; }

    /// <summary>
    /// <c>GoFishing</c> (state 0x1d of mode 3).
    /// </summary>
    public GoFishing GoFishing { get; }

    /// <summary>
    /// <c>BringGoodHome</c> (state 0x20).
    /// </summary>
    public BringGoodHome BringGoodHome { get; }

    /// <summary>
    /// <c>ReturnHome</c> (state 0x21).
    /// </summary>
    public ReturnHome ReturnHome { get; }

    /// <summary>
    /// <c>GoAfforest</c> (state 0x1d of mode 0, 0x1e of mode 2).
    /// </summary>
    public GoAfforest GoAfforest { get; }

    /// <summary>
    /// <c>GoHunting</c> (state 0x1d of mode 7).
    /// </summary>
    public GoHunting GoHunting { get; }

    /// <summary>
    /// <c>GoDigging</c> (<c>+0x3f8</c>; state 0x1d of mode 11, the scholar hut, DiggingJobs.cs).
    /// </summary>
    public GoDigging GoDigging { get; }

    /// <summary>
    /// The worker's <c>LeaveBuilding</c> of a package: its own <c>LeaveBuildingFromIdle</c> (an <see cref="IdleWalk"/>) for a
    /// worker standing at its idle position (S 00776f40).
    /// </summary>
    internal static (LeaveBuilding Leave, IdleWalk FromIdle) NewLeaveBuilding(Worker worker, VillageSystem village)
    {
        var fromIdle = (IdleWalk)village.WorkerJobs.CreateLeaveFromIdle(worker);
        return (new LeaveBuilding(worker, worker.System.Flags, fromIdle, () => village.WorkerJobs.IsAtIdlePosition(worker)), fromIdle);
    }

    /// <summary>
    /// <c>LeaveBuilding::Store</c> S 00776e30 as the checksum writes it: its <c>LeaveBuildingFromIdle</c> (S 0077e490: the
    /// fine walk keeps nothing, then its step, <see cref="IdleWalk.Step"/>), then its own step.
    /// </summary>
    internal static void Write(ChecksumWriter w, LeaveBuilding leave, IdleWalk fromIdle)
    {
        w.Int32(fromIdle.Step);
        w.Int32(leave.CurrentStep);
    }
}
