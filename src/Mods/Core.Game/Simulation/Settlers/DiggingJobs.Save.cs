using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class SearchScholarDiggingPosition
{
    /// <summary>
    /// <c>SearchScholarDiggingPosition::Store</c> S 00778120: the tag <c>Movie SearchScholarDiggingPosition</c> v0, the result
    /// cell. The candidate list is scratch.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie SearchScholarDiggingPosition", 0);
        w.Cell(Result);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie SearchScholarDiggingPosition", 0);
        Result = r.Cell();
    }
}

public sealed partial class GoDigging
{
    /// <summary>
    /// <c>GoDigging::Store</c> S 0077af60: the tag <c>MovieGoDigging</c> v0, the dig cell, <c>SearchScholarDiggingPosition</c>,
    /// <c>MoveToPosition</c> and <c>DigForResources</c> (nothing), <c>LeaveBuilding</c>, int digs remaining, the step. The
    /// dig cell's reservation in the map's object layer 4 is not stored: <see cref="RestoreDigReservation"/> sets it again in
    /// the post-load (<c>Worker::PostLoad</c> S 0065cac0, <c>RestoreDigReservation</c> S 0077b1d0).
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("MovieGoDigging", 0);
        w.Cell(DigCell);
        Search.Save(w);
        LeaveBuilding.Save(w);
        w.Int32(DigsRemaining);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("MovieGoDigging", 0);
        DigCell = r.Cell();
        Search.Load(r);
        LeaveBuilding.Load(r);
        DigsRemaining = r.Int32();
        LoadStep(r);
    }

    /// <summary>
    /// The post-load's reservation of the dig cell (map object layer 4 holds the settler's id).
    /// </summary>
    internal void RestoreDigReservation() => Reserve(DigCell);
}
