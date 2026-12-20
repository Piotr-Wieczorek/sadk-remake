using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The carrier's serialisation: its save record, its load, its checksum record (<see cref="WriteUntagged"/>) and its
/// part of the state hash, in one place; the base's are <see cref="Settler"/>'s (Settler.Store.cs).
/// </para>
/// </remarks>
public partial class Carrier
{
    /// <summary>
    /// <c>Carrier::Store</c> S 0065a840: the tag <c>SettlersCarrier</c> v1, its own <c>LeaveBuilding</c>, the job movies
    /// (<see cref="CarrierMovies"/>, kept by the transport; never started when it has none yet), byte
    /// <c>notYetOnStreet</c>, the reserved package and the sending building references, then the base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        WriteClassRecord(w, System.World.System<TransportSystem>());
        SaveDerived(w, typeof(Carrier));
        SaveBase(w);
    }

    // the class part of Carrier::Store (the checksum's StoreUntagged is the same without the tag); the job movies are the
    // transport's, so a world without one (only the checksum asks then) writes none
    void WriteClassRecord(SaveWriter w, TransportSystem? transport)
    {
        w.Section("SettlersCarrier", 1);
        OwnLeaveBuilding.Save(w);
        if (transport is not null)
            (transport.ExistingMoviesOf(this) ?? new CarrierMovies(this, transport, System.Buildings, HandlingTimes.From(System.Config))).Save(w);
        w.Bool(NotYetOnStreet);
        w.Unique(ReservedPackage);
        w.Unique(SendingBuilding);
    }

    /// <summary>
    /// <c>Carrier::Load</c>: the building reference came with version 1. The movies are handed to the transport once the base
    /// record gave the id.
    /// </summary>
    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        var transport = System.World.System<TransportSystem>();
        int v = r.Section("SettlersCarrier", 0, 1);
        OwnLeaveBuilding.Load(r);
        var movies = new CarrierMovies(this, transport, System.Buildings, HandlingTimes.From(System.Config));
        movies.Load(r);
        NotYetOnStreet = r.Bool();
        ReservedPackage = r.Unique();
        SendingBuilding = v > 0 ? r.Unique() : Sadk.Engine.Simulation.EntityId.None;
        LoadDerived(r, load, typeof(Carrier));
        LoadBase(r);
        transport.AdoptLoadedMovies(this, movies);
    }

    /// <summary>
    /// <c>Carrier::StoreUntagged</c> S 0065aa20: the class part of <see cref="SaveRecord"/> through the checksum's stream
    /// (<see cref="ChecksumWriter.Record{T}"/>: no tags, <c>notYetOnStreet</c> one byte), then the base.
    /// </summary>
    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Record(this, static (s, carrier) =>
            carrier.WriteClassRecord(s, carrier.System.World.TryGetSystem<TransportSystem>(out var t) ? t : null));
        WriteDerivedChecksum(w, typeof(Carrier));
        WriteBaseUntagged(w);
    }
}
