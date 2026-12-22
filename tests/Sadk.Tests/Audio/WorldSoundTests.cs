using System.Xml.Linq;
using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Clips;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;
using Sadk.Presentation.Audio;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Audio;

/// <summary>
/// The world's sound effects (sadk-resurrected docs/sim/audio.md §3.3, §3.4, §3.9, §3.10) without a scene tree: the triggers'
/// sounds of core.game's <c>audio/world.xml</c> against the original's code constants, the clip events of <c>SoundEvent</c>
/// (S 006b0550, S 006b01f0, S 006b0180; the late-start rule), the door cycle (S 006aa640, S 006abcf0), the door passes of the
/// settler figures (S 006c7640, S 006c7510, S 006c73a0, S 006c70c0 and the classes' target refresh), the footsteps
/// (S 006904f0, S 006903f0) and the ambient emitters of a map's records (S 005366f0, S 0078c320).
/// </summary>
public sealed class WorldSoundTests(Xunit.Abstractions.ITestOutputHelper log)
{
    // ── a mixer that records ──

    sealed class FakeOutput : ISoundOutput
    {
        public sealed class Ch
        {
            public int Entry;
            public string Bus = "";
            public Vector3 Position;
        }

        public readonly Dictionary<int, Ch> Channels = new();
        public readonly List<int> Stopped = new();
        int next = 1;

        public int PlayEntry(int entry, string bus)
        {
            if (entry < 0) return -1;
            Channels[next] = new Ch { Entry = entry, Bus = bus };
            return next++;
        }

        public int PlayFile(string path, string bus) => PlayEntry(1000, bus);
        public void SetGain(int channel, float gain) { }
        public void SetPaused(int channel, bool paused) { }
        public void SetLoopOff(int channel) { }
        public void SetPosition(int channel, Vector3 position) { if (Channels.TryGetValue(channel, out var c)) c.Position = position; }
        public bool IsPlaying(int channel) => Channels.ContainsKey(channel);
        public bool IsFresh(int channel) => false;
        public void Stop(int channel) { if (Channels.Remove(channel)) Stopped.Add(channel); }
        public float Duration(int entry) => 1f;
        public Vector3 ListenerPosition { get; set; }
        public void SetListener(Vector3 position, Vector3 forward, Vector3 up) => ListenerPosition = position;
    }

    static SoundRecord Rec(int id, string name, bool looping = false, SoundType type = SoundType.Sound) => new()
    {
        Id = id, Key = "sound_" + name, Name = name, Looping = looping, Type = type, MinDistance3D = 10, AudibleDistanceSq = 300 * 300,
        Files = new[] { name + ".wav" },
    };

    static (SoundSystem System, FakeOutput Output, List<(int Id, int Entry)> Started) System(params SoundRecord[] records)
    {
        var output = new FakeOutput();
        var system = new SoundSystem(new SoundLibrary(records.OrderBy(r => r.Id), r => r), output, AudioKit.Rules, new Random(1));
        var started = new List<(int, int)>();
        system.OnStarted(e => started.Add((e.Record, e.Sound)));
        return (system, output, started);
    }

    static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static XDocument WorldDocument() => XDocument.Load(Path.Combine(Repo(), "src", "Base", "core.game", "assets", "audio", "world.xml"));

    // ── the triggers' sounds ──

