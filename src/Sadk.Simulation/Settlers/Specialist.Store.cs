using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The specialist's serialisation: its save record, its load, its checksum record (<see cref="WriteUntagged"/>) and its
/// part of the state hash, in one place; the base's are <see cref="Settler"/>'s (Settler.Store.cs).
/// </para>
/// </remarks>
public partial class Specialist
{
    /// <summary>
    /// <c>Specialist::Store</c> S 0065eb20: the tag <c>SettlersSpecialist</c> v0, <c>MoveToWorkingPlace</c> and
    /// <c>ReturnToWorkingPosition</c> (nothing), the target flag reference, <c>GoDigging</c>, then the base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        WriteClassRecord(w);
        SaveDerived(w, typeof(Specialist));
        SaveBase(w);
    }

    // the class part of Specialist::Store (the checksum's StoreUntagged is the same without the tag); movies not made yet are
    // written as the world's fresh record of them (FreshMovieRecords)
    void WriteClassRecord(SaveWriter w)
    {
        w.Section("SettlersSpecialist", 0);
        w.Unique(TargetFlag);
        if (Movies is { } movies) movies.GoDigging.Save(w);
        else System.FreshMovies.SpecialistGoDigging.Write(w, this, static (s, scholar) => new SpecialistMovies(scholar).GoDigging.Save(s));
    }

    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersSpecialist", 0);
        TargetFlag = r.Unique();
        Movies ??= new SpecialistMovies(this);
        Movies.GoDigging.Load(r);
        LoadDerived(r, load, typeof(Specialist));
        LoadBase(r);
    }

    /// <summary>
    /// The dig cell's reservation again, as for the scholar hut's worker.
    /// </summary>
    internal override void PostLoad(SaveLoad load) => Movies?.GoDigging.RestoreDigReservation();

    /// <summary>
    /// <c>Specialist::StoreUntagged</c> S 0065ec00: the class part of <see cref="SaveRecord"/> through the checksum's stream
    /// (<see cref="ChecksumWriter.Record{T}"/>: no tags), then the base.
    /// </summary>
    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Record(this, static (s, scholar) => scholar.WriteClassRecord(s));
        WriteDerivedChecksum(w, typeof(Specialist));
        WriteBaseUntagged(w);
    }
}
