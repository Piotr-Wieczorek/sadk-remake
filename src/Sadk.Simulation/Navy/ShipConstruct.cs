using Core.Game.Logic;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// <c>NMovie::ShipConstruct</c> (<c>Start</c> S 0077fa30, <c>Update</c> S 0077f9c0; read 2026-10-16; navy.md §3.3 step d): the hammering
/// at the hull. <c>Start</c>: <c>strokes = trunc(constructTime)</c> of the ship configuration (the type of the ship under
/// construction, <see cref="Ship.Type"/>; the base type without one), <c>workPerStroke = 1 / (n ·
/// constructTime)</c> with <c>n</c> the total count of the site type's frame list while the ship's frame work is not done
/// (<c>1 − remaining &lt; 1</c>), else of its main list. <c>Update</c>, every tick: while strokes are left the hammer animation (kind 4
/// for <c>constructTime</c>) restarts when it ran out, one stroke and one portion of work; at none left one more portion, finished.
/// </summary>
public sealed class ShipConstruct(Constructor owner, NavySystem navy) : Movie(owner)
{
    /// <summary>
    /// +0x08.
    /// </summary>
    public int StrokesLeft { get; private set; }

    /// <summary>
    /// +0x0c, float32.
    /// </summary>
    public float WorkPerStroke { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        var building = navy.ShipById(owner.ConstructionShip);
        float constructTime = (building?.Type ?? navy.BaseType).Values.ConstructTime;
        StrokesLeft = (int)constructTime;
        if (building is not { } ship || navy.Village?.ById(owner.Site) is not { } site) return true;
        var type = site.Definition.Construction;
        int n = 1f - ship.RemainingFrame < 1f ? GoodLists.TotalUnits(type.FrameCost) : GoodLists.TotalUnits(type.Cost);
        WorkPerStroke = ComputeWorkPerStroke(n, constructTime);
        return true;
    }

    /// <summary>
    /// <c>ShipConstruct::Start</c> S 0077fa30: <c>workPerStroke = 1 / (units × constructTime)</c> in float32. A list without
    /// units or a construction time of 0 (a mod's data; a negative time is refused when the data loads) is built by one
    /// stroke: an infinite share, the original's quotient made explicit (<see cref="Shipyards.AddWork"/> clamps the
    /// remaining to 0).
    /// </summary>
    public static float ComputeWorkPerStroke(int units, float constructTime) =>
        units > 0 && constructTime > 0f ? 1f / (units * constructTime) : float.PositiveInfinity;

    /// <inheritdoc/>
    public override bool Update()
    {
        var ship = navy.ShipById(owner.ConstructionShip);
        if (StrokesLeft > 0)
        {
            if (Owner.Timer.RanOut) Owner.Timer.Start(ActionKinds.Work, (ship?.Type ?? navy.BaseType).Values.ConstructTime);
            StrokesLeft--;
            if (ship is not null) Shipyards.AddWork(ship, WorkPerStroke);
            return false;
        }
        if (ship is not null) Shipyards.AddWork(ship, WorkPerStroke);
        return true;
    }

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
