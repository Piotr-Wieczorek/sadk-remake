using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

public sealed partial class Worker
{
    VillageSystem VillageForSave => System.World.System<VillageSystem>();

    /// <summary>
    /// The base's announcement, then the workplace (<see cref="WorkplaceChanged"/>), as the presentation saw it linked in play.
    /// </summary>
    internal override void AnnounceLoaded()
    {
        base.AnnounceLoaded();
        if (WorkplaceBuilding.IsValid) System.Emit(new WorkplaceChanged(Id, WorkplaceBuilding));
    }

    ICarryWorld? CarryForSave => System.World.TryGetSystem<TransportSystem>(out var t) ? t.Carry : null;

    MilitarySystem? MilitaryForSave => System.World.TryGetSystem<MilitarySystem>(out var m) ? m : null;

    // the job movies as they are, or as the village would make them at first use (a worker that never worked writes them as
    // never started; nothing of the simulation tells the two apart)
    WorkerMovies MoviesForSave(out GathererMovies gatherers, out BringGoodOut bringOut)
    {
        var village = VillageForSave;
        var carry = CarryForSave;
        var m = Movies ?? new WorkerMovies(this, village, carry, MilitaryForSave);
        gatherers = m.Gatherers ?? new GathererMovies(this, village, carry!);
        bringOut = m.BringGoodOut ?? new BringGoodOut(this, carry!, System.Buildings, village, HandlingTimes.From(System.Config), LeaveBuilding);
        return m;
    }

    /// <summary>
    /// <c>Worker::Store</c> S 0065c800: the tag <c>SettlersWorker</c> v3, the workplace reference, the movies
    /// <c>GoToWorkingPlace</c>, <c>GoMining</c>, <c>GoFishing</c>, <c>BringGoodHome</c>, <c>BringGoodOut</c>,
    /// <c>ReturnHome</c>, <c>GoAfforest</c>, <c>ProduceGood</c> and <c>SearchCatapultTarget</c> (nothing),
    /// <c>CatapultAttack</c>, <c>GoHunting</c>, uint <c>lastWorkTick</c>, <c>IdleOutside</c>, <c>ReturnFromIdle</c>,
    /// <c>Rest</c>, <c>GoDigging</c>, then the base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        var m = MoviesForSave(out var g, out var bringOut);
        w.Section("SettlersWorker", 3);
        w.Unique(WorkplaceBuilding);
        GoToWorkingPlace.Save(w);
        g.GoMining.Save(w);
        g.GoFishing.Save(w);
        g.BringGoodHome.Save(w);
        bringOut.Save(w);
        g.ReturnHome.Save(w);
        g.GoAfforest.Save(w);
        if (m.CatapultAttack is { } catapult) catapult.Save(w);
        else
        {
            w.Section("Movie CatapultAttack", 0);
            w.Int32(0);
        }
        g.GoHunting.Save(w);
        w.UInt32(LastWorkTick);
        m.IdleOutside.Save(w, IdleWalkTags.IdleOutside);
        m.ReturnFromIdle.Save(w, IdleWalkTags.ReturnFromIdle);
        m.Rest.Save(w);
        g.GoDigging.Save(w);
        SaveBase(w);
    }

    /// <summary>
    /// <c>Worker::Load</c>: version 1 added <c>lastWorkTick</c>, <c>IdleOutside</c> and <c>ReturnFromIdle</c>, 2 <c>Rest</c>,
    /// 3 <c>GoDigging</c>; the load takes the current version. The movies are made as the village makes them at first use.
    /// </summary>
    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersWorker", 3);
        var village = VillageForSave;
        Movies ??= new WorkerMovies(this, village, CarryForSave, MilitaryForSave);
        var m = MoviesForSave(out var g, out var bringOut);
        WorkplaceBuilding = r.Unique();
        GoToWorkingPlace.Load(r);
        g.GoMining.Load(r);
        g.GoFishing.Load(r);
        g.BringGoodHome.Load(r);
        bringOut.Load(r);
        g.ReturnHome.Load(r);
        g.GoAfforest.Load(r);
        if (m.CatapultAttack is { } catapult) catapult.Load(r);
        else
        {
            r.Section("Movie CatapultAttack", 0);
            r.Int32();
        }
        g.GoHunting.Load(r);
        LastWorkTick = r.UInt32();
        m.IdleOutside.Load(r, IdleWalkTags.IdleOutside);
        m.ReturnFromIdle.Load(r, IdleWalkTags.ReturnFromIdle);
        m.Rest.Load(r);
        g.GoDigging.Load(r);
        LoadBase(r);
    }

    /// <summary>
    /// <c>Worker::PostLoad</c> S 0065cac0: the dig cell's reservation again.
    /// </summary>
    internal override void PostLoad(SaveLoad load) => Movies?.Gatherers?.GoDigging.RestoreDigReservation();
}

public sealed partial class Carrier
{
    /// <summary>
    /// <c>Carrier::Store</c> S 0065a840: the tag <c>SettlersCarrier</c> v1, its own <c>LeaveBuilding</c>, the job movies
    /// (<see cref="CarrierMovies"/>, kept by the transport; never started when it has none yet), byte
    /// <c>notYetOnStreet</c>, the reserved package and the sending building references, then the base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        var transport = System.World.System<TransportSystem>();
        w.Section("SettlersCarrier", 1);
        OwnLeaveBuilding.Save(w);
        (transport.ExistingMoviesOf(this) ?? new CarrierMovies(this, transport, System.Buildings, HandlingTimes.From(System.Config))).Save(w);
        w.Bool(NotYetOnStreet);
        w.Unique(ReservedPackage);
        w.Unique(SendingBuilding);
        SaveBase(w);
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
        LoadBase(r);
        transport.AdoptLoadedMovies(this, movies);
    }
}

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
}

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
}

public sealed partial class Npc
{
    /// <summary>
    /// <c>NPC::Store</c> S 0065dc60: the tag <c>SettlersNPC</c> v0, the target cell, the target vertex, byte active, then the
    /// base.
    /// </summary>
    internal override void SaveRecord(SaveWriter w)
    {
        w.Section("SettlersNPC", 0);
        w.Cell(TargetCell);
        w.Fine(TargetFine);
        w.Bool(ActiveFlag);
        SaveBase(w);
    }

    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersNPC", 0);
        TargetCell = r.Cell();
        TargetFine = r.Fine();
        ActiveFlag = r.Bool();
        LoadBase(r);
    }
}
