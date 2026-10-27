using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The specialist's serialisation: its save record, its load, its checksum record (<see cref="WriteUntagged"/>) and its
/// part of the state hash, in one place; the base's are <see cref="Settler"/>'s (Settler.Store.cs).
/// </para>
/// </remarks>
public sealed partial class Specialist
{
    /// <summary>
    /// <c>Specialist::Store</c> S 0065eb20: the tag <c>SettlersSpecialist</c> v0, <c>MoveToWorkingPlace</c> and
    /// <c>ReturnToWorkingPosition</c> (nothing), the target flag reference, <c>GoDigging</c>, then the base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        w.Section("SettlersSpecialist", 0);
        w.Unique(TargetFlag);
        (Movies ?? new SpecialistMovies(this)).GoDigging.Save(w);
        SaveBase(w);
    }

    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersSpecialist", 0);
        TargetFlag = r.Unique();
        Movies ??= new SpecialistMovies(this);
        Movies.GoDigging.Load(r);
        LoadBase(r);
    }

    /// <summary>
    /// The dig cell's reservation again, as for the scholar hut's worker.
    /// </summary>
    internal override void PostLoad(SaveLoad load) => Movies?.GoDigging.RestoreDigReservation();

    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Int64(TargetFlag.Value);
        System.SpecialistJobs?.WriteMovies(this, w);
        WriteBaseUntagged(w);
    }
}
