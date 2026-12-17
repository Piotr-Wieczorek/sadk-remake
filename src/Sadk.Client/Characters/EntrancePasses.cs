using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The buildings a settler figure passes the door of, as the building layer answers them: whether it draws the building
/// (the original's tile grid of building instances, <c>BuildingRenderer::GetInstanceIdAtTile</c> S 0069f790) with the
/// descriptor's <c>enterDistance</c> and <c>leaveDistance</c> (<c>BuildingDesc +0x90</c>, <c>+0x94</c>), and the door itself.
/// </summary>
public interface IBuildingEntrances
{
    /// <summary>
    /// The building's <c>enterDistance</c> and <c>leaveDistance</c>; null when the layer does not draw it.
    /// </summary>
    (float Enter, float Leave)? EntranceDistances(long building);

    /// <summary>
    /// <c>Building::TriggerWorkCycle</c> S 006aa640.
    /// </summary>
    bool Door(long building);
}

/// <summary>
/// The door passes of the settler figures (sadk-resurrected <c>docs/sim/rendering.md</c> §3.9 "Door and work animations",
/// <c>docs/sim/audio.md</c> §3.9): the part of <c>CharacterSettler::Update</c> S 006c7640 that runs for every figure in every
/// logic tick (<c>CCharacterMgr::UpdateLogicAll</c> S 006929e0 → <c>CCharacter::UpdateLogic</c> S 006909f0, skipped for a dead
/// settler, state 6): after a new path (<c>CCharacter::SetPath</c> S 006905e0 raises the refresh flag) and while the figure
/// walks no street spline, the figure's class picks the building whose door it uses (vftable slot 13); then, while a step
/// runs past that building's entrance cell, <c>UpdateBuildingEntrancePass</c> S 006c7510 opens the door once the step's
/// progress is beyond the building's <c>enterDistance</c> (going in) or <c>leaveDistance</c> (coming out). It reads only the
/// published records: the settlers' types, states, workplaces, path changes and motion samples, and the buildings' entrance
/// cells. Presentation only; nothing goes back to the simulation.
/// </summary>
public sealed class EntrancePasses
{
    // the render logic class of a settler type (CCharacter::Init S 00690760): 0 Worker, 1 Constructor, 2 Carrier, 3 Soldier,
    // 4 and 5 Specialist (the constructor shares the specialist's slot 13, S 006c8300)
    enum Logic { Worker, Carrier, Soldier, Specialist }

    sealed class Walker
    {
        public required Logic Class;
        // Settler +0x54
        public int State;
        // CharacterSettler +0x18 (set by the constructor and by every SetPath), +0x20 (the building, −1 none)
        public bool NeedRefresh = true;
        public long Target = -1;
        // CharacterWorker +0x5c: the workplace was taken as the target
        public bool WorkResolved;
        // CharacterCarrier +0x48: the state the target was found in
        public int LastState = int.MinValue;
        // the last motion sample and the path's street spline (CharacterMovement +0x00, set by SetPath S 006c5160)
        public MotionSample Last;
        public bool PathChanged, OnSpline;
        // CharacterSettler +0x29 (bInsideBuilding)
        public bool Inside;
    }

    readonly Dictionary<long, Walker> walkers = new();
    readonly Dictionary<long, MapPos> entrances = new();
    readonly Dictionary<MapPos, long> byEntrance = new();
    readonly Dictionary<long, long> workplaces = new();

    /// <summary>
    /// The buildings' doors (the building layer); null: no door opens.
    /// </summary>
    public IBuildingEntrances? Buildings { get; set; }

    /// <summary>
    /// <c>NSettlers::Soldier::IsPresentInBuilding(true)</c> S 00658f90 of a soldier (its home building's reference valid, its
    /// movement not busy, its cell the building's entrance cell; the fight ignored), as the match mode reads it from the
    /// logic soldier; null: false.
    /// </summary>
    public Func<long, bool>? SoldierInBuilding { get; set; }

    /// <summary>
    /// The door triggers made (each moves a door's close time out; the first of a cycle opens it).
    /// </summary>
    public int Triggers { get; private set; }