    [Fact]
    public void TheTriggersPlayTheOriginalsCodeConstants()
    {
        if (!MatchKit.Available) return;
        // the shipped sounds.lua through the registry: the document's keys are the records the original plays by id
        var library = SoundLibrary.FromRegistry(MatchKit.Registry, r => r);
        var system = new SoundSystem(library, new FakeOutput(), AudioKit.Rules);
        var sounds = new WorldSounds(WorldDocument(), () => system);
        Assert.Equal(unchecked((int)0xe29ef893), sounds.IdOfTrigger(WorldSounds.DoorOpen));       // S 006aa640
        Assert.Equal(unchecked((int)0x9c700243), sounds.IdOfTrigger(WorldSounds.DoorClose));      // S 006aa3b0
        Assert.Equal(unchecked((int)0xc5243073), sounds.IdOfTrigger(WorldSounds.Collapse));       // S 006ab840
        Assert.Equal(unchecked((int)0x80d14ee3), sounds.IdOfTrigger(WorldSounds.Steps));          // S 006904f0
        Assert.Equal(unchecked((int)0x8489cc23), sounds.IdOfTrigger(WorldSounds.CatapultShot));   // S 006d6000
        Assert.Equal(0x01c27b83, sounds.IdOfTrigger(WorldSounds.TreeFall));                       // S 006dd050
        // the data's names (an animation event, a projectile's impactSound) by sn_setName
        Assert.Equal(library.FindIdByKey("sound_catapult_impact"), sounds.IdOf("catapult impact"));
        Assert.Equal(-1, sounds.IdOfTrigger("noSuchTrigger"));
        // without audio nothing is found and nothing plays
        Assert.Equal(-1, new WorldSounds(WorldDocument(), () => null).IdOfTrigger(WorldSounds.DoorOpen));
    }

    [Fact]
    public void ATriggerPlaysItsSoundAtItsPlace()
    {
        var (system, output, started) = System(Rec(1, "opening Door"), Rec(2, "closing Door"));
        var doc = XDocument.Parse("<WorldSounds><Trigger name='doorOpen' sound='sound_opening Door'/><Trigger name='doorClose' sound='closing Door'/></WorldSounds>");
        var sounds = new WorldSounds(doc, () => system);
        sounds.Play(WorldSounds.DoorOpen, new Vector3(5, 0, 7));
        sounds.Play(WorldSounds.DoorClose, new Vector3(5, 0, 7));
        sounds.Play(WorldSounds.Collapse, Vector3.Zero);                      // not in the document: nothing
        Assert.Equal(new[] { 1, 2 }, started.Select(s => s.Id));
        Assert.All(output.Channels.Values, c => Assert.Equal(new Vector3(5, 0, 7), c.Position));
        // Play3D's own rules stay its own: beyond 30 × minDistance3D nothing starts
        output.ListenerPosition = new Vector3(1000, 0, 0);
        sounds.Play(WorldSounds.DoorOpen, Vector3.Zero);
        Assert.Equal(2, started.Count);
    }

    // ── SoundEvent (S 006b0550, S 006b01f0, S 006b0180) through EventBase::Tick (S 006b00f0) ──

    // the sound events of a clip's <Sound> list, every one at the model's place
    static ClipEventRunner? SoundEvents(WorldSounds sounds, (float Start, float Duration, string Name, string? Slot)[] list, Func<Vector3> at)
    {
        // the base game's clip event kinds, as core.game's client registers them
        using var scope = new Sadk.Engine.Mods.RegistrySet("test");
        ClipEventKinds.Register(scope.For("core.game"));
        return ClipEventRunner.Of(list.Select(e => new AnimationEvent("Sound", e.Start, e.Duration, e.Name, e.Slot, null)).ToArray(),
            new ClipEventContext(sounds, null, kinds: scope.Get(ClipEventKinds.Registry)),
            _ => () => new ClipPlace(null, new Transform3D(Basis.Identity, at())));
    }

