using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The constructor's serialisation: its save record, its load, its checksum record (<see cref="WriteUntagged"/>) and
/// its part of the state hash, in one place; the base's are <see cref="Settler"/>'s (Settler.Store.cs).
/// </para>
/// </remarks>
public partial class Constructor
{
    /// <summary>
    /// <c>Constructor::Store</c> S 0065e2e0: the tag <c>SettlersConstructor</c> v0, the ship reference,
    /// <c>GoToConstructionPlace</c>, <c>ConstructBuilding</c>, the site reference, <c>ConstructShip</c> (kept by the navy;
    /// never started when it has none), then the base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        WriteClassRecord(w, System.World.System<VillageSystem>());
        SaveDerived(w, typeof(Constructor));
        SaveBase(w);
    }

    // the class part of Constructor::Store (the checksum's StoreUntagged is the same without the tag); the job movies are the
    // village's, so a world without one (only the checksum asks then) writes none
    void WriteClassRecord(SaveWriter w, VillageSystem? village)
    {
        w.Section("SettlersConstructor", 0);
        w.Unique(ConstructionShip);
        if (village is not null)
        {
            var m = Movies ?? new BuilderMovies(this, village);
            m.GoToConstructionPlace.Save(w);
            m.ConstructBuilding.Save(w);
        }
        w.Unique(Site);
        if (System.World.TryGetSystem<NavySystem>(out var navy) && navy.ExistingShipMovieOf(this) is { } ship) ship.Save(w);
        else ConstructShip.WriteFresh(w);
    }

    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersConstructor", 0);
        Movies ??= new BuilderMovies(this, System.World.System<VillageSystem>());
        ConstructionShip = r.Unique();
        Movies.GoToConstructionPlace.Load(r);
        Movies.ConstructBuilding.Load(r);
        Site = r.Unique();
        var ship = ConstructShip.ReadRecord(r);
        LoadDerived(r, load, typeof(Constructor));
        LoadBase(r);
        if (ConstructShip.IsFresh(ship)) return;
        if (System.World.TryGetSystem<NavySystem>(out var navy)) navy.ShipMovieForLoad(this).Restore(ship);
        else load.Warn($"{this}: a ship construction in progress, but the mod set has no navy");
    }

    /// <summary>
    /// <c>Constructor::StoreUntagged</c> S 0065e3e0: the class part of <see cref="SaveRecord"/> through the checksum's stream
    /// (<see cref="ChecksumWriter.Record{T}"/>: no tags), then the base.
    /// </summary>
    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Record(this, static (s, builder) =>
            builder.WriteClassRecord(s, builder.System.World.TryGetSystem<VillageSystem>(out var v) ? v : null));
        WriteDerivedChecksum(w, typeof(Constructor));
        WriteBaseUntagged(w);
    }
}
