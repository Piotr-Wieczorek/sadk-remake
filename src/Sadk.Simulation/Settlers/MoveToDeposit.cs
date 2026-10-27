using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::MoveToDeposit</c> (<c>Start</c> S 00777990, <c>Update</c> S 007778f0): <c>Start</c> needs a linked deposit, walks
/// to its cell (<c>MoveToCell(cell, false)</c>) and, when that started or the worker already stands there, sets stop distance
/// 1; state 0. <c>Update</c>, once the movement is not busy: state 0 — the stop distance cleared, then set to the deposit
/// type's <c>elevationSize</c> (<c>DepositProperty +0x50</c>, read through <c>deposit +0x1c</c>) and a fine walk to the
/// deposit's fine position, state 1; state 1 — the stop distance cleared, finished.
/// </summary>
public sealed partial class MoveToDeposit(Worker worker, VillageSystem village) : Movie(worker)
{
    /// <summary>
    /// <c>+0x08</c>: 0 walking to the cell, 1 walking to the fine position.
    /// </summary>
    public int State { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        if (village.GathererJobs.LinkedDeposit(worker) is not { } d) return false;
        var m = Owner.Movement;
        bool started = m.MoveToCell(MapGrid.Of(d.Cell), false);
        if (started) m.SetStopDistance(1);
        State = 0;
        return started;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var m = Owner.Movement;
        if (m.IsBusy) return false;
        m.ClearStopDistance();
        if (State != 0) return true;
        // [known] the original dereferences null here (S 007778f0, Generic_GetDword18 of building+0x50) when a reserved deposit
        // is destroyed during the walk: Lua map_killDeposits S 005afc80 / KillDepositAt S 00540e60 (MarkDepleted S 00542de0, no
        // reservation test; removed at depletedTicks 20 by S 00540340), or a chest placed on the cell (S 0052d110 ->
        // RemoveResourceAt S 0053f790); Deposit::dtor S 005430a0 clears the building's reference (VillageLink_UnlinkDeposit
        // S 0053c530). Only the TTL expiry (Deposit::Update S 005431a0) respects the reservation. [deviation: crash] S 007778f0:
        // the remake ends the walk.
        if (village.GathererJobs.LinkedDeposit(worker) is not { } d) return true;
        m.SetStopDistance(d.Definition?.ElevationSize ?? 0);
        m.MoveToFinePos(MapGrid.Of(d.FinePos));
        State = 1;
        return false;
    }

    /// <summary>
    /// <c>MoveToDeposit::Store</c> S 00778560: the tag <c>Movie MoveToDeposit</c> v0, int state.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie MoveToDeposit", 0);
        w.Int32(State);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie MoveToDeposit", 0);
        State = r.Int32();
    }
}
