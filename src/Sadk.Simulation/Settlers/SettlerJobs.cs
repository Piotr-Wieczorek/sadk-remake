using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The worker's job (<c>NSettlers::Worker</c>, settlers-jobs.md §3.5), implemented with the village's production.
/// </summary>
/// <remarks>
/// <para>
/// The jobs of the settler classes need buildings, streets, transport and the military, which are built elsewhere. Each class
/// runs the generic part of its state machine itself (the active test, the invalid-reference rule that sends it home, the
/// walk to its working place where that is a plain street walk) and hands the rest to the system that implements its job
/// interface, found like the other services (the first system in tick order). Each method names the original's function whose
/// part it is; the job's movies keep the original's step numbers and write their steps into the checksum through WriteMovies,
/// in the order of the class's Store.
/// </para>
/// </remarks>
public interface IWorkerJobs
{
    /// <summary>
    /// Virtual slot 11, <c>Worker</c> S 0065cca0: the cell of the workplace's flag.
    /// </summary>
    MapPos WorkplaceFlagCell(Worker worker);

    /// <summary>
    /// The workplace's work cell (<c>building +0xf8/+0xfc</c>, its entrance cell), which <c>HasArrivedAtWorkplace</c> compares
    /// with the worker's cell.
    /// </summary>
    MapPos WorkCell(Worker worker);

    /// <summary>
    /// <c>Worker::IsAtIdlePosition</c> S 0065c740: fine mode and the fine position equal to idle position 1 of the workplace;
    /// <c>LeaveBuilding::Start</c> then runs <see cref="CreateLeaveFromIdle"/>'s movie instead of the walk in direction 1.
    /// </summary>
    bool IsAtIdlePosition(Worker worker);

    /// <summary>
    /// The worker's <c>LeaveBuildingFromIdle</c> (step 1 of <c>LeaveBuilding</c>, S 0077d3d0 / S 0077e510): fine-walk to idle
    /// position 0, then to the centre of the cell in front of the building. Called once from the settler's constructor,
    /// before the worker's own fields are set.
    /// </summary>
    Movie CreateLeaveFromIdle(Worker worker);

    /// <summary>
    /// <c>Worker::ChooseNextWork</c> S 0065d660 (§3.5.3).
    /// </summary>
    void ChooseNextWork(Worker worker);

    /// <summary>
    /// The states of <c>Worker::Update</c> S 0065d7f0 after 1 and 4: 0x0c, 0x13, 0x23 (→ <c>ChooseNextWork</c>), 0x20, 0x21
    /// (→ <c>RestOrIdleOutside</c>), 0x35, and the per-mode handling of 0x1d, 0x1e and 0x24 (§3.5.2).
    /// </summary>
    void Update(Worker worker);

    /// <summary>
    /// Virtual slot 14 of the worker: release the dig reservation.
    /// </summary>
    void ReleaseLinks(Worker worker);

    /// <summary>
    /// The job movies of <c>Worker::StoreUntagged</c> S 0065cb00 after <c>GoToWorkingPlace</c>: <c>GoMining</c>,
    /// <c>GoFishing</c>, <c>BringGoodHome</c>, <c>BringGoodOut</c>, <c>ReturnHome</c>, <c>GoAfforest</c>, <c>ProduceGood</c>,
    /// <c>SearchCatapultTarget</c>, <c>CatapultAttack</c>, <c>GoHunting</c>, <c>IdleOutside</c>, <c>ReturnFromIdle</c>,
    /// <c>Rest</c>, <c>GoDigging</c> (settlers-jobs.md §7).
    /// </summary>
    void WriteMovies(Worker worker, ChecksumWriter w);
}

/// <summary>
/// The carrier's job (<c>NSettlers::Carrier</c>, settlers-jobs.md §3.6), implemented with the transport.
/// </summary>
public interface ICarrierJobs
{
    /// <summary>
    /// Virtual slot 11, <c>Carrier</c> S 0065ab00: the waiting cell of its street (<c>Street +0x28</c>).
    /// </summary>
    MapPos WaitingCell(Carrier carrier);

    /// <summary>
    /// "Holds a deliverable package": the package reference is valid and the package's byte <c>+0x70</c> is clear.
    /// </summary>
    bool HoldsDeliverablePackage(Carrier carrier);

    /// <summary>
    /// The parts of <c>Carrier::UpdateDropOffAfterSpawn</c> S 0065ad70 (§3.6.1) that need the package: state 1 with a
    /// deliverable package (the flag near the cell, the flag test), state 0x11 finished with one (the drop), state 0x19.
    /// </summary>
    void UpdateDropOff(Carrier carrier);

    /// <summary>
    /// <c>Carrier::UpdateStreetTransport</c> S 0065b200 (§3.6.2), for a carrier assigned to a valid street.
    /// </summary>
    void UpdateStreetTransport(Carrier carrier);

    /// <summary>
    /// Virtual slot 14 of the carrier.
    /// </summary>
    void ReleaseLinks(Carrier carrier);

