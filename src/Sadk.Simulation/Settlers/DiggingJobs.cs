using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// <c>NMovie::SearchScholarDiggingPosition</c> (<c>Start</c> S 007794b0, <c>Update</c> the constant true): the flood fill of
/// <see cref="ResourceSystem.FindDigPlace"/> from the owner's target cell (virtual slot 11: a worker's workplace flag, a
/// specialist's target flag) within 5 cells; when it stopped with a candidate, <b>one draw</b> <c>rnd % count</c> picks it.
/// The result is (−1, −1) otherwise; the start succeeds with a result.
/// </summary>
/// <remarks>
/// <para>
/// The scholars' digging (settlers-jobs.md §3.5.5 GoDigging, §3.10; map-resources.md §3.8 "Geologist"), read in Ghidra
/// 2026-10-16: the scholar hut's worker (working mode 11: Worker::TryStartDiggingJob S 0065cd10, UpdateDiggingJob S 0065ccc0)
/// and the Specialist sent to a flag (Specialist::Update S 0065eec0). Both run GoDigging: up to ten digs, each a search for a
/// diggable cell near the settler's target, a walk there, an 80-tick dig and a resource sign.
/// </para>
/// </remarks>
public sealed partial class SearchScholarDiggingPosition(Settler owner) : Movie(owner)
{
    readonly List<MapPos> candidates = new();

    /// <summary>
    /// The search radius S 007794b0 passes (an executable constant).
    /// </summary>
    public static int Radius => 5;

    /// <summary>
    /// <c>+0x08</c>: the cell found, (−1, −1) none.
    /// </summary>
    public MapPos Result { get; private set; } = MapPos.None;

    /// <inheritdoc/>
    public override bool Start()
    {
        Result = MapPos.None;
        candidates.Clear();
        var s = (Settler)Owner;
        var world = s.System.World;
        if (world.System<ResourceSystem>().FindDigPlace(s.WorkingPlaceCell, Radius, s.Player, candidates) && candidates.Count > 0)
            Result = candidates[(int)(world.Random.Next() % (uint)candidates.Count)];
        return Result.X != -1;
    }

    /// <inheritdoc/>
    public override bool Update() => true;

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

/// <summary>
/// <c>NMovie::DigForResources</c> (<c>Start</c> S 0077e840, <c>Update</c> S 0077e820): the dig animation for 80 ticks, kind 4
/// when the settler's cell has the buildable bit (0x200) or holds a ground resource, else kind 5; finished when it runs out.
/// </summary>
public sealed class DigForResources(Settler owner) : Movie(owner)
{
    /// <summary>
    /// The dig's duration (<c>80.0f</c> at S 0077e840).
    /// </summary>
    public static float Duration => 80.0f;

    /// <inheritdoc/>
    public override bool Start()
    {
        var map = ((Settler)Owner).System.World.System<MapSystem>();
        var cell = MapGrid.Of(Owner.Movement.Cell);
        bool something = map.HasBits(cell, GridBits.Buildable) || map.ResourceAt(cell).Type != -1;
        Owner.Timer.Start(something ? ActionKinds.Work : ActionKinds.AlternativeWork, Duration);
        return true;
    }

    /// <inheritdoc/>
    public override bool Update() => Owner.Timer.RanOut;
}

/// <summary>
/// <c>NMovie::GoDigging</c> (<c>Start</c> S 0077b170, <c>Update</c> S 0077b4b0; Store S 0077af60). <c>Start</c>: ten digs left,
/// step 7 <c>SearchScholarDiggingPosition</c>; with a cell it is reserved (object layer 4, the settler's id) and becomes the dig
/// cell. 7 → a worker on its workplace's work cell leaves the building first (<c>LeaveBuilding</c>, step 1), any other walks to
/// the dig cell (<c>MoveToPosition</c>, 9) → <c>DigForResources</c> (10) → the sign for what the cell holds and the
/// <c>!Found Resource</c> message (<c>PlaceResourceSignAndNotify</c> S 0077b2f0), the cell released, one dig less (none left
/// for a worker whose workplace's production is off); with digs left the search runs again and its cell is reserved; the movie
/// ends when no digs remain or a search fails.
/// </summary>
public sealed partial class GoDigging : MoviePackage
{
    readonly Settler settler;
    readonly IdleWalk? leaveFromIdle;

