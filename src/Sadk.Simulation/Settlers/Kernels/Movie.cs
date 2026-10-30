using Sadk.Engine;
using Core.Game.Map.Kernels;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// What every settler has that movies drive: its unique id, owner, action timer and movement (settlers-jobs.md §2.3).
/// The integration's settler classes derive from it or hold one.
/// <para>
/// <see cref="UpdateBody"/> is steps 1 and 2 of <c>Settler::Update</c> S 00656ec0: the action timer ticks, then the
/// movement. The base state handling and the class state machine, which update the running movie, come after it in the
/// same call, so <b>a movie started in tick N is first updated in tick N + 1</b>, and its timer and its walk, both started
/// in N, advance at the start of N + 1 before that update (settlers-jobs.md §4).
/// </para>
/// </summary>
[ModApi]
public partial class SettlerCore
{
    /// <summary>
    /// A settler with a new unique id on <paramref name="cell"/> (the base ctor S 00656c20 assigns the id, then creates
    /// the movement at the cell).
    /// </summary>
    public SettlerCore(long uniqueId, int player, WalkWorld world, Func<float> speed, GridCell cell)
    {
        UniqueId = uniqueId;
        Player = player;
        Movement = new SettlerMovement(world, speed, cell, Timer) { Owner = this };
    }

    /// <summary>
    /// <c>+0x08</c>: the unique id.
    /// </summary>
    public long UniqueId { get; private set; }

    /// <summary>
    /// The id's low dword (<c>+0x10</c>), the phase of the <c>(tick + idLo) % n</c> schedules.
    /// </summary>
    public uint IdLo => unchecked((uint)UniqueId);

    /// <summary>
    /// <c>+0x28</c>: the owner's player index.
    /// </summary>
    public int Player { get; }

    /// <summary>
    /// <c>+0x18</c>: the action timer.
    /// </summary>
    public ActionTimer Timer { get; } = new();

    /// <summary>
    /// <c>+0x50</c>: the movement.
    /// </summary>
    public SettlerMovement Movement { get; }

    /// <summary>
    /// Steps 1 and 2 of <c>Settler::Update</c>: <c>Animation::Tick</c>, then <c>SettlerMovement::Update</c>.
    /// </summary>
    public void UpdateBody()
    {
        Timer.Tick();
        Movement.Update();
    }
}

/// <summary>
/// <c>NMovie::Object</c> (S 0077df40; settlers-jobs.md §2.10): a small scripted action. <see cref="Start"/> is slot 3
/// ("could start"), <see cref="Update"/> slot 6 ("finished"). Movies keep their state between ticks; a settler runs one
/// top-level movie at a time and its state number says which.
/// </summary>
[ModApi]
public abstract partial class Movie(SettlerCore owner)
{
    /// <summary>
    /// <c>+0x04</c>: the settler the movie drives.
    /// </summary>
    public SettlerCore Owner { get; } = owner;

    /// <summary>
    /// Slot 3: start; false = could not start. The base (and <c>NMovie::Package</c>'s own slot) returns false
    /// (<c>Generic_ReturnFalse</c> S 0041ecc0).
    /// </summary>
    public virtual bool Start() => false;

    /// <summary>
    /// Slot 6: one tick of the movie; true = finished.
    /// </summary>
    public abstract bool Update();
}

/// <summary>
/// A movie whose start takes a target (slots 4 and 5, <c>Start(arg)</c>).
/// </summary>
[ModApi]
public interface IArgMovie<in T>
{
    /// <summary>
    /// Starts toward <paramref name="arg"/>; false = could not start.
    /// </summary>
    bool Start(T arg);
}

/// <summary>
/// <c>NMovie::Package</c> (S 0077de20): a composite movie that switches between sub-movies by step id.
/// <para>
/// <see cref="StartStep(Movie, int)"/> (S 0077de50) writes the step id and calls the sub-movie's <c>Start</c> in the
/// same call. A package <c>Update</c> that has just started a sub-movie returns without updating it, so the new
/// sub-movie is first updated in the next tick. A package passes on the start result of its first sub-movie as its own;
/// a failed start of a later sub-movie is handled where the package says so, otherwise the sub-movie is simply updated
/// next tick.
/// </para>
/// </summary>
[ModApi]
public abstract partial class MoviePackage(SettlerCore owner) : Movie(owner)
{
    /// <summary>
    /// <c>+0x08</c>: which sub-movie runs (the step ids are shared by all packages, settlers-jobs.md §2.10).
    /// </summary>
    public int CurrentStep { get; protected set; }

    /// <summary>
    /// <c>Package::StartStep(sub, id)</c> S 0077de50: <c>currentStep = id</c>, then <c>sub.Start()</c>.
    /// </summary>
    protected bool StartStep(Movie sub, int stepId)
    {
        CurrentStep = stepId;
        return sub.Start();
    }