    /// <summary>
    /// The building whose door a settler uses now, −1 for none (tests and the report).
    /// </summary>
    public long TargetOf(long settler) => walkers.TryGetValue(settler, out var w) ? w.Target : -1;

    /// <summary>
    /// One published record: its events, its motion samples, then every figure's update. A record that more records of the
    /// frame follow (<see cref="TickRecord.MoreFollow"/>, sim-boundary.md §4.2) updates only the figures it has a sample of
    /// (a door is passed only by a step that runs, and a running step is sampled every tick); the frame's last record updates
    /// every figure.
    /// </summary>
    public void Apply(TickRecord record)
    {
        foreach (var e in record.Events.Span)
            switch (e)
            {
                case BuildingAdded b:
                    // AddBuilding S 006a2bf0: the instance at its entrance tile (building +0xf8)
                    if (entrances.TryGetValue(b.Id.Value, out var old) && byEntrance.TryGetValue(old, out long at) && at == b.Id.Value)
                        byEntrance.Remove(old);
                    entrances[b.Id.Value] = b.Entrance;
                    byEntrance[b.Entrance] = b.Id.Value;
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Building:
                    if (entrances.Remove(r.Id.Value, out var cell) && byEntrance.TryGetValue(cell, out long there) && there == r.Id.Value)
                        byEntrance.Remove(cell);
                    // Scene::OnBuildingRemoved S 00681560 → CCharacterMgr::OnBuildingRemoved S 00692f70 → CharacterSettler::
                    // OnBuildingRemoved S 006c7040 for every figure: the target goes and the inside flag with it
                    foreach (var w in walkers.Values)
                        if (w.Target == r.Id.Value)
                        {
                            w.Target = -1;
                            w.Inside = false;
                        }
                    break;
                case EntityAdded a when a.Kind == EntityKind.Settler:
                    if (ClassOf((a.Type?.Definition as GoodDef)?.SettlerType ?? SettlerType.None) is { } c)
                        walkers[a.Id.Value] = new Walker
                        {
                            Class = c, Last = new MotionSample(a.Id, a.FinePos, a.FinePos, -1f, EntityId.None, 0, MotionFlags.None) { Cell = a.Cell },
                        };
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Settler:
                    walkers.Remove(r.Id.Value);
                    if (r.Reason != RemoveReason.Entered) workplaces.Remove(r.Id.Value);
                    break;
                case EntityStateChanged s when walkers.TryGetValue(s.Entity.Value, out var w):
                    w.State = s.State;
                    break;
                case SettlerPathChanged p when walkers.TryGetValue(p.Id.Value, out var w):
                    // CCharacter::SetPath S 006905e0: the logic's refresh flag; the spline is decided by the path (below)
                    w.NeedRefresh = true;
                    w.PathChanged = true;
                    break;
                case WorkplaceChanged wc:
                    if (wc.Workplace.IsValid) workplaces[wc.Settler.Value] = wc.Workplace.Value;
                    else workplaces.Remove(wc.Settler.Value);
                    break;
            }
        foreach (var m in record.Motion.Span)
            if (walkers.TryGetValue(m.Id.Value, out var w))
            {
                w.Last = m;
                if (record.MoreFollow) Step(m.Id.Value, w);
            }
        if (record.MoreFollow) return;
        foreach (var (id, w) in walkers) Step(id, w);
    }

    // one figure's update of the tick
    void Step(long id, Walker w)
    {
        if (w.PathChanged)
        {
            // CharacterMovement::SetPath S 006c5160: a street spline only for a rough walk on a street path (the street the
            // street set draws: StreetSet::AddStreetFromRoute S 0069f570 draws every logic street of two cells or more)
            w.OnSpline = w.Last.Street.IsValid && (w.Last.Flags & MotionFlags.FineMode) == 0;
            w.PathChanged = false;
        }
        // CCharacter::UpdateLogic S 006909f0 skips a dead settler
        if (w.State == SettlerStates.Dead) return;
        Update(id, w);
    }