    internal GoDigging(Settler settler, LeaveBuilding leaveBuilding, IdleWalk? leaveFromIdle) : base(settler)
    {
        this.settler = settler;
        this.leaveFromIdle = leaveFromIdle;
        Search = new SearchScholarDiggingPosition(settler);
        MoveToPosition = new MoveToPosition(settler);
        DigForResources = new DigForResources(settler);
        LeaveBuilding = leaveBuilding;
    }

    /// <summary>
    /// The number of digs a start allows (S 0077b170).
    /// </summary>
    public static int Digs => 10;

    /// <summary>
    /// The distance below which a find refreshes a listed <c>!Found Resource</c> message of the same good instead of adding
    /// one: the <c>maxDist</c> 7 that <c>PlaceResourceSignAndNotify</c> S 0077b2f0 pushes at 0077b430 for
    /// <c>PlayerMessages_FindNearWithArgForPlayer</c> S 005c01f0 (<see cref="MessagePosted.RefreshDistance"/>).
    /// </summary>
    public static int FoundResourceMessageDistance => 7;

    /// <summary>
    /// <c>+0x0c</c>: the reserved dig cell, (−1, −1) none.
    /// </summary>
    public MapPos DigCell { get; private set; } = MapPos.None;

    /// <summary>
    /// <c>+0x14</c>.
    /// </summary>
    public SearchScholarDiggingPosition Search { get; }

    /// <summary>
    /// The walk to the dig cell.
    /// </summary>
    public MoveToPosition MoveToPosition { get; }

    /// <summary>
    /// The dig.
    /// </summary>
    public DigForResources DigForResources { get; }

    /// <summary>
    /// Leaving the building (a worker on its work cell).
    /// </summary>
    public LeaveBuilding LeaveBuilding { get; }

    /// <summary>
    /// The digs left.
    /// </summary>
    public int DigsRemaining { get; private set; }

    /// <summary>
    /// <c>GoDigging::StartSearchPosition</c> S 0077b040: the search's start alone, the precondition of the scholar hut's job
    /// (<c>TryStartDiggingJob</c> S 0065cd10).
    /// </summary>
    public bool StartSearchPosition() => Search.Start();

    /// <inheritdoc/>
    public override bool Start()
    {
        DigsRemaining = Digs;
        if (!StartStep(Search, MovieSteps.Search)) return false;
        Reserve(Search.Result);
        DigCell = Search.Result;
        return true;
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        switch (CurrentStep)
        {
            case MovieSteps.LeaveFromIdleSpot:
                if (LeaveBuilding.Update())
                {
                    StartStep(MoveToPosition, MovieSteps.MoveToTarget, MapGrid.Of(DigCell));
                    return false;
                }
                break;
            case MovieSteps.Search:
                if (Search.Update())
                {
                    if (settler is Worker w && w.System.WorkerJobs is { } jobs && w.Cell == jobs.WorkCell(w))
                    {
                        StartStep(LeaveBuilding, MovieSteps.LeaveFromIdleSpot);
                        return false;
                    }
                    StartStep(MoveToPosition, MovieSteps.MoveToTarget, MapGrid.Of(DigCell));
                }
                break;
            case MovieSteps.MoveToTarget:
                if (MoveToPosition.Update())
                {
                    StartStep(DigForResources, MovieSteps.Work);
                    return false;
                }
                break;
            case MovieSteps.Work:
                if (DigForResources.Update())
                {
                    PlaceResourceSignAndNotify();
                    ReleaseDigPosition();
                    DigsRemaining--;
                    if (settler is Worker { WorkplaceBuilding.IsValid: true } worker
                        && worker.System.World.System<VillageSystem>().ById(worker.WorkplaceBuilding) is { Production.Enabled: false })
                        DigsRemaining = 0;
                    bool again = DigsRemaining > 0 && StartStep(Search, MovieSteps.Search);
                    if (again) SetDigPosition(Search.Result);
                    return !again;
                }
                break;
        }
        return false;
    }