    /// <summary>
    /// <c>Package::StartStepWithArg</c>: <c>currentStep = id</c>, then <c>sub.Start(arg)</c>.
    /// </summary>
    protected bool StartStep<T>(IArgMovie<T> sub, int stepId, T arg)
    {
        CurrentStep = stepId;
        return sub.Start(arg);
    }
}

/// <summary>
/// The step ids of the packages (settlers-jobs.md §2.10; one numbering shared by every package).
/// </summary>
[ModApi]
public static class MovieSteps
{
    /// <summary>
    /// leave from the idle spot (<c>LeaveBuildingFromIdle</c>).
    /// </summary>
    public const int LeaveFromIdleSpot = 1;
    /// <summary>
    /// walk to the working place.
    /// </summary>
    public const int WalkToWorkingPlace = 2;
    /// <summary>
    /// enter the building.
    /// </summary>
    public const int EnterBuilding = 3;
    /// <summary>
    /// bring the good to the working place.
    /// </summary>
    public const int BringGoodToWorkingPlace = 4;
    /// <summary>
    /// search (a deposit, a place, fishing water, an animal, a dig cell); also the decision step of <c>ConstructBuilding</c>.
    /// </summary>
    public const int Search = 7;
    /// <summary>
    /// leave the building.
    /// </summary>
    public const int LeaveBuilding = 8;
    /// <summary>
    /// move to the target.
    /// </summary>
    public const int MoveToTarget = 9;
    /// <summary>
    /// work.
    /// </summary>
    public const int Work = 10;
    /// <summary>
    /// move home.
    /// </summary>
    public const int MoveHome = 0x0b;
    /// <summary>
    /// enter the home building.
    /// </summary>
    public const int EnterHome = 0x0c;
    /// <summary>
    /// be nervous (the builder without material).
    /// </summary>
    public const int BeNervous = 0x0d;
    /// <summary>
    /// return to the logic grid.
    /// </summary>
    public const int ReturnToLogicGrid = 0x0e;
    /// <summary>
    /// wait until the movement is idle.
    /// </summary>
    public const int WaitUntilIdle = 0x0f;
    /// <summary>
    /// wait for a free flag.
    /// </summary>
    public const int WaitForFreeFlag = 0x10;
    /// <summary>
    /// put down.
    /// </summary>
    public const int PutDown = 0x11;
    /// <summary>
    /// pick up the product.
    /// </summary>
    public const int PickUpProduct = 0x12;
    /// <summary>
    /// drop.
    /// </summary>
    public const int Drop = 0x13;
    /// <summary>
    /// waiting at the target (also the first step of <c>PutDownPackage</c> and <c>WaitForPackage</c>).
    /// </summary>
    public const int WaitingAtTarget = 0x14;
    /// <summary>
    /// walk back to the waiting spot.
    /// </summary>
    public const int WalkBackToWaitingSpot = 0x15;
    /// <summary>
    /// move to a position.
    /// </summary>
    public const int MoveToPosition = 0x16;
    /// <summary>
    /// move away from the deposit.
    /// </summary>
    public const int MoveAwayFromDeposit = 0x17;
    /// <summary>
    /// per package: <c>LeaveMap</c> looks for a home, <c>ReturnHome</c> walks back to the working place, <c>WaitForShip</c> walks to the flag cell, <c>ConstructShip</c> walks back to the shipyard flag.
    /// </summary>
    public const int PackageSpecific = 0x18;
    /// <summary>
    /// stray.
    /// </summary>
    public const int Stray = 0x19;
    /// <summary>
    /// leave straight (one step in direction 1).
    /// </summary>
    public const int LeaveStraight = 0x20;
    /// <summary>
    /// leave sideways (a step toward a flag beside the front cell first).
    /// </summary>
    public const int LeaveSideways = 0x21;
}

/// <summary>
/// The phase schedules of the waiting movies: <c>(tick + idLo) % period == 0</c> in unsigned 32-bit arithmetic
/// (<c>WaitForPackage</c> % 20, <c>GoToPackageTarget</c> % 10 and % 200, the flag queue % 23; settlers-jobs.md §3.6.2,
/// §3.8.6). The phases depend on the unique ids, so they match the original only when ids are handed out in its order.
/// </summary>
public static class PhaseSchedule
{
    /// <summary>
    /// True in the ticks in which a settler with <paramref name="idLo"/> acts on a schedule of <paramref name="period"/>.
    /// </summary>
    public static bool IsDue(uint tick, uint idLo, uint period) => unchecked(tick + idLo) % period == 0;
}
