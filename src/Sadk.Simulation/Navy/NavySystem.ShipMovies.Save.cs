using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

public sealed partial class ShipConstruct
{
    /// <summary>
    /// <c>ShipConstruct::Store</c> S 0077f910: the tag <c>Movie ShipConstruct</c> v0, int strokes left, float work per stroke.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie ShipConstruct", 0);
        w.Int32(StrokesLeft);
        w.Single(WorkPerStroke);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie ShipConstruct", 0);
        StrokesLeft = r.Int32();
        WorkPerStroke = r.Single();
    }

    internal void Restore(int strokesLeft, float workPerStroke)
    {
        StrokesLeft = strokesLeft;
        WorkPerStroke = workPerStroke;
    }
}

public sealed partial class ConstructShip
{
    /// <summary>
    /// <c>ConstructShip::Store</c> S 0077d5e0: the tag <c>Movie ConstructShip</c> v0, <c>BeNervous</c>,
    /// <c>LeaveBuilding</c> (the remake's ship builder never leaves a building with it: written as never started),
    /// <c>MoveToPosition</c> (nothing), <c>Drop</c>, <c>ShipConstruct</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie ConstructShip", 0);
        BeNervous.Save(w);
        WriteFreshLeaveBuilding(w);
        drop.Save(w);
        ShipConstruct.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie ConstructShip", 0);
        BeNervous.Load(r);
        SkipLeaveBuilding(r);
        drop.Load(r);
        ShipConstruct.Load(r);
        LoadStep(r);
    }

    /// <summary>
    /// A <c>LeaveBuilding</c> that never started: its tag, a fresh <c>LeaveBuildingFromIdle</c>, step 0.
    /// </summary>
    internal static void WriteFreshLeaveBuilding(SaveWriter w)
    {
        w.Section("Movie LeaveBuilding", 0);
        IdleWalkTags.SaveFresh(w, IdleWalkTags.LeaveBuildingFromIdle);
        w.Int32(0);
    }

    internal static void SkipLeaveBuilding(SaveReader r)
    {
        r.Section("Movie LeaveBuilding", 0);
        IdleWalkTags.LoadFresh(r, IdleWalkTags.LeaveBuildingFromIdle);
        r.Int32();
    }

    /// <summary>
    /// The record of a builder that has no ship movie (never sent to a ship site, or a world without the navy).
    /// </summary>
    internal static void WriteFresh(SaveWriter w)
    {
        w.Section("Movie ConstructShip", 0);
        w.Section("Movie BeNervous", 0);
        w.Int32(0);
        WriteFreshLeaveBuilding(w);
        w.Section("Movie Drop", 0);
        w.Int32(0);
        w.Section("Movie ShipConstruct", 0);
        w.Int32(0);
        w.Single(0f);
        w.Int32(0);
    }

    /// <summary>
    /// The record's values (nervous state, drop phase, strokes left, work per stroke, step), to make the movie only for a
    /// builder whose record is not the fresh one.
    /// </summary>
    internal static (int Nervous, int Drop, int Strokes, float Work, int Step) ReadRecord(SaveReader r)
    {
        r.Section("Movie ConstructShip", 0);
        r.Section("Movie BeNervous", 0);
        int nervous = r.Int32();
        SkipLeaveBuilding(r);
        r.Section("Movie Drop", 0);
        int drop = Math.Min(r.Int32(), 1);
        r.Section("Movie ShipConstruct", 0);
        int strokes = r.Int32();
        float work = r.Single();
        return (nervous, drop, strokes, work, r.Int32());
    }

    internal static bool IsFresh((int Nervous, int Drop, int Strokes, float Work, int Step) v) =>
        v.Nervous == 0 && v.Drop == 0 && v.Strokes == 0 && BitConverter.SingleToUInt32Bits(v.Work) == 0 && v.Step == 0;

    internal void Restore((int Nervous, int Drop, int Strokes, float Work, int Step) v)
    {
        BeNervous.RestoreState(v.Nervous);
        drop.RestorePhase(v.Drop);
        ShipConstruct.Restore(v.Strokes, v.Work);
        CurrentStep = v.Step;
    }
}

public sealed partial class NavySystem
{
    /// <summary>
    /// The builder's ship movie when it has one (made at first use, <see cref="MovieOf"/>), for the builder's save record.
    /// </summary>
    internal ConstructShip? ExistingShipMovieOf(Constructor builder) => shipMovies.GetValueOrDefault(builder.Id);

    /// <summary>
    /// The builder's ship movie for a load (made as at first use; the settler system reads its record into it).
    /// </summary>
    internal ConstructShip ShipMovieForLoad(Constructor builder) => MovieOf(builder);
}
