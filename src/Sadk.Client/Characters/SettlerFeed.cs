using Core.Game.Settlers;
using Godot;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The presentation adapter from the simulation's settlers to the character layer (docs/remake/sim-boundary.md §4.2 step 3,
/// §5, §6.2): each published tick record in order, its events first, then its motion samples.
/// <list type="bullet">
/// <item><c>EntityAdded</c> of a settler → <see cref="CharacterLayer.Add"/> with the settler definition named
/// <c>&lt;tribe name&gt;_&lt;profession name&gt;</c> (animation-models.md §6.1: the tribe's <c>tp_setName</c>, the good's
/// <c>gp_setName</c>), the owner's colour and tribe from <c>PlayerAdded</c>, its first pose at its vertex;</item>
/// <item>a motion sample → <see cref="CharacterLayer.Sample(long, int, CharacterPose)"/>: the point between the step's two vertices at the progress;
/// the yaw is the movement's (<see cref="CharacterEvasion"/>, <see cref="CharacterTurn"/>): a new figure snaps to a random hex
/// direction, a step turns it toward the step's hex direction, the render logic toward what it faces
/// (<see cref="UpdateRenderLogic"/>), by at most 0.43982297 rad per tick;</item>
/// <item><c>ActionTimerStarted</c> → the action's slot type until the timer runs out (a timer of <c>t</c> ticks started in tick
/// <c>N</c> runs out in tick <c>N + ceil(t)</c>, settlers-jobs.md §2.5), otherwise stand or walk
/// (<see cref="AnimationChoice"/>), played through <see cref="CharacterLayer.PlayType"/> when the type changes;</item>
/// <item><c>EntityRemoved</c> of a settler → <see cref="CharacterLayer.Remove"/>;</item>
/// <item><c>SettlerLookChanged</c> → the figure drawn anew as the settler of its look (<see cref="SpecOf"/>), its clips still its
/// own profession's;</item>
/// <item>the poses pass through <see cref="Evasion"/> (the street evasion, <see cref="CharacterEvasion"/>), with
/// <c>SettlerPathChanged</c> (a figure's street) and <c>EntityRemoved</c> of a street; it runs at the end of a frame's last
/// record.</item>
/// </list>
/// A frame's records reach the feed in order, every record's events with their tick; the figures' per-tick work (the render
/// logic, the animation choice, the movement's logic update, the street pass, the poses to the layer, the logic state) runs
/// once per frame, with its last record (<see cref="TickRecord.MoreFollow"/>, sim-boundary.md §4.2): the records before it
/// hand over their events and keep their motion samples (<see cref="Between"/>), and the movement catches up on their ticks
/// (<see cref="CharacterEvasion.CatchUp"/>), so the frames interpolate between the frame's last two ticks. The original
/// runs the render logic and the movement's logic update per tick (<c>Scene::SyncLogicTick</c> S 00680550 →
/// <c>CCharacterMgr::UpdateLogicAll</c> S 006929e0 → <c>CCharacter::UpdateLogic</c> S 006909f0) but applies the animation
/// type it queues (<c>+0xa4</c>), the street pass (<c>CCharacterMgr::Update</c> S 00692a30) and the drawn transforms
/// (<c>CharacterMovement::Update</c> S 006c57b0) once per frame; a frame of one tick does here what it did per tick.
/// The clip of a type is chosen with the original's selection keys (<c>SetSelectionKeys</c> S 006c60a0, animation-models.md
/// §3.9): key A the good of the item in the hands, else the profession's tool (<see cref="AttachedItemOf"/>, which the settler
/// holds from its creation, <see cref="Tools"/>), key B the profession,
/// key C a worker's workplace (<see cref="WorkplaceChanged"/>); a change of a key plays the type's clip again. A worker's
/// work drives its workplace's animation (<see cref="Workplaces"/>, <c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0).
/// The simulation never waits for an animation; nothing here goes back.
/// <para>
/// The feed and what it drives read nothing of the world (sim-boundary.md §4.4, "The settlers from the change stream"): what
/// the original's render logic reads of the logic settler every tick comes with the records, as the figure's render inputs
/// (<see cref="SettlerRenderInputsChanged"/>: the look-at cell, the ship, the opponent, the site, the work and its deposit,
/// the work animation's speed, the carrier's street, the speed effect, the soldier's presence in its building), the rough
/// path's count, index and ends in the motion samples and the cells of a walk along no street in
/// <see cref="SettlerPathChanged.Cells"/>; a figure keeps them until the next change (<c>ReadModel/SettlerStreamTests</c> proves them complete,
/// <c>Repository/ClientBoundaryTests</c> keeps the drawing off the world).
/// </para>
/// </summary>
public sealed class SettlerFeed(CharacterLayer layer, MapGeometry geometry) : ISettlerInputs
{
    sealed class Figure
    {
        public CharacterPose Pose;
        public int Type = -1;
        public int ActionKind;
        public int ActionStart, ActionEnd;
        public float ActionTotal;
        public bool Moving;
        public string? Item;
        // the profession (the settler's good) and whether its render logic is a CharacterWorker's (key C, the work triggers)
        public GoodDef? Profession;
        // the profession the figure is drawn as (Settler.Look), null for its own
        public GoodDef? Look;
        public bool Worker, Constructor;
        // the good of its attached item (InitAttachedItem S 006c7850), null for none
        public string? Attached;
        // the selection keys A and C the clip was chosen with (SetSelectionKeys S 006c60a0 compares them)
        public string? KeyA, KeyC;
        // a stack direction handed by the goods layer (CCharacter +0x98 with the latch +0x94 set)
        public float? Facing;
        // the deposit of the work object a worker of a mining workplace faces (CharacterWorker pWorkObject), null for none
        public long? WorkObject;
        // the render logic's class is a soldier's (CharacterSoldier, CCharacter::Init S 00690760)
        public bool Soldier;
        // the logic state (Settler +0x54) and the last motion sample (the logic movement the render logic reads)
        public int State;
        public MotionSample Last;
        // the walking flag last handed to the layer (CharacterLayer.SetMoving)
        public bool LayerMoving;
        // CharacterSettler +0x3c bDeathSinkStarted, +0x40 deathSinkOffset
        public bool SinkStarted;
        public float Sink;
        // CCharacter +0xa0, the copy of CharacterSettler +0x2a (aboard a ship)
        public bool Aboard;
        // the render logic is a carrier's (CharacterCarrier); the type its boat asks for (4 + moving, -1 none), and key A
        // (+0x24) as the boat last wrote it (until the hands change, SetOverrideItem S 006c7460)
        public bool Carrier;
        public int BoatType = -1;
        public bool BoatKeySet;
        public string? BoatKey;
        // the selection key A: CharacterSettler +0x24
        public string? KeyAOf => BoatKeySet ? BoatKey : Item ?? Attached;
        // what the render logic reads of the logic settler besides its motion, as the records last handed it over
        public SettlerRenderInputs Inputs = SettlerRenderInputs.None;
        // its record in the character layer (RecordOf), and the frame's last record's sample of it (NowSerial: of that record)
        public CharacterRecord? Record;
        public MotionSample Now;
        public long NowSerial;
        // the frame's last record that chose its type after its sample (AnimatedSerial: of that record)
        public long AnimatedSerial;
    }

