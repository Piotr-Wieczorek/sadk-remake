using Core.Game.Net;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

// The scholar hut's worker (mode 11) and the specialist (ISpecialistJobs) on the village.
public sealed partial class VillageSystem : ISpecialistJobs
{
    /// <summary>
    /// <c>Worker::TryStartDiggingJob</c> S 0065cd10 (step 3 of <c>ChooseNextWork</c> for mode 11): the search must find a cell
    /// (<c>GoDigging::StartSearchPosition</c>: a flood fill and a draw); then <c>ReturnFromIdle</c> (0x13) at the idle position,
    /// else <c>GoDigging</c> (0x1d), whose own start searches (and draws) again.
    /// </summary>
    internal bool TryStartDigging(Worker w)
    {
        if (GatherersOf(w) is not { } g || !g.GoDigging.StartSearchPosition()) return false;
        if (IsAtIdlePosition(w)) return w.SetStateAndStartMovie(MoviesOf(w).ReturnFromIdle, SettlerStates.CarrierEnterOrReturnFromIdle);
        return w.SetStateAndStartMovie(g.GoDigging, SettlerStates.Work);
    }

    /// <summary>
    /// <c>Worker::UpdateDiggingJob</c> S 0065ccc0: state 0x1d, <c>GoDigging</c> finished → stamp, <c>ReturnHome</c> (0x21).
    /// </summary>
    internal bool UpdateDigging(Worker w)
    {
        if (w.State != SettlerStates.Work || GatherersOf(w) is not { } g) return false;
        if (g.GoDigging.Update())
        {
            Stamp(w);
            w.SetStateAndStartMovie(g.ReturnHome, SettlerStates.ReturnHome);
        }
        return true;
    }

    SpecialistMovies MoviesOf(Specialist s) => s.Movies ??= new SpecialistMovies(s);

    /// <inheritdoc/>
    public MapPos TargetFlagCell(Specialist scholar) => World.System<StreetNetSystem>().FlagById(scholar.TargetFlag)?.Cell ?? MapPos.None;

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

    // a GoDigging that never started: no dig cell, no result, steps 0, no digs
    static void WriteFreshDigging(ChecksumWriter w)
    {
        w.Int32(-1); w.Int32(-1); w.Int32(-1); w.Int32(-1);
        w.Int32(0); w.Int32(0); w.Int32(0); w.Int32(0);
    }
}
