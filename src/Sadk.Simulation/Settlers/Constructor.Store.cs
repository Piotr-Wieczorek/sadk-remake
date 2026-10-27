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
public sealed partial class Constructor
{
    /// <summary>
    /// <c>Constructor::Store</c> S 0065e2e0: the tag <c>SettlersConstructor</c> v0, the ship reference,
    /// <c>GoToConstructionPlace</c>, <c>ConstructBuilding</c>, the site reference, <c>ConstructShip</c> (kept by the navy;
    /// never started when it has none), then the base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        var m = Movies ?? new BuilderMovies(this, System.World.System<VillageSystem>());
        w.Section("SettlersConstructor", 0);
        w.Unique(ConstructionShip);
        m.GoToConstructionPlace.Save(w);
        m.ConstructBuilding.Save(w);
        w.Unique(Site);
        if (System.World.TryGetSystem<NavySystem>(out var navy) && navy.ExistingShipMovieOf(this) is { } ship) ship.Save(w);
        else ConstructShip.WriteFresh(w);
        SaveBase(w);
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
        LoadBase(r);
        if (ConstructShip.IsFresh(ship)) return;
        if (System.World.TryGetSystem<NavySystem>(out var navy)) navy.ShipMovieForLoad(this).Restore(ship);
        else load.Warn($"{this}: a ship construction in progress, but the mod set has no navy");
    }

    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Int64(ConstructionShip.Value);
        w.Int64(Site.Value);
        System.ConstructorJobs?.WriteMovies(this, w);
        WriteBaseUntagged(w);
    }
}