    readonly Dictionary<int, (int Colour, RegistryEntry? Tribe)> players = new();
    readonly Dictionary<long, Figure> figures = new();
    // the workers' workplaces (WorkplaceChanged), kept while the figure is away (a worker inside a store has no figure)
    readonly Dictionary<long, long> workplaces = new();
    // the buildings' types, for key C and the workplace's flags (BuildingAdded, BuildingRemoved)
    readonly Dictionary<long, BuildingDef?> buildings = new();
    // the render inputs of the record being applied; the figures of a frame's last record's motion samples by index, while no
    // figure was added or removed since they were looked up (figureChanges), and the serial of that record
    readonly Dictionary<long, SettlerRenderInputs> inputsNow = new();
    Figure?[] sampled = [];
    long figureChanges, lastSerial;
    // the tick's length in seconds (CharacterClock.TickInterval, the registry's GameConfig), read once per record
    double? tickInterval;
    bool intervalRead;
    // the tick the render logic last ran for (the frame's last record); int.MinValue before the first
    int renderTick = int.MinValue;
    // the carriers that leave their boat when its street goes (Boats.StreetRemoved), and the tick of that record: made once
    Action<long, string?>? boatLeft;
    int boatLeftTick;

    /// <summary>
    /// Whether <c>items.xml</c> has an item type for a good name (<c>ItemTypes_HasTypeForGood</c> S 0069c660: the good's name
    /// in the item type table); the goods layer's document answers it. Null: no item types, so no tool is a key.
    /// </summary>
    public Func<string, bool>? DrawsItem { get; set; }

    /// <summary>
    /// The characters' own items (the goods layer): the tool or weapon each settler but a carrier holds from its creation,
    /// hidden while it carries a package. Null: not drawn (the clips are keyed by them all the same).
    /// </summary>
    public IAttachedItems? Tools { get; set; }

    /// <summary>
    /// The buildings' work and door animations (the building layer); null: not driven.
    /// </summary>
    public IWorkplaceAnimations? Workplaces { get; set; }

    /// <summary>
    /// The door passes, whose targets the inside flag reads (<see cref="EntrancePasses.UpdateInside"/>); null: no figure is
    /// ever inside a building (all drawn).
    /// </summary>
    public EntrancePasses? Doors { get; set; }

    /// <summary>
    /// The water streets' boats and the carriers rowing them (<see cref="CarrierBoats"/>, <c>CharacterCarrier::Update</c>
    /// S 006c9250); null: the carriers walk the water streets like land.
    /// </summary>
    public CarrierBoats? Boats { get; set; }

    /// <summary>
    /// The street evasion of the figures (the poses go to the layer through it).
    /// </summary>
    public CharacterEvasion Evasion { get; } = new(layer) { Geometry = geometry };

    /// <summary>
    /// The settlers the feed knows.
    /// </summary>
    public int Count => figures.Count;

    /// <summary>
    /// A known settler's render inputs as the records last said them (<see cref="SettlerRenderInputs.None"/> before its first
    /// change; the match's <see cref="ISettlerInputs"/>); false for a settler the feed does not draw.
    /// </summary>
    public bool TryGet(EntityId entity, out SettlerRenderInputs values)
    {
        if (figures.TryGetValue(entity.Value, out var f))
        {
            values = f.Inputs;
            return true;
        }
        values = SettlerRenderInputs.None;
        return false;
    }

    /// <summary>
    /// The plain path: every figure, every character record and the tick's length looked up where they are used, the frame's
    /// last record's samples by settler in a table. The record consumers' equivalence test drives a feed on it beside one on
    /// the kept figures, records and tick length (<c>Renderer/ConsumerEquivalenceTests</c>): the two make the same calls in
    /// the same order. Off in the game.
    /// </summary>
    public bool Plain { get; init; }

    // the plain path's samples of the frame's last record by settler (Plain)
    readonly Dictionary<long, MotionSample> samplesNow = new();