    [Fact]
    public void AClipEventPlaysAtItsStartFollowingItsModelAndStopsAtItsEnd()
    {
        var (system, output, started) = System(Rec(1, "smith hammering"), Rec(2, "mining wheel loop", looping: true));
        var sounds = new WorldSounds(null, () => system);
        var at = new Vector3(1, 2, 3);
        var set = SoundEvents(sounds, new[] { (1.0f, 0f, "smith hammering", (string?)null), (0.3f, 6.0f, "mining wheel loop", (string?)null) },
            () => at)!;
        set.Tick(0, 0.2f, 1, true);
        Assert.Empty(started);
        set.Tick(0, 0.4f, 1, true);                                    // the loop's start
        Assert.Equal(new[] { 2 }, started.Select(s => s.Id));
        var loop = set.Events[1];
        Assert.Same(loop, system.Effects.Entries.Single().Source);
        // the source is followed: the model moved
        at = new Vector3(4, 5, 6);
        system.Update(0.016f);
        Assert.Equal(at, output.Channels.Values.Single().Position);
        set.Tick(0, 1.1f, 1, true);                                    // the hammer, 0.1 s after its start
        Assert.Equal(new[] { 2, 1 }, started.Select(s => s.Id));
        // the hammer's event ends at once (no duration), its sound plays on; the loop lives until 0.3 + 6.0
        Assert.False(set.Events[0].Active);
        set.Tick(0, 6.2f, 1, true);
        Assert.True(loop.Active);
        Assert.Equal(2, output.Channels.Count);
        set.Tick(0, 6.3f, 1, true);
        Assert.False(loop.Active);
        Assert.Single(output.Channels);                          // StopSourceSound: the loop stopped
        // the clip goes: RemoveSource leaves the one-shot playing, detached
        set.End();
        Assert.Null(system.Effects.Entries.Single().Source);
    }

    [Fact]
    public void AClipsSoundEventsReArmedForItsNextPlayPlayAsNewOnes()
    {
        // the same clip again on the same model takes its last play's events (ClipEventRunner.Rearm) in the place of new ones
        var (system, output, started) = System(Rec(1, "smith hammering"), Rec(2, "mining wheel loop", looping: true));
        var sounds = new WorldSounds(null, () => system);
        var set = SoundEvents(sounds, new[] { (1.0f, 0f, "smith hammering", (string?)null), (0.3f, 6.0f, "mining wheel loop", (string?)null) },
            () => Vector3.Zero)!;
        var rearm = typeof(ClipEventRunner).GetMethod("Rearm", global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.NonPublic)!;
        for (int play = 1; play <= 3; play++)
        {
            set.Tick(0, 0.4f, 1, true);
            set.Tick(0, 1.1f, 1, true);
            Assert.Equal(2 * play, started.Count);
            Assert.True(set.Events[1].Active);
            Assert.Contains(system.Effects.Entries, e => ReferenceEquals(e.Source, set.Events[1]));
            set.End();                                             // the loop stops with its clip, the hammer plays on
            Assert.True((bool)rearm.Invoke(set, null)!);
            Assert.All(set.Events, e => Assert.False(e.Started));
            Assert.All(set.Events, e => Assert.True(e.Active));
        }
        Assert.Equal(new[] { 2, 1, 2, 1, 2, 1 }, started.Select(s => s.Id));
    }

    [Fact]
    public void AOneShotMoreThanHalfASecondLateIsDropped()
    {
        var (system, _, started) = System(Rec(1, "mint up"), Rec(2, "mint down"), Rec(3, "windmill", looping: true), Rec(4, "sawmill"));
        var sounds = new WorldSounds(null, () => system);
        var set = SoundEvents(sounds, new[]
        {
            (1.0f, 0f, "mint up", (string?)null),          // one-shot: 0.5 late plays, more does not
            (0.9f, 0f, "mint down", (string?)null),
            (0.0f, 0f, "windmill", (string?)null),         // looping: plays however late
            (0.5f, 2f, "sawmill", (string?)null),          // with a duration: plays however late
        }, () => Vector3.Zero)!;
        // the model was not enabled until now (scrolled into view, fog lifted): nothing starts before
        set.Tick(0, 1.45f, 1, false);
        Assert.Empty(started);
        set.Tick(0, 1.5f, 1, true);
        Assert.Equal(new[] { 1, 3, 4 }, started.Select(s => s.Id).Order());
        Assert.All(set.Events, e => Assert.True(e.Started));
        Assert.False(((ClipSoundEvent)set.Events[1]).Played);
    }