    // MapModifier::SetDigReservationAtCell S 006738c0: object layer 4 holds the settler's id
    void Reserve(MapPos cell)
    {
        if (cell.X != -1) settler.System.World.System<MapSystem>().SetObject(cell, CellLayer.DigReservation, settler.Id);
    }

    /// <summary>
    /// <c>GoDigging::SetDigPosition</c> S 0077b0f0: the cell reserved and kept as the dig cell.
    /// </summary>
    void SetDigPosition(MapPos cell)
    {
        Reserve(cell);
        DigCell = cell;
    }

    /// <summary>
    /// <c>GoDigging::ReleaseDigPosition</c> S 0077b130 (also the worker's and the specialist's virtual slot 14): the reservation
    /// of the dig cell cleared, the dig cell (−1, −1).
    /// </summary>
    public void ReleaseDigPosition()
    {
        if (DigCell.X != -1) settler.System.World.System<MapSystem>().ClearObject(DigCell, CellLayer.DigReservation);
        DigCell = MapPos.None;
    }

    /// <summary>
    /// <c>GoDigging::PlaceResourceSignAndNotify</c> S 0077b2f0 at the settler's logic cell (movement <c>+0x128</c>): the ground
    /// resource <c>{amount, good}</c>, 1000 counting as 7; a cell with the buildable bit (0x200) reports the good that is
    /// <see cref="Logic.GoodRulesDef.FoundOnBuildableGround"/> (the original's literal <c>water</c>) with amount 1; the sign
    /// doodad of the sign table for the pair (<c>SignDoodadTable::GetDoodadId</c> S 00556d70) is added at the cell's sample
    /// vertex (<c>AddDoodadAtCell</c> S 00545150). For a good, the settler's player is told <c>!Found Resource</c> (type 2, the
    /// good's name as the argument, the cell) with <see cref="FoundResourceMessageDistance"/>: a listed message of the same
    /// good whose cell lies less than 7 cells from this one only gets its time reset to 600
    /// (<c>PlayerMessages_FindNearWithArgForPlayer</c> S 005c01f0, <c>Timer_ResetTo600AndRegister</c> S 005c0230), otherwise
    /// a message is added (<c>PlayerMessages_SendToPlayer</c> S 005c00e0). So the finds of one deposit raise one message, as
    /// long as each lies within 6 cells of the first find's message (a refresh keeps the message's cell) and that message is
    /// still listed; the message list is the presentation's (<see cref="MessagePosted"/>), so this changes no simulation state.
    /// <para>
    /// [deviation: crash] S 00556d70, S 00556cb0: a good without a sign list, or an amount below its list's first threshold,
    /// gets no sign.
    /// [known] No sign list: <c>SignDoodadTable::GetDoodadId</c> S 00556d70 reaches <c>end()</c> and calls
    /// <c>_invalid_parameter_noinfo</c> S 006f2702 → <c>_invalid_parameter</c> S 006f26de → <c>__invoke_watson</c> (no handler
    /// is installed: only the CRT init <c>__initp_heap_handler</c> at 006f25dc writes 0088f5c0), so the process terminates. An
    /// amount below the first threshold: <c>Props_SignDoodadList_LookupByAmount</c> S 00556cb0 gives −1, which goes through
    /// <c>AddDoodadAtCell</c> S 00545150 → <c>AddDoodadAtFinePos</c> S 00544e00 → <c>Object::ctor_AtFinePos</c> S 00545370 into
    /// <c>PropertiesDb::GetDoodadProperty</c> S 00547620: the same termination, since the shipped doodad table
    /// (<c>doodads.lua</c>) has no id −1 (<c>ffffffff</c>).
    /// </para>
    /// </summary>
    void PlaceResourceSignAndNotify()
    {
        var world = settler.System.World;
        var map = world.System<MapSystem>();
        var cell = MapGrid.Of(Owner.Movement.Cell);
        var r = map.ResourceAt(cell);
        int good = r.Type, amount = r.Amount == GroundResources.Unlimited ? GroundResources.Cap : r.Amount;
        if (map.HasBits(cell, GridBits.Buildable) && FoundOnBuildableGround(world) is { } found)
        {
            good = found;
            amount = 1;
        }
        var registry = world.Registry;
        GoodDef? def = null;
        if (good != -1 && registry is not null && registry.TryGetById(BaseKinds.Good, good, out var entry)) def = entry.Definition as GoodDef;
        if (world.Config<SignTableDef>(BaseKinds.SignTableKey) is { } table
            && HasSigns(table, good == -1 ? null : def) && table.Lookup(good == -1 ? null : def, amount)?.Entry is { } sign)
            world.System<DoodadSystem>().AddAtCell(sign, cell);
        if (good != -1)
            world.Emit(new MessagePosted(settler.Player, "!Found Resource", 2, cell)
            {
                Args = new[] { def?.Name ?? "" }, Refresh = true, RefreshDistance = FoundResourceMessageDistance,
            });
    }