    /// <summary>
    /// One published record. A record that more records of the frame follow (<see cref="TickRecord.MoreFollow"/>) hands over
    /// its events and keeps its motion samples (<see cref="Between"/>). The frame's last record: the movement caught up on the
    /// frame's earlier ticks (<see cref="CharacterEvasion.CatchUp"/>), every figure's render logic
    /// (<see cref="UpdateRenderLogic"/>: what it faces, the work of the workers whose work runs on), its events, then its
    /// motion samples, then the actions that ran out; the figures' movement (their offsets and yaws) last.
    /// </summary>
    public void Apply(TickRecord record)
    {
        intervalRead = false;
        Boats?.NewRecord();
        if (record.MoreFollow)
        {
            Between(record);
            return;
        }
        int tick = record.Tick;
        // the ticks since the render logic last ran: 1 for a frame of one tick, 0 for a record of commands between the same
        // two ticks (no tick ran: nothing steps), more for a frame of several
        int steps = renderTick == int.MinValue ? 1 : Math.Max(0, tick - renderTick);
        renderTick = tick;
        using (FrameProfile.Time("settlers.catchUp")) Evasion.CatchUp(tick - 1);
        // the record's samples to their figures (the render logic reads the logic movement after the tick), each figure looked
        // up once
        var samples = record.Motion.Span;
        long serial = ++lastSerial;
        if (Plain)
        {
            samplesNow.Clear();
            foreach (var m in samples) samplesNow[m.Id.Value] = m;
        }
        else
        {
            if (sampled.Length < samples.Length) sampled = new Figure?[Math.Max(samples.Length, sampled.Length * 2)];
            for (int i = 0; i < samples.Length; i++)
            {
                ref readonly var sample = ref samples[i];
                if (figures.TryGetValue(sample.Id.Value, out var sampledFigure))
                {
                    sampledFigure.Now = sample;
                    sampledFigure.NowSerial = serial;
                    sampled[i] = sampledFigure;
                }
                else sampled[i] = null;
            }
        }
        long known = figureChanges;
        // the logic state and the render inputs the render logic reads are those after the tick (Settler +0x54)
        AfterTheTick(record);
        // the render logic (the logic object's virtual +0x08, CCharacter::UpdateLogic S 006909f0) runs in the logic tick
        // before the type of the tick is chosen: a work that runs on drives its workplace with the clip the figure plays (a
        // work started in this tick does so from its event below)
        using (FrameProfile.Time("settlers.renderLogic"))
            foreach (var (id, f) in figures) UpdateRenderLogic(id, f, tick, steps, serial);
        foreach (var e in record.Events.Span) Event(e, tick);
        // the figures looked up before the events, unless the events added or removed one
        bool same = known == figureChanges;
        for (int i = 0; i < samples.Length; i++)
        {
            ref readonly var m = ref samples[i];
            Figure? f;
            if (Plain) f = figures.GetValueOrDefault(m.Id.Value);
            else
            {
                f = same ? sampled[i] : figures.GetValueOrDefault(m.Id.Value);
                sampled[i] = null;
            }
            if (f is null) continue;
            Take(m.Id.Value, f, in m);
            // CharacterMovement::UpdateLogic S 006c4f40: while the step runs on an explored cell, the speed effect flag
            if (m.Moving) SpeedEffect(m.Id.Value, f);
            Evasion.MotionAndSample(m.Id.Value, in m, tick, f.Pose);
            Animate(m.Id.Value, f, tick);
            f.AnimatedSerial = serial;
        }
        foreach (var (id, f) in figures)
            if (f.ActionKind != 0 && tick >= f.ActionEnd)
            {
                f.ActionKind = 0;
                Animate(id, f, tick);
            }
        // CCharacter::UpdateLogic S 006909f0 chooses every figure's type every tick: the boat's request and the swim test
        // change it without an event. A figure that chose it after its sample above chooses the same again (nothing it reads
        // changed since: its boat request and action kind, its workplace, its walking, its record's pose, its key A), so it is
        // passed over; the plain path chooses again
        using (FrameProfile.Time("settlers.animate"))
            foreach (var (id, f) in figures)
                if (Plain || f.AnimatedSerial != serial) Animate(id, f, tick);
        using (FrameProfile.Time("settlers.evasion")) Evasion.Tick(tick);
        // the frames' visibility test reads the tick's logic state (IsInFrustum S 00690f80): the logic cell, the inside flag
        // (UpdateAttachedItem from CCharacter::Update S 00690bd0, with the type the figure plays) and the aboard copy
        using (FrameProfile.Time("settlers.logicState"))
            foreach (var (id, f) in figures)
            {
                bool inside = Doors?.UpdateInside(id, f.Type, f.Inputs.PresentInBuilding) ?? false;
                if (Plain) layer.SetLogicState(id, f.Last.Cell, inside, f.Aboard);
                else if (RecordOf(id, f) is { } r) layer.SetLogicState(r, f.Last.Cell, inside, f.Aboard);
            }
    }

    // a figure's record in the character layer: the one kept while the layer holds it, else asked for again (a figure's record
    // is its own while the feed adds, removes and relooks it; the layer may forget it on its own when the map goes)
    CharacterRecord? RecordOf(long id, Figure f) =>
        Plain ? layer.Get(id) : f.Record is { Live: true } r ? r : f.Record = layer.Get(id);

    // the speed effect flag of a figure whose step runs, on an explored cell (CharacterMovement::UpdateLogic S 006c4f40)
    void SpeedEffect(long id, Figure f)
    {
        if (Plain)
        {
            if (layer.IsExplored(id)) layer.SetSpeedEffect(id, f.Inputs.SpeedRaised);
        }
        else if (RecordOf(id, f) is { Explored: true } r) layer.SetSpeedEffect(r, f.Inputs.SpeedRaised);
    }

    // the tick's length (CharacterLayer.Clock's TickInterval: the registry's GameConfig, one value for a match), null without
    // a clock; asked once per record (the plain path asks every time)
    double? TickInterval()
    {
        if (Plain) return layer.Clock?.Invoke().TickInterval;
        if (intervalRead) return tickInterval;
        intervalRead = true;
        return tickInterval = layer.Clock?.Invoke().TickInterval;
    }

    // the record's logic states and render inputs to the figures before its events are handled in order, so the render logic
    // and an event's handling read the state after the tick (a figure the record adds takes its inputs in Add)
    void AfterTheTick(TickRecord record)
    {
        inputsNow.Clear();
        foreach (var e in record.Events.Span)
            switch (e)
            {
                case EntityStateChanged s when figures.TryGetValue(s.Entity.Value, out var changed):
                    changed.State = s.State;
                    break;
                case SettlerRenderInputsChanged r:
                    inputsNow[r.Settler.Value] = r.Inputs;
                    if (figures.TryGetValue(r.Settler.Value, out var read)) read.Inputs = r.Inputs;
                    break;
            }
    }

    /// <summary>
    /// A record that more records of the frame follow: the logic states and render inputs its events set, its events in order
    /// (as the frame's last record handles them), and its motion samples kept as the figures' last (their poses, the movement's inputs,
    /// <see cref="CharacterEvasion.MotionAndSample"/>, whose logic update waits for
    /// <see cref="CharacterEvasion.CatchUp"/>). The render logic, the animation choice and the logic state wait for the frame's
    /// last record.
    /// </summary>
    void Between(TickRecord record)
    {
        int tick = record.Tick;
        AfterTheTick(record);
        foreach (var e in record.Events.Span) Event(e, tick);
        foreach (ref readonly var m in record.Motion.Span)
        {
            if (!figures.TryGetValue(m.Id.Value, out var f)) continue;
            Take(m.Id.Value, f, in m);
            Evasion.MotionAndSample(m.Id.Value, in m, tick, f.Pose);
        }
    }

    // a motion sample becomes the figure's: the point between the step's two vertices at the progress, the yaw the movement's
    // (the step's hex direction, CharacterEvasion.Motion); the layer's walking flag follows a change
    void Take(long id, Figure f, in MotionSample m)
    {
        var from = Vertex(m.From);
        var to = Vertex(m.To);
        f.Pose = new CharacterPose(from.Lerp(to, Mathf.Clamp(m.Progress, 0f, 1f)), f.Pose.Heading);
        if (m.Moving != f.LayerMoving)
        {
            f.LayerMoving = m.Moving;
            layer.SetMoving(id, m.Moving);
        }
        f.Moving = m.Moving;
        f.Last = m;
    }