    [Fact]
    public void AnEventWithoutAKnownSoundIsSilent()
    {
        var (system, _, started) = System(Rec(1, "mining"));
        var set = SoundEvents(new WorldSounds(null, () => system), new[] { (0f, 0f, "no such sound", (string?)null) }, () => Vector3.Zero)!;
        set.Tick(0, 0f, 1, true);
        Assert.Empty(started);
        Assert.Equal(-1, ((ClipSoundEvent)set.Events[0]).Sound);
        Assert.Null(SoundEvents(new WorldSounds(null, () => system), Array.Empty<(float, float, string, string?)>(), () => Vector3.Zero));
    }

    // ── the door (S 006aa640, S 006abcf0) ──

    [Fact]
    public void TheDoorClosesSixTenthsOfASecondAfterTheLastTrigger()
    {
        var door = new DoorCycle();
        Assert.True(door.Trigger(1.0f));                         // opens
        Assert.False(door.Trigger(1.1f));                        // pending: no second opening, the close moves out
        Assert.False(door.Trigger(1.5f));
        Assert.Equal((float)(1.5f + 0.6), door.CloseTime);
        Assert.False(door.Close(2.0f));
        Assert.True(door.Close(2.1f));                           // the per-tick update: closes once
        Assert.False(door.Pending);
        Assert.Equal(-1f, door.CloseTime);
        Assert.False(door.Close(5f));
        Assert.True(door.Trigger(5f));                           // a new cycle
    }

    // ── the door passes (S 006c7640, S 006c7510, S 006c73a0, S 006c70c0) ──

    sealed class Doors : IBuildingEntrances
    {
        public readonly List<long> Triggers = new();
        public (float Enter, float Leave)? EntranceDistances(long building) => building == 100 ? (0.3f, 0f) : null;
        public bool Door(long building) { Triggers.Add(building); return true; }
    }