    // [deviation: crash] S 00556d70: a good without a sign list terminates the original (-> _invalid_parameter_noinfo); here
    // it gets no sign
    static bool HasSigns(SignTableDef table, GoodDef? good) =>
        table.Goods.Any(l => ReferenceEquals(l.Good?.Entry?.Definition, good));

    static int? FoundOnBuildableGround(World world)
    {
        if (world.Registry is not { } r) return null;
        foreach (var e in r.EntriesById(BaseKinds.Good))
            if (Logic.GoodRulesDef.Of(e)?.FoundOnBuildableGround == true) return e.Id;
        return null;
    }

    /// <summary>
    /// <c>GoDigging::Store</c> S 0077af60: the dig cell, the search's result, <c>MoveToPosition</c> and <c>DigForResources</c>
    /// (nothing), <c>LeaveBuilding</c>, the digs left, the step.
    /// </summary>
    public void Write(ChecksumWriter w)
    {
        w.Int32(DigCell.X);
        w.Int32(DigCell.Y);
        w.Int32(Search.Result.X);
        w.Int32(Search.Result.Y);
        w.Int32(leaveFromIdle?.Step ?? 0);
        w.Int32(LeaveBuilding.CurrentStep);
        w.Int32(DigsRemaining);
        w.Int32(CurrentStep);
    }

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

/// <summary>
/// <c>NMovie::ReturnToWorkingPosition</c> (vftable S 0083467c: <c>Start</c> S 007781b0, <c>Update</c> S 00777c50): a free walk
/// to the specialist's target flag (<c>MoveToCell(flag cell, false)</c>); finished when the movement is not busy.
/// </summary>
public sealed class ReturnToWorkingPosition(Specialist owner) : Movie(owner)
{
    /// <inheritdoc/>
    public override bool Start() => Owner.Movement.MoveToCell(MapGrid.Of(owner.WorkingPlaceCell), false);

    /// <inheritdoc/>
    public override bool Update() => !Owner.Movement.IsBusy;
}

/// <summary>
/// The specialist's movies after its <c>MoveToWorkingPlace</c> (ctor S 0065ec80): <c>ReturnToWorkingPosition</c>
/// (<c>+0x12c</c>) and <c>GoDigging</c> (<c>+0x158</c>).
/// </summary>
public sealed class SpecialistMovies
{
    internal SpecialistMovies(Specialist scholar)
    {
        ReturnToWorkingPosition = new ReturnToWorkingPosition(scholar);
        GoDigging = new GoDigging(scholar, new LeaveBuilding(scholar, scholar.System.Flags), null);
    }

    /// <summary>
    /// State 11.
    /// </summary>
    public ReturnToWorkingPosition ReturnToWorkingPosition { get; }

    /// <summary>
    /// State 10.
    /// </summary>
    public GoDigging GoDigging { get; }
}