    // one event of a record, in the record's order
    void Event(SimEvent e, int tick)
    {
        switch (e)
        {
            case PlayerAdded p:
                players[p.Index] = (p.Colour, p.Tribe);
                break;
            case BuildingAdded b:
                // a new type (an upgrade gives way to the same building, AddReason.TypeChanged) is a new key C
                buildings[b.Id.Value] = b.Type?.Definition as BuildingDef;
                WorkplaceKeysChanged(b.Id.Value, tick);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Building:
                if (buildings.Remove(r.Id.Value)) WorkplaceKeysChanged(r.Id.Value, tick);
                break;
            case EntityAdded a when a.Kind == EntityKind.Settler:
                using (FrameProfile.Time("settlers.add")) Add(a, tick);
                break;
            case SettlerLookChanged l:
                using (FrameProfile.Time("settlers.relook")) Relook(l, tick);
                break;
            case StreetAdded sa:
                Evasion.StreetAdded(sa);
                Boats?.StreetAdded(sa);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Settler:
                if (r.Reason != RemoveReason.Entered) workplaces.Remove(r.Id.Value);
                Evasion.Remove(r.Id.Value);
                Boats?.Remove(r.Id.Value);
                if (figures.Remove(r.Id.Value))
                {
                    figureChanges++;
                    layer.Remove(r.Id.Value);
                    Tools?.Detach(r.Id.Value);
                }
                break;
            case WorkplaceChanged w:
                if (w.Workplace.IsValid) workplaces[w.Settler.Value] = w.Workplace.Value;
                else workplaces.Remove(w.Settler.Value);
                if (figures.TryGetValue(w.Settler.Value, out var worker)) Animate(w.Settler.Value, worker, tick);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Street:
                Evasion.StreetRemoved(r.Id.Value);
                if (Boats is { } boats)
                {
                    boatLeftTick = tick;
                    boats.StreetRemoved(r.Id.Value, boatLeft ??= LeftBoat);
                }
                break;
            case SettlerPathChanged pc:
                Evasion.PathChanged(pc.Id.Value, pc.Cells);
                break;
            case EntityStateChanged st when figures.TryGetValue(st.Entity.Value, out var stated):
                stated.State = st.State;
                break;
            // [TODO] S 0065f030: Animation::Reset (every walk start) clears the kind before it runs out, which the original's
            //        scene sees in that tick; it is not published, so a timer cut short (a worker sent home while working)
            //        keeps its type here until its end
            case ActionTimerStarted t when figures.TryGetValue(t.Entity.Value, out var f):
                f.ActionKind = t.Kind;
                f.ActionStart = tick;
                f.ActionEnd = tick + (int)MathF.Ceiling(t.TotalTicks);
                f.ActionTotal = t.TotalTicks;
                // the work's first tick: CCharacter::UpdateLogic S 006909f0 runs the render logic before it picks the new
                // type, which it only queues (+0xa4, +0xac) for CCharacter::Update S 00690bd0 to apply, so the workplace starts
                // and the door test reads the clip and the type the figure played before (an endless stand or walk has a
                // negative remaining time, S 0076ad40 / S 00730020, and opens no door; a one-shot idle variation or a work
                // clip still running may)
                if (t.Kind is ActionKinds.Work or ActionKinds.AlternativeWork && f.Worker) UpdateWorkerWork(t.Entity.Value, f, tick);
                if (t.Kind == ActionKinds.Work && f.Constructor) FaceTowards(t.Entity.Value, f.Inputs.Site);
                Animate(t.Entity.Value, f, tick);
                break;
        }
    }

    void Add(EntityAdded a, int tick)
    {
        var (colour, tribe) = players.GetValueOrDefault(a.Owner, (-1, null));
        var good = a.Type?.Definition as GoodDef;
        var f = new Figure
        {
            Pose = new CharacterPose(Vertex(a.FinePos), 0f), Profession = good, Worker = good?.SettlerType == SettlerType.Worker,
            Constructor = good?.SettlerType == SettlerType.Constructor,
            Carrier = good?.SettlerType == SettlerType.Carrier,
            Soldier = good?.SettlerType == SettlerType.Soldier,
            Attached = AttachedItemOf(good, DrawsItem),
            Last = new MotionSample(a.Id, a.FinePos, a.FinePos, -1f, EntityId.None, 0, MotionFlags.None) { Cell = a.Cell },
            Inputs = inputsNow.GetValueOrDefault(a.Id.Value, SettlerRenderInputs.None),
        };
        if (!layer.Add(a.Id.Value, SpecOf(good, tribe, colour), tick, f.Pose)) return;
        f.Record = layer.Get(a.Id.Value);
        figures[a.Id.Value] = f;
        figureChanges++;
        if (f.Attached is { } tool) Tools?.Attach(a.Id.Value, tool);
        Evasion.Add(a.Id.Value, f.Pose);
        Animate(a.Id.Value, f, tick);
    }

    /// <summary>
    /// <see cref="SettlerLookChanged"/> (a remake addition, <c>Settler.Look</c>): the figure drawn as the settler of its look, or
    /// as itself again. The model and the colours are the look's (<see cref="SpecOf"/>); the clips stay those of its own
    /// profession (every settler model takes the one settler animation table, keyed by the spec's profession), so a builder in
    /// a woodcutter's look still hammers; its tool, its motion and its keys go on as they were.
    /// </summary>
    void Relook(SettlerLookChanged l, int tick)
    {
        long id = l.Settler.Value;
        if (!figures.TryGetValue(id, out var f)) return;
        var look = l.Look?.Definition as GoodDef;
        if (ReferenceEquals(f.Look, look)) return;
        f.Look = look;
        var (colour, tribe) = players.GetValueOrDefault(l.Owner, (-1, null));
        Tools?.Detach(id);
        layer.Remove(id);
        if (!layer.Add(id, SpecOf(f.Profession, tribe, colour, look), tick, f.Pose))
        {
            figures.Remove(id);
            figureChanges++;
            return;
        }
        f.Record = layer.Get(id);
        // the new record does not walk until a sample says so
        f.LayerMoving = false;
        if (f.Attached is { } tool) Tools?.Attach(id, tool);
        // the new figure plays its clip from the start
        f.Type = -1;
        Animate(id, f, tick);
    }

