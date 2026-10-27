using Sadk.Engine.Simulation;

namespace Core.Game.Settlers.Kernels;

public sealed partial class EnterBuilding
{
    /// <summary>
    /// <c>EnterBuilding::Store</c> S 007783c0: the tag <c>Movie EnterBuilding</c> v0, int state.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie EnterBuilding", 0);
        w.Int32(State);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie EnterBuilding", 0);
        State = r.Int32();
    }
}

public sealed partial class LeaveBuilding
{
    /// <summary>
    /// <c>LeaveBuilding::Store</c> S 00776e30: the tag <c>Movie LeaveBuilding</c> v0, <c>LeaveBuildingFromIdle</c> (the tag
    /// <c>Movie LeaveBuildingFromIdle</c> v0, S 0077e490: <c>MoveToFinePosition</c>, which stores nothing, and its step,
    /// <see cref="IdleWalk.Step"/>), the step. A leave without an idle walk (not a worker's) writes the walk as never started.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie LeaveBuilding", 0);
        if (leaveFromIdle is ISavedIdleWalk idle) idle.Save(w, IdleWalkTags.LeaveBuildingFromIdle);
        else IdleWalkTags.SaveFresh(w, IdleWalkTags.LeaveBuildingFromIdle);
        SaveStep(w);
    }

    /// <summary>
    /// The step of its <c>LeaveBuildingFromIdle</c> walk as the record keeps it (0 without one), for the state hash.
    /// </summary>
    internal int IdleStep => leaveFromIdle is ISavedIdleWalk idle ? idle.Step : 0;

    public override void Load(SaveReader r)
    {
        r.Section("Movie LeaveBuilding", 0);
        if (leaveFromIdle is ISavedIdleWalk idle) idle.Load(r, IdleWalkTags.LeaveBuildingFromIdle);
        else IdleWalkTags.LoadFresh(r, IdleWalkTags.LeaveBuildingFromIdle);
        LoadStep(r);
    }
}

public sealed partial class GoToWorkingPlace
{
    /// <summary>
    /// <c>GoToWorkingPlace::Store</c> S 00779e80: the tag <c>Movie GoToWorkingPlace</c> v0, <c>EnterBuilding</c>,
    /// <c>MoveToWorkingPlace</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoToWorkingPlace", 0);
        enterBuilding.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoToWorkingPlace", 0);
        enterBuilding.Load(r);
        LoadStep(r);
    }

    /// <summary>
    /// The state of its <c>EnterBuilding</c>, which the save keeps (for the state hash).
    /// </summary>
    internal int EnterState => enterBuilding.State;
}

/// <summary>
/// A walk of two fine legs that the original runs under three names (<c>IdleOutside</c>, <c>ReturnFromIdle</c>,
/// <c>LeaveBuildingFromIdle</c>): each a package of a <c>MoveToFinePosition</c> (nothing stored) and its step.
/// </summary>
public interface ISavedIdleWalk
{
    /// <summary>
    /// The walk's step, what its record keeps.
    /// </summary>
    int Step { get; }

    void Save(SaveWriter w, string tag);

    void Load(SaveReader r, string tag);
}

/// <summary>
/// The section names of the idle walks (save-format.md Appendix A).
/// </summary>
public static class IdleWalkTags
{
    public const string IdleOutside = "Movie IdleOutside";
    public const string ReturnFromIdle = "Movie ReturnFromIdle";
    public const string LeaveBuildingFromIdle = "Movie LeaveBuildingFromIdle";

    /// <summary>
    /// A walk that never started: the tag and step 0.
    /// </summary>
    public static void SaveFresh(SaveWriter w, string tag)
    {
        w.Section(tag, 0);
        w.Int32(0);
    }

    public static void LoadFresh(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        r.Int32();
    }
}
