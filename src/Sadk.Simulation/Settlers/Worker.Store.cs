using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The worker's serialisation: its save record, its load, its checksum record (<see cref="WriteUntagged"/>) and its
/// part of the state hash, in one place; the base's are <see cref="Settler"/>'s (Settler.Store.cs).
/// </para>
/// </remarks>
public partial class Worker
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
        var m = Movies ?? new WorkerMovies(this, village.WorkerJobs, village, carry, MilitaryForSave);
        gatherers = m.Gatherers ?? new GathererMovies(this, village, carry!);
        bringOut = m.BringGoodOut ?? new BringGoodOut(this, carry!, System.Buildings, village.WorkerJobs, HandlingTimes.From(System.Config),
            GathererMovies.NewLeaveBuilding(this, village).Leave);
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
        WriteClassRecord(w, lastWorkTick: true);
        SaveDerived(w, typeof(Worker));
        SaveBase(w);
    }

    // the class part of Worker::Store; the checksum's (StoreUntagged) leaves out lastWorkTick. A worker that has not made its
    // movies yet writes the world's fresh records of them (FreshMovieRecords) instead of making movies for the write.
    void WriteClassRecord(SaveWriter w, bool lastWorkTick)
    {
        w.Section("SettlersWorker", 3);
        w.Unique(WorkplaceBuilding);
        GoToWorkingPlace.Save(w);
        if (Movies is null) System.FreshMovies.WorkerHead.Write(w, this, static (s, worker) => worker.WriteMoviesHead(s));
        else WriteMoviesHead(w);
        if (lastWorkTick) w.UInt32(LastWorkTick);
        if (Movies is null) System.FreshMovies.WorkerTail.Write(w, this, static (s, worker) => worker.WriteMoviesTail(s));
        else WriteMoviesTail(w);
    }

    // the movies before lastWorkTick: GoMining .. GoHunting
    void WriteMoviesHead(SaveWriter w)
    {
        var m = MoviesForSave(out var g, out var bringOut);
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
    }

    // the movies after lastWorkTick: IdleOutside .. GoDigging
    void WriteMoviesTail(SaveWriter w)
    {
        var m = MoviesForSave(out var g, out _);
        m.IdleOutside.Save(w, IdleWalkTags.IdleOutside);
        m.ReturnFromIdle.Save(w, IdleWalkTags.ReturnFromIdle);
        m.Rest.Save(w);
        g.GoDigging.Save(w);
    }

    /// <summary>
    /// <c>Worker::Load</c>: version 1 added <c>lastWorkTick</c>, <c>IdleOutside</c> and <c>ReturnFromIdle</c>, 2 <c>Rest</c>,
    /// 3 <c>GoDigging</c>; the load takes the current version. The movies are made as the village makes them at first use.
    /// </summary>
    internal override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("SettlersWorker", 3);
        var village = VillageForSave;
        Movies ??= new WorkerMovies(this, village.WorkerJobs, village, CarryForSave, MilitaryForSave);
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
        LoadDerived(r, load, typeof(Worker));
        LoadBase(r);
    }

    /// <summary>
    /// <c>Worker::PostLoad</c> S 0065cac0: the dig cell's reservation again.
    /// </summary>
    internal override void PostLoad(SaveLoad load) => Movies?.Gatherers?.GoDigging.RestoreDigReservation();

    /// <summary>
    /// <c>Worker::StoreUntagged</c> S 0065cb00: the class part of <see cref="SaveRecord"/> through the checksum's stream
    /// (<see cref="ChecksumWriter.Record{T}"/>: no tags), <c>lastWorkTick</c> left out, then the base.
    /// </summary>
    public override void WriteUntagged(ChecksumWriter w)
    {
        w.Record(this, static (s, worker) => worker.WriteClassRecord(s, lastWorkTick: false));
        WriteDerivedChecksum(w, typeof(Worker));
        WriteBaseUntagged(w);
    }

    /// <summary>
    /// The base's state, then what the save keeps of the worker beyond the checksum's record: <c>lastWorkTick</c>.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        base.WriteState(w);
        w.UInt32(LastWorkTick);
    }
}