    /// <summary>
    /// What a settler is drawn as (<c>CCharacterMgr::CreateCharacter</c> S 00695490): a carrier whose settler good carries the
    /// rule <see cref="Logic.GoodRulesDef.DrawnAsDonkey"/> (<c>good_oxen</c>, the Bavarians' second carrier of an upgraded
    /// street) is the pack animal of the <see cref="CharacterFamily.Ox"/> family (<c>CreateDonkeyCharacter</c> S 00694a70: no
    /// palette, the <c>&lt;Donkey&gt;</c>'s animations, its goods at the <c>&lt;Donkey link&gt;</c> bone, the same carrier
    /// render logic); every other settler is the settler definition named <c>&lt;tribe name&gt;_&lt;good name&gt;</c>
    /// (animation-models.md §6.1: the tribe's <c>tp_setName</c>, the good's <c>gp_setName</c>). With a <paramref name="look"/>
    /// (<c>Settler.Look</c>, a remake addition) the model is the look's and the profession the animation tables are keyed by
    /// stays the settler's own (<see cref="CharacterSpec.Profession"/>, set when the look differs).
    /// </summary>
    public static CharacterSpec SpecOf(GoodDef? good, RegistryEntry? tribe, int colour, GoodDef? look = null)
    {
        var drawn = look ?? good;
        if (drawn is { SettlerType: SettlerType.Carrier } && Logic.GoodRulesDef.Of(drawn) is { DrawnAsDonkey: true })
            return new CharacterSpec(CharacterFamily.Ox, "", colour, tribe?.Id);
        var spec = new CharacterSpec(CharacterFamily.Settler, $"{(tribe?.Definition as TribeDef)?.Name ?? ""}_{drawn?.Name ?? ""}", colour,
            tribe?.Id);
        return look is null || good is null ? spec : spec with { Profession = good.Name };
    }

    /// <summary>
    /// The good of the item in a settler's hands changed (the selection key A of <c>SetSelectionKeys</c> S 006c60a0, set by
    /// <c>SetOverrideItem</c> S 006c7460 when the goods layer attaches an item; animation-models.md §3.9): the name of the good
    /// (<c>gp_setName</c>), null for empty hands. A change of key forces the animation choice again, so a carrier walks with
    /// <c>WalkPlank</c> while he holds a plank. The original applies it at the character's next logic update, a tick later
    /// (<c>Scene::SyncLogicTick</c> S 00680550 updates the characters before the item attachments); here it applies at once.
    /// </summary>
    public void Hold(long id, string? good, int tick)
    {
        if (!figures.TryGetValue(id, out var f) || f.Item == good) return;
        f.Item = good;
        // SetOverrideItem S 006c7460 writes key A (+0x24), over what the boat wrote
        f.BoatKeySet = false;
        Tools?.SetOverridden(id, good is not null);
        Animate(id, f, tick);
    }

    /// <summary>
    /// The goods layer handed the settler a stack's direction (<see cref="Goods.ItemLayer.DirectionHanded"/>: <c>CCharacter +0x98</c>
    /// with the flag <c>+0x94</c>, written by <c>Item::OnAddedToPile</c> S 006d0bd0, <c>OnRemovedFromPile</c> S 006d0c20 and
    /// <c>UpdateCarrierAttachment</c> S 006d09b0), the original's yaw in radians. It is kept, a later one replacing it, until the
    /// settler plays slot type 7 or 8 (the put-down and pick-up clips): <c>CCharacter::UpdateLogic</c> S 006909f0 then clears the
    /// flag and copies the direction into its movement's yaw target (<c>CharacterMovement +0xe8</c>, the snap flag <c>+0x108</c>
    /// cleared), toward which <c>UpdateFacing</c> S 006c48c0 turns it, so the carrier turns to the stack he puts the good on or
    /// takes it from. A settler already playing one of the two takes it as its target at once.
    /// </summary>
    public void Face(long id, float heading, int tick)
    {
        if (!figures.TryGetValue(id, out var f)) return;
        f.Facing = heading;
        if (f.Type is 7 or 8) Turn(id, f, tick);
    }

    // the handed direction becomes the yaw target, unsnapped (the figure turns toward it from its next logic update on)
    void Turn(long id, Figure f, int tick)
    {
        if (f.Facing is not { } heading) return;
        f.Facing = null;
        Evasion.Face(id, heading, snap: false);
    }

    // CCharacter::UpdateLogic S 006909f0 and SetAnimationType S 006c64c0: the slot type of the action (CharacterAnimation::
    // UpdateLogic S 006c6590), none of the work types for a catapult's crew, else stand or walk; the selection keys
    // (SetSelectionKeys S 006c60a0); a new type or a changed key starts the type's clip
    void Animate(long id, Figure f, int tick)
    {
        // the render logic's own request first (the carrier's boat, CharacterCarrier::Update S 006c9250, looped), else the
        // action timer's type
        bool boat = f.BoatType >= 0;
        int type = boat ? f.BoatType : f.ActionKind != 0 ? AnimationChoice.TypeOfActionTimer(f.ActionKind) : -1;
        var workplace = Workplace(id, f);
        // the render logic's byte +0x2c (CharacterWorker::UpdateTargetBuilding S 006c8c10: the workplace property's +0xb0,
        // bp_setCatapult): the work types 4..6 are not shown
        if (!boat && type is >= 4 and <= 6 && workplace?.Def is { Military.Catapult: true }) type = -1;
        // below the water level (CharacterMovement::IsBelowWaterLevel S 006c4820) the types are 2 and 3 (SwimIdle, SwimFwd)
        if (type < 0)
            type = AnimationChoice.MovementType(f.Moving,
                Plain ? layer.BelowWaterLevel(id) : RecordOf(id, f) is { } r && layer.BelowWaterLevel(r));
        string? item = f.KeyAOf, building = workplace?.Def?.Name;
        if (type == f.Type && item == f.KeyA && building == f.KeyC) return;
        f.Type = type;
        f.KeyA = item;
        f.KeyC = building;
        if (type is 7 or 8) Turn(id, f, tick);
        layer.PlayType(id, type, tick, once: boat ? false : null, item: item, building: building);
    }

    // a change of key C (a workplace's type changed, the workplace gone) chooses the clips of its workers again
    void WorkplaceKeysChanged(long building, int tick)
    {
        foreach (var (id, f) in figures)
            if (workplaces.TryGetValue(id, out long at) && at == building) Animate(id, f, tick);
    }

    // a carrier left its boat when the boat's street went (CarrierBoats.StreetRemoved): key A as the boat wrote it, no boat type
    void LeftBoat(long id, string? key)
    {
        if (!figures.TryGetValue(id, out var rower)) return;
        rower.BoatKeySet = true;
        rower.BoatKey = key;
        rower.BoatType = -1;
        Animate(id, rower, boatLeftTick);
    }