    /// <summary>
    /// The movies of <c>Carrier::Store</c> after its <c>LeaveBuilding</c>: <c>EnterBuilding</c>, <c>Drop</c>,
    /// <c>WaitForPackage</c>, <c>MoveToStreetPosition</c>, <c>PutDownPackage</c>, <c>GoToPackageTarget</c>, <c>Pickup</c>.
    /// </summary>
    void WriteMovies(Carrier carrier, ChecksumWriter w);

    /// <summary>
    /// <c>Carrier::dtor</c> S 0065afb0, before the settler is announced removed: its packages released, its street slot and
    /// the depot that sent it out unlinked.
    /// </summary>
    void Destroyed(Carrier carrier) { }
}

/// <summary>
/// The builder's job (<c>NSettlers::Constructor</c>, settlers-jobs.md §3.9), implemented with the construction sites.
/// </summary>
public interface IConstructorJobs
{
    /// <summary>
    /// Virtual slot 11, <c>Constructor</c> S 0065e450: the cell of the site's flag.
    /// </summary>
    MapPos SiteFlagCell(Constructor builder);

    /// <summary>
    /// <c>Constructor::Update</c> S 0065ea20 with a valid site: the building routine S 0065e1d0 or the ship routine
    /// S 0065e770.
    /// </summary>
    void Update(Constructor builder);

    /// <summary>
    /// The movies of <c>Constructor::Store</c>: <c>GoToConstructionPlace</c>, <c>ConstructBuilding</c>, <c>ConstructShip</c>.
    /// </summary>
    void WriteMovies(Constructor builder, ChecksumWriter w);
}

/// <summary>
/// The scholar's job (<c>NSettlers::Specialist</c>, settlers-jobs.md §3.10).
/// </summary>
public interface ISpecialistJobs
{
    /// <summary>
    /// Virtual slot 11, <c>Specialist</c> S 0065ec60: the cell of its target flag.
    /// </summary>
    MapPos TargetFlagCell(Specialist scholar);

    /// <summary>
    /// State 8 arrived on the flag: start <c>GoDigging</c> with state 10; false when it cannot start.
    /// </summary>
    bool StartDigging(Specialist scholar);

    /// <summary>
    /// States 10 (<c>GoDigging</c> finished → <c>ReturnToWorkingPosition</c>, 11) and 11 (finished → home).
    /// </summary>
    void Update(Specialist scholar);

    /// <summary>
    /// Virtual slot 14 (S 0065eaa0): unlink from the target flag, release the reserved dig cell.
    /// </summary>
    void ReleaseLinks(Specialist scholar);

    /// <summary>
    /// The movies of <c>Specialist::Store</c>.
    /// </summary>
    void WriteMovies(Specialist scholar, ChecksumWriter w);
}

/// <summary>
/// The soldier's life outside the settler base (<c>Soldier::Update</c> S 006594a0; military.md §3.5.1, navy-and-military.md),
/// implemented with the military. The soldier's own fields and movies are in <c>Military/Soldier.Military.cs</c>.
/// </summary>
public interface ISoldierJobs
{
    /// <summary>
    /// A link keeps the soldier out of the "no job" rule: its building (<c>+0x1c0</c>), its order building (<c>+0x358</c>)
    /// or a fight (<c>SoldierFightState::IsInFight</c>).
    /// </summary>
    bool HasLinks(Soldier soldier);

    /// <summary>
    /// <c>Soldier::TryCompleteOrderAtCurrentPos</c> (<c>MoveToHome::Start</c> S 007776f0).
    /// </summary>
    bool TryCompleteOrderAtCurrentPos(Soldier soldier);

    /// <summary>
    /// The exploration before the death test: while moving, when the soldier changed cell this tick and the owner has an
    /// unexplored cell within radius 2 of the cell it left, that area is explored (<c>MapModifier::ExploreArea</c>).
    /// </summary>
    void Explore(Soldier soldier, MapPos previousCell) { }

    /// <summary>
    /// <c>Livepoints::UpdateRegeneration</c> S 0065dbc0, after the death test.
    /// </summary>
    void UpdateRegeneration(Soldier soldier) { }

    /// <summary>
    /// The state switch of <c>Soldier::Update</c> after the generic part: 1, 4, 7, 0x0c..0x0f, 0x11, 0x21, 0x26, 0x28..0x37.
    /// </summary>
    void Update(Soldier soldier);

    /// <summary>
    /// <c>Soldier::ReleaseHomeAndProjectiles</c> S 00659400, before a soldier without life points starts dying.
    /// </summary>
    void ReleaseHomeAndProjectiles(Soldier soldier);

    /// <summary>
    /// Virtual slot 14, <c>Soldier</c> S 00658f40.
    /// </summary>
    void ReleaseLinks(Soldier soldier);

    /// <summary>
    /// <c>Soldier::dtor</c> S 0065a4e0, before the settler is announced removed: its home, the projectiles flying at it, its
    /// order and pairing, its fight state and its bow's last projectile released.
    /// </summary>
    void Destroyed(Soldier soldier) { }

    /// <summary>
    /// The cinematic flag (<c>GameSystem+0xec</c>, military.md §4): no damage, no healing, frozen countdowns, free ammunition.
    /// </summary>
    bool CinematicActive => false;
}