    static RegistryEntry SettlerGood(SettlerType type) =>
        MatchKit.Registry.Entries(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: var t } && t == type);

    static TickRecord Record(int tick, SimEvent[] events, params MotionSample[] motion) => new(tick, false, events, null, tick, motion);

    static MotionSample Step(long id, MapPos from, MapPos to, float progress, EntityId? street = null) =>
        new(new EntityId(id), HexGrid.SampleVertex(from), HexGrid.SampleVertex(to), progress, street ?? EntityId.None, 0, MotionFlags.None);

    [Fact]
    public void ACarrierOpensTheDoorPastItsEnterDistanceGoingInAndAtOnceComingOut()
    {
        if (!MatchKit.Available) return;
        var doors = new Doors();
        var passes = new EntrancePasses { Buildings = doors };
        var entrance = new MapPos(10, 11);
        var outside = new MapPos(10, 12);
        var carrier = new EntityId(1);
        passes.Apply(Record(-1, new SimEvent[]
        {
            new BuildingAdded(new EntityId(100), null, 0, new MapPos(10, 10), default, AddReason.Placed, null, entrance, 0, 0),
            new EntityAdded(carrier, EntityKind.Settler, SettlerGood(SettlerType.Carrier), 0, outside, HexGrid.SampleVertex(outside), AddReason.Placed),
        }));
        // going home (state 3): the target is the building at the step's destination cell (FindTargetBuilding without own cell)
        passes.Apply(Record(1, new SimEvent[] { new EntityStateChanged(carrier, 3), new SettlerPathChanged(carrier) }, Step(1, outside, entrance, 0.1f)));
        Assert.Equal(100, passes.TargetOf(1));
        Assert.Empty(doors.Triggers);                            // 0.1 is not beyond enterDistance 0.3
        passes.Apply(Record(2, Array.Empty<SimEvent>(), Step(1, outside, entrance, 0.35f)));
        passes.Apply(Record(3, Array.Empty<SimEvent>(), Step(1, outside, entrance, 0.6f)));
        Assert.Equal(new long[] { 100, 100 }, doors.Triggers);    // each update beyond it moves the close time out
        // leaving the building (state 0x11): the building at its own cell; the step from the entrance opens at once
        // (leaveDistance 0 < progress)
        doors.Triggers.Clear();
        passes.Apply(Record(4, new SimEvent[] { new EntityStateChanged(carrier, 0x11), new SettlerPathChanged(carrier) }, Step(1, entrance, outside, 0.05f)));
        Assert.Equal(new long[] { 100 }, doors.Triggers);
        // a step elsewhere passes no door
        doors.Triggers.Clear();
        passes.Apply(Record(5, Array.Empty<SimEvent>(), Step(1, outside, new MapPos(11, 12), 0.5f)));
        Assert.Empty(doors.Triggers);
        // another state: the carrier's class clears the target at its next refresh
        passes.Apply(Record(6, new SimEvent[] { new EntityStateChanged(carrier, 0x12), new SettlerPathChanged(carrier) }, Step(1, new MapPos(11, 12), entrance, 0.5f)));
        Assert.Equal(-1, passes.TargetOf(1));
        Assert.Empty(doors.Triggers);
    }

    // The refresh runs in the tick a walk starts (SetPath fires inside StartRoughMove, the render hook is the last step of the
    // tick), when the step's progress is exactly 0; "moving" in S 006c70c0, S 006c73a0 and S 006c7510 is progress >= 0 (x87
    // FLDZ / FCOMP / TEST AH,0x41 / JP), only the threshold is strict. The carrier walking into its building (0x13) found no
    // building at progress 0 and its door never opened.
    [Fact]
    public void ACarrierWalkingIntoABuildingFindsItsDoorInTheTickTheStepStarts()
    {
        if (!MatchKit.Available) return;
        var doors = new Doors();
        var passes = new EntrancePasses { Buildings = doors };
        var entrance = new MapPos(10, 11);
        var outside = new MapPos(10, 12);
        var carrier = new EntityId(1);
        passes.Apply(Record(-1, new SimEvent[]
        {
            new BuildingAdded(new EntityId(100), null, 0, new MapPos(10, 10), default, AddReason.Placed, null, entrance, 0, 0),
            new EntityAdded(carrier, EntityKind.Settler, SettlerGood(SettlerType.Carrier), 0, outside, HexGrid.SampleVertex(outside), AddReason.Placed),
        }));
        // EnterBuilding (state 0x13): the first sample of the step has progress 0, no door yet (0 is not beyond 0.3)
        passes.Apply(Record(1, new SimEvent[] { new EntityStateChanged(carrier, 0x13), new SettlerPathChanged(carrier) }, Step(1, outside, entrance, 0f)));
        Assert.Equal(100, passes.TargetOf(1));
        Assert.Empty(doors.Triggers);
        passes.Apply(Record(2, Array.Empty<SimEvent>(), Step(1, outside, entrance, 0.2f)));
        Assert.Empty(doors.Triggers);
        passes.Apply(Record(3, Array.Empty<SimEvent>(), Step(1, outside, entrance, 0.4f)));
        Assert.Equal(new long[] { 100 }, doors.Triggers);
        // inside (0x14, no step) the target stays until the next SetPath; then LeaveBuilding after the delivery (0x15) walks out:
        // the step starts at progress 0 on the entrance, found by the own cell, and the door is held open from the next sample
        doors.Triggers.Clear();
        passes.Apply(Record(4, new SimEvent[] { new EntityStateChanged(carrier, 0x14) }, Step(1, entrance, entrance, -1f)));
        Assert.Equal(100, passes.TargetOf(1));
        passes.Apply(Record(5, new SimEvent[] { new EntityStateChanged(carrier, 0x15), new SettlerPathChanged(carrier) }, Step(1, entrance, outside, 0f)));
        Assert.Equal(100, passes.TargetOf(1));
        Assert.Empty(doors.Triggers);
        passes.Apply(Record(6, Array.Empty<SimEvent>(), Step(1, entrance, outside, 0.05f)));
        Assert.Equal(new long[] { 100 }, doors.Triggers);
    }

    [Fact]
    public void AFigureOnAStreetSplineKeepsItsTargetUntilItLeavesTheStreet()
    {
        if (!MatchKit.Available) return;
        var doors = new Doors();
        var passes = new EntrancePasses { Buildings = doors };
        var entrance = new MapPos(10, 11);
        var outside = new MapPos(10, 12);
        var carrier = new EntityId(1);
        passes.Apply(Record(-1, new SimEvent[]
        {
            new BuildingAdded(new EntityId(100), null, 0, new MapPos(10, 10), default, AddReason.Placed, null, entrance, 0, 0),
            new EntityAdded(carrier, EntityKind.Settler, SettlerGood(SettlerType.Carrier), 0, outside, HexGrid.SampleVertex(outside), AddReason.Placed),
        }));
        // a new path on a street (CharacterMovement::SetPath: a spline): the refresh waits, so no target is found
        passes.Apply(Record(1, new SimEvent[] { new EntityStateChanged(carrier, 3), new SettlerPathChanged(carrier) },
            Step(1, outside, entrance, 0.5f, new EntityId(77))));
        Assert.Equal(-1, passes.TargetOf(1));
        Assert.Empty(doors.Triggers);
        // the next path is a free walk: the waiting refresh runs
        passes.Apply(Record(2, new SimEvent[] { new SettlerPathChanged(carrier) }, Step(1, outside, entrance, 0.5f)));
        Assert.Equal(100, passes.TargetOf(1));
        Assert.Equal(new long[] { 100 }, doors.Triggers);
    }

    [Fact]
    public void AWorkerUsesItsWorkplacesDoor()
    {
        if (!MatchKit.Available) return;
        var doors = new Doors();
        var passes = new EntrancePasses { Buildings = doors };
        var entrance = new MapPos(10, 11);
        var outside = new MapPos(10, 12);
        var worker = new EntityId(1);
        passes.Apply(Record(-1, new SimEvent[]
        {
            new BuildingAdded(new EntityId(100), null, 0, new MapPos(10, 10), default, AddReason.Placed, null, entrance, 0, 0),
            new EntityAdded(worker, EntityKind.Settler, SettlerGood(SettlerType.Worker), 0, outside, HexGrid.SampleVertex(outside), AddReason.Placed),
            new WorkplaceChanged(worker, new EntityId(100)),
        }));
        // walking to work (state 4): the workplace, taken once (CharacterWorker::UpdateTargetBuilding S 006c8c10)
        passes.Apply(Record(1, new SimEvent[] { new EntityStateChanged(worker, 4), new SettlerPathChanged(worker) }, Step(1, outside, entrance, 0.4f)));
        Assert.Equal(100, passes.TargetOf(1));
        Assert.Equal(new long[] { 100 }, doors.Triggers);
        // the workplace goes: the next refresh clears it
        passes.Apply(Record(2, new SimEvent[] { new WorkplaceChanged(worker, EntityId.None), new SettlerPathChanged(worker) }, Step(1, outside, entrance, 0.5f)));
        Assert.Equal(-1, passes.TargetOf(1));
    }

    [Fact]
    public void SettlersOfAMatchOpenTheDoorsOfTheBuildingsTheyEnter()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var doors = new DrawnBuildings();
        var passes = new EntrancePasses { Buildings = doors };
        var start = world.TakeEvents().ToArray();
        doors.Note(start);
        passes.Apply(new TickRecord(-1, false, start, null, -1));
        var motion = new List<MotionSample>();
        int entered = 0;
        for (int i = 0; i < 1500; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            var events = world.TakeEvents().ToArray();
            motion.Clear();
            world.CollectMotion(motion);
            doors.Note(events);
            foreach (var e in events)
                if (e is EntityRemoved r && r.Kind == EntityKind.Settler && r.Reason == RemoveReason.Entered) entered++;
            passes.Apply(new TickRecord(world.Tick, false, events, null, world.Tick, motion.ToArray()));
        }
        // settlers went into the start buildings, and the doors they passed are buildings of the world
        Assert.True(entered > 0, "no settler entered a building");
        Assert.True(doors.Triggers.Count > 0, "no door was triggered");
        Assert.All(doors.Triggers, b => Assert.Contains(b, doors.Buildings));
    }

    [Fact]
    public void EveryCarrierDeliveryOfAMatchFindsTheDoorOfItsBuilding()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var doors = new DrawnBuildings();
        var passes = new EntrancePasses { Buildings = doors };
        var start = world.TakeEvents().ToArray();
        doors.Note(start);
        passes.Apply(new TickRecord(-1, false, start, null, -1));
        var carriers = new HashSet<long>();
        var motion = new List<MotionSample>();
        // the buildings' door triggers by tick, to see that the building a carrier walks into is triggered while it walks
        var pending = new List<(long Carrier, long Building, int Tick, int Seen)>();
        int deliveries = 0, opened = 0;
        // the walk into the building is the step to its entrance, whose progress passes the door's distance: a flat step takes
        // 17-19 ticks (SettlerMatchTests), so a door still shut after about two steps was missed
        const int DoorWithinTicks = 40;
        for (int i = 0; i < 2500; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            var events = world.TakeEvents().ToArray();
            motion.Clear();
            world.CollectMotion(motion);
            doors.Note(events);
            foreach (var e in events)
                if (e is EntityAdded a && a.Kind == EntityKind.Settler && (a.Type?.Definition as GoodDef)?.SettlerType == SettlerType.Carrier)
                    carriers.Add(a.Id.Value);
            passes.Apply(new TickRecord(world.Tick, false, events, null, world.Tick, motion.ToArray()));
            foreach (var e in events)
                if (e is EntityStateChanged { State: 0x13 } s && carriers.Contains(s.Entity.Value))
                {
                    // EnterBuilding: the building at the step's destination cell is the carrier's target at once
                    long building = passes.TargetOf(s.Entity.Value);
                    Assert.NotEqual(-1, building);
                    deliveries++;
                    pending.Add((s.Entity.Value, building, world.Tick, doors.TriggersOf(building)));
                }
            for (int k = pending.Count - 1; k >= 0; k--)
                if (doors.TriggersOf(pending[k].Building) > pending[k].Seen) { opened++; pending.RemoveAt(k); }
                else if (world.Tick - pending[k].Tick > DoorWithinTicks) Assert.Fail($"carrier {pending[k].Carrier} entered building {pending[k].Building} at tick {pending[k].Tick} without opening its door");
        }
        Assert.True(deliveries > 0, "no carrier entered a building");
        Assert.True(opened > 0);
    }

    // the buildings the world added, drawn with the shipped default distances
    sealed class DrawnBuildings : IBuildingEntrances
    {
        public readonly HashSet<long> Buildings = new();
        public readonly List<long> Triggers = new();

        public void Note(IEnumerable<SimEvent> events)
        {
            foreach (var e in events)
                if (e is BuildingAdded b) Buildings.Add(b.Id.Value);
                else if (e is EntityRemoved r && r.Kind == EntityKind.Building) Buildings.Remove(r.Id.Value);
        }

        public (float Enter, float Leave)? EntranceDistances(long building) => Buildings.Contains(building) ? (0.3f, 0f) : null;
        public bool Door(long building) { Triggers.Add(building); return true; }
        public int TriggersOf(long building) => Triggers.Count(b => b == building);
    }

    // ── the footsteps (S 006904f0, S 006903f0) ──

    [Fact]
    public void AWalkingFigureNearTheCameraStepsEveryHalfSecondOfAnimationTime()
    {
        var steps = new FootstepClock();
        float interval = FootstepClock.StepSeconds / 1.0f;
        // not yet near: the level is 0, the first update steps (accumulator 1.0 ≥ 0.5) but is silent
        Assert.False(steps.Step(true, 0.02f, interval, true));
        Assert.Equal(0.52f, steps.Accumulator, 5);
        steps.UpdateProximity(true, 49f);
        Assert.Equal(5, steps.Proximity);
        // then a step each time the accumulator reaches the interval
        int played = 0;
        for (int i = 0; i < 100; i++)
        {
            if (steps.Step(true, 0.02f, interval, true)) played++;
            steps.UpdateProximity(true, 49f);
        }
        // the walk's first frames step twice in a row (1.0 + dt, then 0.5 + 2 dt), then every 0.5 s: 0.52 + 2.0 s holds 5
        Assert.Equal(5, played);
        Assert.Equal(100, steps.Proximity);                       // +5 per frame, capped
        // exactly 50 holds the level; beyond it, or hidden, it falls by 3
        steps.UpdateProximity(true, 50f);
        Assert.Equal(100, steps.Proximity);
        steps.UpdateProximity(true, 50.5f);
        steps.UpdateProximity(false, 1f);
        Assert.Equal(94, steps.Proximity);
        // a hidden figure is silent; a standing one resets its accumulator to 1.0
        Assert.False(steps.Step(true, 0.5f, interval, false));
        Assert.False(steps.Step(false, 0.02f, interval, true));
        Assert.Equal(1f, steps.Accumulator);
        for (int i = 0; i < 40; i++) steps.UpdateProximity(true, 1000f);
        Assert.Equal(0, steps.Proximity);
    }

    // ── the ambient emitters (S 005366f0, S 0078c320) ──

    [Fact]
    public void AMapsAmbientRecordsBecomeEmittersAtTheirCellsOnTheGround()
    {
        if (!MatchKit.Available) return;
        // the shipped free-game maps that place ambient sounds
        var maps = MatchKit.FreeGameMaps.Select(n => (Name: n, MatchKit.Map(n).Map)).Where(m => m.Map.Ambients.Count > 0).ToList();
        Assert.NotEmpty(maps);
        log.WriteLine(string.Join(", ", maps.Select(m => $"{m.Name} {m.Map.Ambients.Count}")));
        var map = maps[0].Map;
        var emitters = MapAmbients.Emitters(map.Ambients, c => new Vector3(c.X * 6f, 12.5f, c.Y * 5.2f)).ToList();
        Assert.Equal(map.Ambients.Count, emitters.Count);
        Assert.All(emitters, e => Assert.Equal(0f, e.At.Y));
        Assert.Equal(map.Ambients.Select(a => a.Type), emitters.Select(e => e.Sound));
        Assert.Equal(new Vector3(map.Ambients[0].Cell.X * 6f, 0, map.Ambients[0].Cell.Y * 5.2f), emitters[0].At);
        // every record names a sound of the registry, which the emitter manager plays
        var library = SoundLibrary.FromRegistry(MatchKit.Registry, r => r);
        Assert.All(emitters, e => Assert.NotNull(library.Get(e.Sound)));
        var output = new FakeOutput();
        var system = new SoundSystem(library, output, AudioKit.Rules, new Random(1));
        foreach (var (sound, at) in emitters) system.Emitters.Add(sound, at);
        Assert.Equal(emitters.Count, system.Emitters.Emitters.Count);
        output.ListenerPosition = emitters[0].At;
        system.Update(0.1f);
        int distinct = emitters.Select(e => e.Sound).Distinct().Count();
        Assert.Equal(Math.Min(SoundEmitterManager.Nearest, distinct), system.Emitters.Channels.Count);
        Assert.All(output.Channels.Values, c => Assert.Equal(AudioBuses.Ambience, c.Bus));
    }
}