    // key C (CharacterWorker::GetWorkplaceTypeId S 006c8620): a worker's workplace while the reference is valid, else none
    (long Id, BuildingDef? Def)? Workplace(long id, Figure f) =>
        f.Worker && workplaces.TryGetValue(id, out long b) && buildings.TryGetValue(b, out var def) ? (b, def) : null;

    /// <summary>
    /// The good of a settler's attached item (<c>CharacterSettler::GetDefaultItemGoodId</c> S 006c72b0, made by
    /// <c>InitAttachedItem</c> S 006c7850 in the constructors of the worker, constructor, soldier and specialist figures;
    /// <c>CCharacter::Init</c> S 00690760 gives the carrier's none): the profession's <c>gp_setGfxGoodId</c> when
    /// <c>items.xml</c> has an item type of that name (<paramref name="drawsItem"/>, <c>ItemTypes_HasTypeForGood</c>
    /// S 0069c660), else null. It is the selection key A (<c>CharacterSettler +0x24</c>, animation-models.md §3.9) while no item
    /// is handed to the settler (<c>SetOverrideItem</c> S 006c7460), so a woodcutter stands, walks and works with
    /// <c>StandAxe</c>, <c>WalkAxe</c> and <c>WorkLoop0Axe</c>, and walks with <c>WalkWood</c> while he carries a log.
    /// <para>
    /// While an animated tool replaces the attached item (<c>CharacterWorker::Update</c> S 006c8ab0), a hand emptied leaves key
    /// A at none (S 006c7460 restores it only without one); the shipped <c>items.xml</c> has no animated item.
    /// [TODO] S 006c8ab0: the animated tool (<c>ItemMgr::CreateAnimatedItem</c>, <c>AnimatedItem::Play</c> while the work
    /// timer runs, the static item hidden meanwhile) is not built.
    /// </para>
    /// </summary>
    public static string? AttachedItemOf(GoodDef? profession, Func<string, bool>? drawsItem) =>
        profession is { SettlerType: not SettlerType.Carrier } && profession.GfxGood?.Entry?.Definition is GoodDef tool
        && drawsItem?.Invoke(tool.Name) == true ? tool.Name : null;

    /// <summary>
    /// <c>CharacterWorker::Update</c> S 006c8ab0 while the action timer kind is 4 or 5, every logic tick:
    /// <list type="bullet">
    /// <item><description>a workplace of working mode 1 (mining, the work behaviour's
    /// <see cref="WorkBehaviourTraits.WorksAtDeposit"/>; no workplace counts as 8): the figure faces the work object
    /// (<c>UpdateFellingObject</c> S 006c87d0 for a tree, <c>FaceWorkObject</c> S 006c86d0 otherwise; <see cref="SettlerRenderInputs.Work"/>);</description></item>
    /// <item><description>any other: <c>UpdateWorkplaceWork</c> S 006c88c0: when the worker is not away from its workplace, the
    /// building's work animation is started (<c>Building::PlayOneShotAnimation</c> S 006aa6f0) unless it runs, or again at the
    /// work's first tick of a catapult (<c>+0xb0</c>), for the work's duration from its elapsed part at the worker's speed
    /// factor, and the figure turns to the building's yaw at once; while the figure's own clip has time left and is chosen by
    /// key B or C (<c>HasSlotOverrideForCurrent</c> S 006c61a0), the door (<c>Building::TriggerWorkCycle</c> S 006aa640); then,
    /// for working modes 0, 2, 3 and 7, the figure faces the work's cell (<see cref="SettlerRenderInputs.Work"/>).</description></item>
    /// </list>
    /// Times are the timer's ticks times the tick length (<c>timeInfo[2]</c>). What the original reads of the logic worker (the
    /// work target and deposit, whether it is away from its workplace and the animation's speed factor) are the figure's render
    /// inputs (<see cref="SettlerRenderInputs"/>).
    /// </summary>
    void UpdateWorkerWork(long id, Figure f, int tick)
    {
        // [TODO] S 006c8ab0: bWorking (+0x2b) and bBuildingCycleTriggered are not kept (their readers are not ported)
        var workplace = Workplace(id, f);
        if (workplace?.Def is not null && f.Inputs.WorksAtDeposit)
        {
            UpdateWorkObject(id, f, tick);
            return;
        }
        // the building is the render logic's target (CharacterSettler +0x20, which UpdateTargetBuilding S 006c8c10 sets to the
        // workplace, EntrancePasses); without the door passes, the workplace
        long building = Doors is { } doors ? doors.TargetOf(id) : workplace?.Id ?? -1;
        if (building != -1 && buildings.TryGetValue(building, out var def) && def is not null && Workplaces is { } anims
            && f.Inputs.WorkAnimSpeed is { } speed && TickInterval() is { } interval)
        {
            float seconds = (float)interval;
            float elapsed = WorkElapsed(f, tick, seconds), duration = f.ActionTotal * seconds;
            bool force = def.Military.Catapult && elapsed == 0f;
            if (!anims.IsWorking(building) || force)
            {
                anims.Work(building, duration, elapsed, speed);
                // the movement's yaw becomes the building's, snapped (CharacterMovement +0xe8, +0x108 = 1)
                if (anims.Yaw(building) is { } yaw) Evasion.Face(id, yaw, snap: true);
                // [TODO] S 006c88c0: the entrance's world position is stored (CharacterWorker +0x50, workVector; no reader found)
            }
            // HasSlotOverrideForCurrent S 006c61a0: the requested type with the keys B and C the clip was chosen with
            if (layer.ClipHasTimeLeft(id) && layer.Get(id) is { Visual: { } v } r
                && AnimationChoice.HasOverride(v.Animations, v.Slots, f.Type, f.KeyC, r.Profession, r.Spec.TribeId))
                anims.Door(building);
        }
        FaceTowards(id, f.Inputs.Work);
    }

    // workElapsed of CharacterWorker::Update S 006c8ab0: (total - remaining) of the action timer times the tick length, float
    static float WorkElapsed(Figure f, int tick, float seconds) => Math.Min(tick - f.ActionStart, f.ActionTotal) * seconds;

