using Sadk.Engine;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The scholar's jobs on the village, owned by the <see cref="VillageSystem"/>: the scholar hut's worker (working mode 11,
/// <c>Worker::TryStartDiggingJob</c> S 0065cd10, <c>Worker::UpdateDiggingJob</c> S 0065ccc0) and the specialist
/// (<see cref="ISpecialistJobs"/>, <c>Specialist::Update</c> S 0065eec0).
/// </summary>
/// <param name="village">The village: the workers' movies and the gatherers' stamp.</param>
public sealed class VillageScholarJobs(VillageSystem village) : ISpecialistJobs
{
    /// <summary>
    /// <c>Worker::TryStartDiggingJob</c> S 0065cd10 (step 3 of <c>ChooseNextWork</c> for mode 11): the search must find a cell
    /// (<c>GoDigging::StartSearchPosition</c>: a flood fill and a draw); then <c>ReturnFromIdle</c> (0x13) at the idle position,
    /// else <c>GoDigging</c> (0x1d), whose own start searches (and draws) again.
    /// </summary>
    [ModApi]
    public bool TryStartDigging(Worker w)
    {
        var jobs = village.WorkerJobs;
        if (village.GathererJobs.GatherersOf(w) is not { } g || !g.GoDigging.StartSearchPosition()) return false;
        if (jobs.IsAtIdlePosition(w)) return w.SetStateAndStartMovie(jobs.MoviesOf(w).ReturnFromIdle, SettlerStates.CarrierEnterOrReturnFromIdle);
        return w.SetStateAndStartMovie(g.GoDigging, SettlerStates.Work);
    }

    /// <summary>
    /// <c>Worker::UpdateDiggingJob</c> S 0065ccc0: state 0x1d, <c>GoDigging</c> finished → stamp, <c>ReturnHome</c> (0x21).
    /// </summary>
    [ModApi]
    public bool UpdateDigging(Worker w)
    {
        if (w.State != SettlerStates.Work || village.GathererJobs.GatherersOf(w) is not { } g) return false;
        if (g.GoDigging.Update())
        {
            village.GathererJobs.Stamp(w);
            w.SetStateAndStartMovie(g.ReturnHome, SettlerStates.ReturnHome);
        }
        return true;
    }

    static SpecialistMovies MoviesOf(Specialist s) => s.Movies ??= new SpecialistMovies(s);

    /// <inheritdoc/>
    public MapPos TargetFlagCell(Specialist scholar) => village.World.System<StreetNetSystem>().FlagById(scholar.TargetFlag)?.Cell ?? MapPos.None;

    /// <inheritdoc/>
    public bool StartDigging(Specialist scholar) => scholar.SetStateAndStartMovie(MoviesOf(scholar).GoDigging, SettlerStates.SpecialistDigging);

    /// <summary>
    /// <c>Specialist::Update</c> S 0065eec0 after state 8: 10, <c>GoDigging</c> finished → <c>ReturnToWorkingPosition</c> (11),
    /// home when it cannot start; 11 finished → home.
    /// </summary>
    public void Update(Specialist scholar)
    {
        var m = MoviesOf(scholar);
        switch (scholar.State)
        {
            case SettlerStates.SpecialistDigging:
                if (m.GoDigging.Update() && !scholar.SetStateAndStartMovie(m.ReturnToWorkingPosition, SettlerStates.SpecialistReturn))
                    scholar.StopAndSetState3();
                return;
            case SettlerStates.SpecialistReturn:
                if (m.ReturnToWorkingPosition.Update()) scholar.StopAndSetState3();
                return;
        }
    }

    /// <summary>
    /// <c>Specialist::ReleaseTargets</c> S 0065eaa0: the dig cell released (the flag's specialist link,
    /// <c>StreetLink_UnlinkFlagSpecialist</c>, comes with the order of specialists, which the original's command 0x2000B never
    /// reaches).
    /// </summary>
    public void ReleaseLinks(Specialist scholar) => scholar.Movies?.GoDigging.ReleaseDigPosition();

    /// <summary>
    /// <c>Specialist::StoreUntagged</c> S 0065ec00 after the target flag: <c>GoDigging</c> (its walks keep nothing).
    /// </summary>
    public void WriteMovies(Specialist scholar, ChecksumWriter w)
    {
        if (scholar.Movies is { } m) m.GoDigging.Write(w);
        else WriteFreshDigging(w);
    }

    /// <summary>
    /// A <c>GoDigging</c> that never started: no dig cell, no result, steps 0, no digs.
    /// </summary>
    internal static void WriteFreshDigging(ChecksumWriter w)
    {
        w.Int32(-1); w.Int32(-1); w.Int32(-1); w.Int32(-1);
        w.Int32(0); w.Int32(0); w.Int32(0); w.Int32(0);
    }
}