    /// <summary>
    /// The inside flag of a figure after the tick (<c>CharacterSettler +0x29</c>), which the original updates every frame
    /// from the logic state of the tick (<c>UpdateAttachedItem</c>, the logic's virtual <c>+0x0c</c> from
    /// <c>CCharacter::Update</c> S 00690bd0); <paramref name="requestedType"/> is the slot type the figure plays
    /// (<c>CharacterAnimation +0x54</c>). By class:
    /// <list type="bullet">
    /// <item><description>every figure, <c>UpdateInsideBuildingFlag</c> S 006c7590: cleared while a step runs (progress
    /// <c>&gt;= 0</c>); standing, a set flag is kept unless a fine walk is on (<c>SettlerMovement +0xd4</c>, then cleared); an
    /// unset one becomes "the logic cell (<c>+0x128</c>) is the target building's entrance cell (<c>Building +0xf8</c>) and no
    /// fine walk", without a target it stays;</description></item>
    /// <item><description>a soldier, <c>CharacterSoldier::UpdateAttachedItem</c> S 006c7b50: when the flag is set, or it stands
    /// and plays type 0, the flag becomes <see cref="SoldierInBuilding"/>;</description></item>
    /// <item><description>a carrier, <c>CharacterCarrier::UpdateAttachedItem</c> S 006c8ee0: always cleared.</description></item>
    /// </list>
    /// False for a settler this class does not follow.
    /// </summary>
    public bool UpdateInside(long settler, int requestedType)
    {
        if (!walkers.TryGetValue(settler, out var w)) return false;
        var m = w.Last;
        bool fine = (m.Flags & MotionFlags.FineMode) != 0;
        // the x87 test FCOMP 0.0 / TEST AH,0x41 / JNP: a progress of 0 or more clears the flag
        if (m.Moving) w.Inside = false;
        else if (w.Inside)
        {
            if (fine) w.Inside = false;
        }
        else if (w.Target != -1 && entrances.TryGetValue(w.Target, out var entrance)) w.Inside = m.Cell == entrance && !fine;
        else if (w.Target != -1) w.Inside = false;
        if (w.Class == Logic.Soldier && (w.Inside || !m.Moving && requestedType == 0))
            w.Inside = SoldierInBuilding?.Invoke(settler) ?? false;
        if (w.Class == Logic.Carrier) w.Inside = false;
        return w.Inside;
    }

    // CharacterSettler::Update S 006c7640, the target and door part (the facing and the death sink are the settler feed's)
    void Update(long id, Walker w)
    {
        if (!w.OnSpline && w.NeedRefresh)
        {
            Refresh(id, w);
            w.NeedRefresh = false;
        }
        if (w.Target != -1) EntrancePass(w);
    }

    // vftable slot 13 of the figure's class
    void Refresh(long id, Walker w)
    {
        switch (w.Class)
        {
            case Logic.Worker:
                // CharacterWorker::UpdateTargetBuilding S 006c8c10: leaving (0) and going home (3) by the cell; otherwise its
                // workplace while the reference is valid, taken once
                if (w.State == SettlerStates.LeavingBuilding)
                {
                    if (w.Target == -1) w.Target = Find(w, true);
                }
                else if (w.State == SettlerStates.GoingHome)
                {
                    if (w.Target == -1) w.Target = Find(w, false);
                }
                else if (workplaces.TryGetValue(id, out long workplace))
                {
                    if (!w.WorkResolved)
                    {
                        // BuildingRenderer::LookupInstanceIndexByUnique: −1 when the layer does not draw it
                        w.Target = Buildings?.EntranceDistances(workplace) is not null ? workplace : -1;
                        w.WorkResolved = true;
                        // [TODO] S 006c8c10: the workplace property's +0xb0 (catapult) into +0x2c is the settler feed's (key C)
                    }
                }
                else
                {
                    w.Target = -1;
                    w.WorkResolved = false;
                }
                break;
            case Logic.Soldier:
                // CharacterSoldier::UpdateTargetBuilding S 006c7a80
                switch (w.State)
                {
                    case 4:
                        // cleared, then on into the cases below
                        w.Target = -1;
                        w.Target = Find(w, false);
                        break;
                    case 0 or 3 or 0x0e:
                        if (w.Target == -1) w.Target = Find(w, false);
                        break;
                    case 7 or 0x0c or 0x11:
                        if (w.Target == -1) w.Target = Find(w, true);
                        break;
                    default:
                        w.Target = -1;
                        break;
                }
                break;
            case Logic.Carrier:
                // CharacterCarrier::UpdateTargetBuilding S 006c8df0
                // [TODO] S 006c8df0: a carrier riding a water street's boat (+0x4c, CharacterCarrier::Update S 006c9250) has no
                //        target; the boat ride is not built
                if (w.State != w.LastState)
                {
                    w.Target = -1;
                    w.LastState = w.State;
                }
                switch (w.State)
                {
                    case 3 or 0x13:
                        if (w.Target == -1) w.Target = Find(w, false);
                        break;
                    case 0x11 or 0x15:
                        if (w.Target == -1) w.Target = Find(w, true);
                        break;
                    default:
                        w.Target = -1;
                        break;
                }
                break;
            case Logic.Specialist:
                // CharacterSpecialist::UpdateTargetBuilding S 006c8300 (also the constructor's)
                if (w.State == 0)
                {
                    if (w.Target == -1) w.Target = Find(w, true);
                }
                else if (w.State == 3)
                {
                    if (w.Target == -1) w.Target = Find(w, false);
                }
                else w.Target = -1;
                break;
        }
    }