    /// <summary>
    /// A worker of a mining workplace at work (<c>CharacterWorker::Update</c> S 006c8ab0, job kind 1): the work object, the
    /// drawn object of the job's deposit (<c>FindWorkObject</c> S 006c8650; <see cref="WorkObjects"/>), is kept once found and
    /// faced every tick. For an object that falls (<see cref="WorkObject.Fells"/>; <c>UpdateFellingObject</c> S 006c87d0) one
    /// already falling or fallen is not taken, a fallen one is let go, and once the work has run more than 3.0 s the object
    /// starts to fall in the negated horizontal direction from the figure to it (<c>GetDirectionToObject</c> S 006c8740, from
    /// the figure's drawn position, movement <c>+0x58</c>); any other is faced however it stands (<c>FaceWorkObject</c>
    /// S 006c86d0). The original chooses the felling branch by the job's mining good (wood, 0xCD6EC133), here by the object's
    /// type [deviation: the same objects in the shipped data, open to mods]. Without <see cref="WorkObjects"/> the figure faces
    /// the deposit's vertex (<see cref="SettlerRenderInputs.Work"/>).
    /// </summary>
    void UpdateWorkObject(long id, Figure f, int tick)
    {
        if (WorkObjects is not { } objects)
        {
            FaceTowards(id, f.Inputs.Work);
            return;
        }
        long deposit = f.Inputs.WorkDeposit.IsValid ? f.Inputs.WorkDeposit.Value : -1;
        if (f.WorkObject is null && deposit != -1 && objects.Find(deposit) is { } found
            && (!found.Fells || found.State == WorkObjectState.Standing))
            f.WorkObject = deposit;
        if (f.WorkObject is not { } kept) return;
        // the deposit went with its object [deviation: the original keeps the instance pointer]
        if (objects.Find(kept) is not { } work)
        {
            f.WorkObject = null;
            return;
        }
        Evasion.FaceTowards(id, work.Position);
        if (!work.Fells) return;
        if (work.State == WorkObjectState.Fallen) f.WorkObject = null;
        else if (work.State != WorkObjectState.Falling && TickInterval() is { } interval
                 && WorkElapsed(f, tick, (float)interval) > 3.0f && Evasion.LogicPosition(id) is { } at)
        {
            var to = new Vector3(work.Position.X - at.X, 0f, work.Position.Z - at.Z);
            float length = MathF.Sqrt(to.X * to.X + to.Z * to.Z);
            // [deviation] the figure on the object's point: the original normalises a zero vector; no fall
            if (length > 0f) objects.StartFalling(kept, -to / length);
        }
    }

    /// <summary>
    /// The map objects the workers work at, which may fall (core.game's deposits); null: the figures face the deposits'
    /// vertices and nothing falls.
    /// </summary>
    public IWorkObjects? WorkObjects { get; set; }

    /// <summary>
    /// The render logic of one figure in a tick (the logic object's virtual <c>+0x08</c>, skipped for a dead settler, state 6,
    /// <c>CCharacter::UpdateLogic</c> S 006909f0): the base part of every settler figure (<c>CharacterSettler::Update</c>
    /// S 006c7640: while it does not move, it faces the ship it waits for and takes the aboard flag (<c>UpdateShipRideFacing</c>
    /// S 006c7140), then its look-at cell when there is one; moving, the aboard flag is cleared; then the death sink,
    /// <see cref="UpdateDeathSink"/>; the target building and its door are <see cref="EntrancePasses"/>'), then a soldier's
    /// opponent while it stands (<c>CharacterSoldier::Update</c> S 006c7f80), a worker's work while its action timer kind is
    /// 4 or 5 (<c>CharacterWorker::Update</c> S 006c8ab0, <see cref="UpdateWorkerWork"/>) and a builder's site while the kind
    /// is 4 (<c>CharacterConstructor::Update</c> S 006c8480). Each sets the movement's yaw target, so the later one wins; a
    /// running step's direction comes after them all (<see cref="CharacterEvasion.Motion"/>). Last the aboard flag becomes
    /// the figure's (<c>CCharacter +0xa0</c>); leaving the ship collapses the position's interpolation
    /// (<c>CharacterMovement::ResetPositionInterpolation</c> S 006c4870, after the movement's logic update).
    /// </summary>
    void UpdateRenderLogic(long id, Figure f, int tick, int steps, long serial)
    {
        if (f.State == SettlerStates.Dead) return;
        // the logic movement after the tick: this record's sample, else the last one
        var m = Plain ? samplesNow.TryGetValue(id, out var now) ? now : f.Last : f.NowSerial == serial ? f.Now : f.Last;
        // CharacterMovement::IsMoving S 006c4770: progress >= 0
        bool aboard = false;
        if (!m.Moving)
        {
            if (f.Inputs.ShipRide is { } ship) Evasion.FaceTowards(id, Vertex(ship));
            // UpdateShipRideFacing S 006c7140: a valid ship reference, no wait flag reference, flag wait state 4
            aboard = (m.Flags & MotionFlags.Aboard) != 0 && (m.Flags & MotionFlags.Queued) == 0;
            if (f.Inputs.LookAt is { X: not -1 } cell) Evasion.FaceTowards(id, Vertex(HexGrid.SampleVertex(cell)));
        }
        UpdateDeathSink(id, f, steps);
        if (f.Carrier) UpdateCarrier(id, f, m);
        // CharacterSoldier::Update S 006c7f80: standing, toward the opponent's fine position (FaceEntity S 006c7b10,
        // TerrainGrid::VertexToWorldPos, not immediate)
        // [TODO] S 006c7f80: the buff emitters SoldierDamage, SoldierDefense, BlindSoldier and ArcherSpeed (shown while the
        //        sacrifices raise the soldier's values above its property's) are not built
        if (f.Soldier && !m.Moving && f.Inputs.Opponent is { } opponent) Evasion.FaceTowards(id, Vertex(opponent));
        bool running = tick < f.ActionEnd;
        if (f.Worker && running && f.ActionKind is ActionKinds.Work or ActionKinds.AlternativeWork) UpdateWorkerWork(id, f, tick);
        else if (f.Constructor && running && f.ActionKind == ActionKinds.Work)
        {
            if (f.Inputs.Site is { } site) Evasion.FaceTowards(id, Vertex(site));
        }
        // CharacterWorker::Update S 006c8ab0 not working: the work object is let go
        // [TODO] S 006c8ab0: the animated tool is stopped and destroyed, the attached item shown again (no animated items)
        else if (f.Worker) f.WorkObject = null;
        // CCharacter::UpdateLogic S 006909f0: +0xa0 takes the logic's +0x2a after its update; on the edge to false the
        // position stops gliding (ResetPositionInterpolation after CharacterMovement::UpdateLogic)
        if (f.Aboard && !aboard) Evasion.SnapPosition(id);
        f.Aboard = aboard;
    }

