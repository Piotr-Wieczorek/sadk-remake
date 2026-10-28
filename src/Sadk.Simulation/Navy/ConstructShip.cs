using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// <c>NMovie::ConstructShip</c> (<c>Start</c> S 0077d5d0 shared with <c>ConstructBuilding</c>: step 7 only; <c>Update</c> S 0077d6c0,
/// read 2026-10-16; navy.md §3.3 step 4): step 7, the decision: a paused site finishes the movie; an empty site stock →
/// <see cref="BeNervous"/> (0x0d); else one unit of the first good of <c>frameCost ++ cost</c> taken from the site stock, made a
/// package in the builder's hands and carried to the hull's build cell (step 2). Step 2 done → the drop (0x13: the package is put
/// down where no flag is, so it goes). 0x13 done → <see cref="ShipConstruct"/> (10). 10 done → back to the site's flag cell (0x18).
/// 0x18 done: work left → step 7 next tick; none → the owner's <c>!Ship constructed</c> (kind 6, the ship's name key, at the
/// ship's cell), finished. 0x0d done → the decision in the same update.
/// </summary>
public sealed class ConstructShip : MoviePackage
{
    readonly Constructor builder;
    readonly NavySystem navy;
    readonly MoveToPosition moveToPosition;
    readonly Drop drop;

    internal ConstructShip(Constructor builder, NavySystem navy, VillageSystem village, ICarryWorld carry, HandlingTimes times) : base(builder)
    {
        this.builder = builder;
        this.navy = navy;
        moveToPosition = new MoveToPosition(builder);
        drop = new Drop(builder, carry, times);
        ShipConstruct = new ShipConstruct(builder, navy);
        BeNervous = new BeNervous(builder, village);
    }

    /// <summary>
    /// +0x4c: the hammering (step 10).
    /// </summary>
    public ShipConstruct ShipConstruct { get; }

    /// <summary>
    /// +0x0c: the idle walk without material (step 0x0d).
    /// </summary>
    public BeNervous BeNervous { get; }

    /// <inheritdoc/>
    public override bool Start()
    {
        CurrentStep = MovieSteps.Search;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var site = navy.Village?.ById(builder.Site);
        var ship = navy.ShipById(builder.ConstructionShip);
        switch (CurrentStep)
        {
            case MovieSteps.WalkToWorkingPlace:
                if (moveToPosition.Update()) StartStep(drop, MovieSteps.Drop);
                return false;
            case MovieSteps.Drop:
                if (drop.Update()) StartStep(ShipConstruct, MovieSteps.Work);
                return false;
            case MovieSteps.Work:
                if (ShipConstruct.Update() && site is not null)
                    StartStep(moveToPosition, MovieSteps.PackageSpecific, MapGrid.Of(navy.Village!.EntranceFlagCell(site)));
                return false;
            case MovieSteps.PackageSpecific:
                if (!moveToPosition.Update()) return false;
                if (ship is not null && HasRemainingWork(ship))
                {
                    CurrentStep = MovieSteps.Search;
                    return false;
                }
                if (ship is not null)
                {
                    navy.World.Emit(new MessagePosted(builder.Player, "!Ship constructed", NavySystem.ShipMessageType, ship.Cell) { Args = new[] { navy.ShipNameKey(ship) } });
                    navy.World.Emit(new ShipCompleted(ship.Id, ship.Owner, ship.Cell));
                }
                return true;
            case MovieSteps.BeNervous:
                if (!BeNervous.Update()) return false;
                CurrentStep = MovieSteps.Search;
                break;
            case MovieSteps.Search:
                break;
            default:
                return false;
        }
        if (site is null) return true;
        var stock = site.EffectiveConstruction;
        if (stock.Paused) return true;
        if (stock.Stock.EntryCount == 0)
        {
            StartStep(BeNervous, MovieSteps.BeNervous);
            return false;
        }
        var type = site.Definition.Construction;
        // GoodAmountList_AddList S 00552bb0: the first good of frameCost ++ cost is the first of frameCost, else of cost
        var first = type.FrameCost.Count > 0 ? type.FrameCost[0] : type.Cost.Count > 0 ? type.Cost[0] : null;
        if (first is not null && GoodLists.GoodOf(first) is { } good)
        {
            stock.Stock.RemoveOne(good);
            if (navy.Transport is { } t) t.CreateCarriedPackage(builder, good);
        }
        StartStep(moveToPosition, MovieSteps.WalkToWorkingPlace, MapGrid.Of(ship?.BuildCell ?? builder.Cell));
        return false;
    }

    static bool HasRemainingWork(Ship s) => s.RemainingMain > 0f || s.RemainingFrame > 0f;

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