    // CharacterSettler::FindTargetBuilding S 006c70c0: the building whose entrance is the settler's own cell (movement +0x128;
    // ownCell, or a fine walk) or the cell its step goes to (+0x28); without ownCell only while a step runs. "A step runs" is
    // progress >= 0 (the x87 test FLDZ / FCOMP [+4] / TEST AH,0x41 / JP at S 006c70d0..006c70dc, [known] from the disassembly):
    // a step that has just started has progress exactly 0, and the refresh runs in that very tick (SetPath fires inside
    // StartRoughMove, the render hook is the last step of the tick) with no retry, so a carrier walking into its building
    // (state 0x13) finds the building only with this test.
    long Find(Walker w, bool ownCell)
    {
        var m = w.Last;
        if (!ownCell && !m.Moving) return -1;
        if (w.Target != -1) return -1;
        bool fine = (m.Flags & MotionFlags.FineMode) != 0;
        var tile = m.Moving && !ownCell && !fine ? HexGrid.CellOfVertex(m.To) : HexGrid.CellOfVertex(m.From);
        return byEntrance.TryGetValue(tile, out long b) && Buildings?.EntranceDistances(b) is not null ? b : -1;
    }

    // UpdateBuildingEntrancePass S 006c7510 with GetDoorPassDirection S 006c73a0: while a step runs, a step to the entrance goes
    // in (+1), one from it comes out (−1); a fine step comes out from the entrance's vertex and goes in when it ends within 3
    // fine steps of it; beyond the direction's distance in the step's progress the door opens. The guards of S 006c7510 and
    // S 006c73a0 are progress >= 0 (S 006c7526..006c752e, S 006c73d0..006c73e1); only the threshold test (thr < progress,
    // S 006c756c..006c7573) is strict
    void EntrancePass(Walker w)
    {
        var m = w.Last;
        if (!m.Moving || !entrances.TryGetValue(w.Target, out var entrance)) return;
        int direction;
        if ((m.Flags & MotionFlags.FineMode) == 0)
            direction = entrance == HexGrid.CellOfVertex(m.To) ? 1 : entrance == HexGrid.CellOfVertex(m.From) ? -1 : 0;
        else
        {
            var vertex = HexGrid.SampleVertex(entrance);
            direction = vertex == m.From ? -1 : HexGrid.Distance(m.To, vertex) < 4 ? 1 : 0;
        }
        if (direction == 0 || Buildings?.EntranceDistances(w.Target) is not { } d) return;
        float threshold = direction < 1 ? d.Leave : d.Enter;
        if (threshold < m.Progress && Buildings.Door(w.Target)) Triggers++;
    }

    static Logic? ClassOf(SettlerType type) => type switch
    {
        SettlerType.Worker => Logic.Worker,
        SettlerType.Carrier => Logic.Carrier,
        SettlerType.Soldier => Logic.Soldier,
        SettlerType.Constructor or SettlerType.Specialist or SettlerType.Npc => Logic.Specialist,
        _ => null,
    };
}