    // CharacterCarrier::Update S 006c9250 after the settler part: the boat (CarrierBoats.Update)
    void UpdateCarrier(long id, Figure f, MotionSample m)
    {
        if (Boats is not { } boats || TickInterval() is not { } interval) return;
        long street = f.Inputs.CarrierStreet.IsValid ? f.Inputs.CarrierStreet.Value : -1;
        var result = boats.Update(id, m.Moving, f.Item, f.State == SettlerStates.Dying, m.Cell, street, (float)interval);
        f.BoatType = result.Type;
        if (!result.KeyChanged) return;
        f.BoatKeySet = true;
        f.BoatKey = result.KeyA;
    }

    /// <summary>
    /// The death sink of <c>CharacterSettler::Update</c> S 006c7640 in state 5 (dying), every logic tick: the first time, the
    /// sink starts unless the figure's current clip has time left (<c>GetCurrentAnimRemainingTime</c> S 006c6370 &gt; 0; a
    /// figure without a clip starts at once), and the test is made again in the next tick; once started, the offset
    /// (<c>+0x40</c>) goes down by the tick's seconds (<c>timeInfo[2]</c>) times the double 0.3499999940395355 (S 007fa780,
    /// the float 0.35) in the FPU's precision, stored as a float, and becomes the movement's height target
    /// (<c>CharacterMovement +0x120</c>), which its logic update hands to the frames (<see cref="CharacterEvasion.SetHeight"/>).
    /// The test runs before the tick's new clip is applied (the type is queued by <c>CCharacter::UpdateLogic</c> and set by
    /// <c>CCharacter::Update</c>), so a figure that dies out of a looping clip (whose remaining time is negative) sinks from
    /// the first dying tick while its death clip plays [as the original]. <paramref name="steps"/> is the ticks since the last
    /// render logic (a frame of several ticks runs it once, with its last): a running sink goes down by each; a sink that
    /// starts now by one; none for a record of commands between the same two ticks.
    /// </summary>
    void UpdateDeathSink(long id, Figure f, int steps)
    {
        if (f.State != SettlerStates.Dying || steps == 0) return;
        if (!f.SinkStarted)
        {
            f.SinkStarted = true;
            if (layer.Get(id) is { ClipIndex: >= 0 } && layer.ClipHasTimeLeft(id)) f.SinkStarted = false;
            if (!f.SinkStarted) return;
            steps = 1;
        }
        if (TickInterval() is not { } interval) return;
        for (int i = 0; i < steps; i++) f.Sink = NextDeathSink(f.Sink, (float)interval);
        Evasion.SetHeight(id, f.Sink);
    }

    /// <summary>
    /// One tick of a settler's death sink (<c>CharacterSettler::Update</c> S 006c7640): <c>offset − seconds × 0.35</c> with the
    /// double at S 007fa780 (0.3499999940395355), stored as a float.
    /// </summary>
    public static float NextDeathSink(float offset, float seconds) => (float)(offset - (double)seconds * 0.3499999940395355);

    // CharacterMovement::FaceTowards S 006c4b50 with bImmediate false toward a target's world position (TerrainGrid::
    // CellToWorldPos of a cell is its sample vertex)
    void FaceTowards(long id, FinePos? target)
    {
        if (target is { } at) Evasion.FaceTowards(id, Vertex(at));
    }

    Vector3 Vertex(FinePos p) => geometry.Vertex(p.X, p.Y);
}

/// <summary>
/// The characters' attached items as the settler feed drives them (core.game's goods layer): <c>InitAttachedItem</c>
/// S 006c7850, the hiding of <c>SetOverrideItem</c> S 006c7460, the figure's destructor.
/// </summary>
public interface IAttachedItems
{
    /// <summary>
    /// The item of a good bound to the character's link bone; false when it cannot be made.
    /// </summary>
    bool Attach(long character, string good);

    /// <summary>
    /// Hidden while an item is handed to the character, shown again after.
    /// </summary>
    void SetOverridden(long character, bool overridden);

    /// <summary>
    /// The character's attached item goes.
    /// </summary>
    void Detach(long character);
}

/// <summary>
/// A building's work and door animations as a worker drives them (animation-models.md §3.16; core.game's building layer).
/// </summary>
public interface IWorkplaceAnimations
{
    /// <summary>
    /// Whether the building's work animation runs (the byte <c>Building +0x2c</c>).
    /// </summary>
    bool IsWorking(long building);

    /// <summary>
    /// <c>Building::PlayOneShotAnimation(time, duration, kind, offset, speed)</c> S 006aa6f0: start <c>Working</c> once from
    /// <paramref name="offset"/> seconds at <paramref name="speed"/> unless it runs; either way it now runs for
    /// <paramref name="duration"/> seconds from <c>offset</c> ago.
    /// </summary>
    bool Work(long building, float duration, float offset = 0, float speed = 1);

    /// <summary>
    /// <c>Building::TriggerWorkCycle</c> S 006aa640: the door opens (unless a cycle is pending) and closes 0.6 s after the last
    /// trigger.
    /// </summary>
    bool Door(long building);

    /// <summary>
    /// The building's yaw (<c>Building +0x28</c>, the original's <c>RotationY</c> in radians), null for no such building.
    /// </summary>
    float? Yaw(long building);
}

/// <summary>
/// The state of a worker's work object (<c>TreeInstance +0xc0</c>): standing (states 1 and 2), falling (3) or fallen (4).
/// </summary>
public enum WorkObjectState
{
    /// <summary>
    /// Growing or grown, not felled.
    /// </summary>
    Standing,

    /// <summary>
    /// Falling (state 3).
    /// </summary>
    Falling,

    /// <summary>
    /// Fallen (state 4).
    /// </summary>
    Fallen,
}

/// <summary>
/// A map object a worker works at, as its render logic reads it: the world position of its instance matrix, whether it is
/// one that falls when felled (<see cref="Objects.MapObjectVisuals.Fells"/>) and its fall state.
/// </summary>
public readonly record struct WorkObject(Vector3 Position, bool Fells, WorkObjectState State);

/// <summary>
/// The map objects the workers of mining workplaces work at (<c>CharacterWorker::FindWorkObject</c> S 006c8650 looks the
/// job's deposit up in the map objects layer, <c>MapObjLayer::GetInstanceByUniqueAndType</c>); core.game's deposits.
/// </summary>
public interface IWorkObjects
{
    /// <summary>
    /// The drawn object of a deposit, null when there is none.
    /// </summary>
    WorkObject? Find(long deposit);

    /// <summary>
    /// The object starts to fall (<c>TreeInstance::StartFalling</c> S 006dd050) in a horizontal unit direction (Godot's
    /// axes); false when it cannot.
    /// </summary>
    bool StartFalling(long deposit, Vector3 direction);
}
