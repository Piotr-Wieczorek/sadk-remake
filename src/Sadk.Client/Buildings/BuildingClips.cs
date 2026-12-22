using Core.Game.Rendering.Clips;
using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A drawn building's clips (renderer.md §13): the door and the work slot, each an animation player on the type's skeleton
/// with the events of the clip it plays (<see cref="ClipEventRunner"/>, new for each play as
/// <c>AnimatedVisual::PlayAnimationWithEffects</c> S 006d8670 makes them: made, or the slot's last ones re-armed for the same
/// clip), the door's cycle (<c>Building::TriggerWorkCycle</c>
/// S 006aa640) and the one-shot of the work slot (<c>Building +0x20</c> start, <c>+0x24</c> seconds left, <c>+0x2c</c>
/// playing). The players stop while no camera sees the building and are set to the clock's point when it comes back; a
/// clip's local time is the clock's time since its start times the global speed and its own speed.
/// </summary>
internal sealed class BuildingClips : IClipPlaces
{
    readonly BuildingNode node;
    readonly BuildingParts parts;
    readonly BuildingDescriptor descriptor;
    readonly float globalSpeed;
    readonly Func<BuildingClip, ClipEventRunner?> eventsOf;
    // the bone nodes the events follow
    Dictionary<string, Node3D>? slots;
    ClipEventRunner? doorEvents, workEvents;
    BuildingClip? doorEventsClip, workEventsClip;
    // each slot's last events after their clip ended: the same clip played again on the slot takes them re-armed
    // (ClipEventRunner.Rearm) instead of new ones (a door opens and closes all the time, a workshop repeats its work clip)
    (BuildingClip Clip, ClipEventRunner Events)? doorEnded, workEnded;
    double doorStart, workStart;
    float workSpeed = 1, workOffset;

    /// <param name="node">the building's node</param>
    /// <param name="parts">its parts (the skeleton the clips play on)</param>
    /// <param name="visual">its type (the clips and their descriptors)</param>
    /// <param name="globalSpeed"><c>g_AnimTimeScale</c> S 00884a6c</param>
    /// <param name="eventsOf">the events of a clip as it starts, placed by this (<see cref="IClipPlaces"/>)</param>
    public BuildingClips(BuildingNode node, BuildingParts parts, BuildingVisual visual, float globalSpeed,
        Func<BuildingClip, ClipEventRunner?> eventsOf)
    {
        this.node = node;
        this.parts = parts;
        descriptor = visual.Descriptor;
        this.globalSpeed = globalSpeed;
        this.eventsOf = eventsOf;
        if (parts.Skeleton is null) return;
        DoorPlayer = Player("DoorPlayer", visual.DoorClips);
        WorkPlayer = Player("WorkPlayer", visual.WorkClips);
    }

    public AnimationPlayer? DoorPlayer { get; }
    public AnimationPlayer? WorkPlayer { get; }

    /// <summary>
    /// The door (<c>TriggerWorkCycle</c> S 006aa640, the door step of <c>Building::Update</c> S 006abcf0).
    /// </summary>
    public DoorCycle Door { get; } = new();

    /// <summary>
    /// <c>Building +0x2c</c>: the work slot's one-shot plays.
    /// </summary>
    public bool WorkRunning { get; private set; }

    /// <summary>
    /// <c>Building +0x24</c>: the one-shot's seconds left (float, counted down per logic tick).
    /// </summary>
    public float WorkRemaining { get; private set; }

    /// <summary>
    /// Whether a clip's events are made (the door's stay after its clip ended, until the next clip on the slot).
    /// </summary>
    public bool HasEvents => doorEvents is not null || workEvents is not null;

    /// <summary>
    /// A door clip by its name (<c>DoorOpen</c>, <c>DoorClose</c>, a mod's door clip) from now; without a door player only the
    /// slot's events go.
    /// </summary>
    public void PlayDoor(string clip, double now)
    {
        if (DoorPlayer is not null) Play(DoorPlayer, clip, now, 0, 1);
        else EndDoorEvents();
    }

    /// <summary>
    /// <c>Building::PlayOneShotAnimation</c> S 006aa6f0: unless the one-shot plays already (+0x2c), the clip starts (a model,
    /// not under construction, a clip of the type: gfxDesc +0x88) at the given speed, and the one-shot plays (+0x2c = 1) with
    /// or without a clip; either way the start (+0x20 = now − offset) and the seconds left (+0x24 = duration) are set anew.
    /// The original plays its <c>Working</c> clip; a mod plays a work clip of its own by its name.
    /// </summary>
    public void StartWork(double now, float duration, float offset, float speed, bool underConstruction, string clip = BuildingClip.Working)
    {
        if (!WorkRunning)
        {
            if (!underConstruction && WorkPlayer is not null)
            {
                workSpeed = speed;
                workOffset = offset;
                Play(WorkPlayer, clip, now - offset, offset, speed);
            }
            WorkRunning = true;
        }
        workStart = now - offset;
        WorkRemaining = duration;
    }

    /// <summary>
    /// <c>Building::Update</c> S 006abcf0: while the one-shot plays (+0x2c), remaining (+0x24) −= dt in float; at 0 or below
    /// the slot's clip is removed (the bones keep its last pose, animation-models.md §3.5), its events with it, and the
    /// one-shot's state cleared.
    /// </summary>
    public void CountDown(float dt)
    {
        if (!WorkRunning) return;
        WorkRemaining -= dt;
        if (WorkRemaining > 0f) return;
        WorkRunning = false;
        WorkRemaining = 0f;
        WorkPlayer?.Stop(true);
        node.WorkClip = "";
        EndWorkEvents();
    }

    /// <summary>
    /// Both slots stop, their events with them (a building site plays no clip).
    /// </summary>
    public void Stop()
    {
        EndEvents();
        WorkRunning = false;
        DoorPlayer?.Stop(true);
        WorkPlayer?.Stop(true);
        node.DoorClip = node.WorkClip = "";
    }

    /// <summary>
    /// The clips' events go (the building goes).
    /// </summary>
    public void EndEvents()
    {
        EndDoorEvents();
        EndWorkEvents();
    }

    /// <summary>
    /// Whether an event of either slot waits to start now (the caller's enabled flag decides then).
    /// </summary>
    public bool Due(double now) =>
        doorEvents?.Due(DoorTime(now)) == true || WorkRunning && workEvents?.Due(WorkTime(now)) == true;

    /// <summary>
    /// Every frame, in view or not (<c>BuildingRenderer::Update</c> S 0069ff70 updates every active building's model, whose
    /// animation callback S 006d8570 ticks the events): each slot's events by its clip's local time, started only while the
    /// model is enabled.
    /// </summary>
    public void TickEvents(double now, bool enabled)
    {
        doorEvents?.Tick(now, DoorTime(now), globalSpeed, enabled);
        if (WorkRunning) workEvents?.Tick(now, WorkTime(now), globalSpeed * workSpeed, enabled);
    }

    /// <summary>
    /// Back in view: each running clip shows where it would be by now (a play-once clip holds its last key).
    /// </summary>
    public void Resume(double now)
    {
        Seek(DoorPlayer, DoorTime(now));
        Seek(WorkPlayer, WorkTime(now));

        static void Seek(AnimationPlayer? p, double t)
        {
            if (p is null) return;
            p.Active = true;
            string current = p.CurrentAnimation;
            if (current.Length == 0) return;
            p.Seek(Math.Clamp(t, 0, p.CurrentAnimationLength), true);
        }
    }

    /// <summary>
    /// Out of every camera's view: the players stop (the clock keeps the clips' time, <see cref="Resume"/>).
    /// </summary>
    public void Pause()
    {
        if (DoorPlayer is not null) DoorPlayer.Active = false;
        if (WorkPlayer is not null) WorkPlayer.Active = false;
    }

    /// <summary>
    /// The key of a slot of this building (the only owner asked for): its place in <see cref="slotNames"/>, −1 for none.
    /// </summary>
    public int SlotOf(long owner, string? slot)
    {
        if (string.IsNullOrEmpty(slot)) return -1;
        slotNames ??= new List<string>();
        int key = slotNames.IndexOf(slot);
        if (key >= 0) return key;
        slotNames.Add(slot);
        return slotNames.Count - 1;
    }

    // the slots the building's events named, each once
    List<string>? slotNames;

    /// <summary>
    /// Where an event of a slot is: under its bone's node when the skeleton has the bone (made on first use), else under the
    /// building's node; null once the node is gone.
    /// </summary>
    public ClipPlace? PlaceOf(long owner, int slot)
    {
        var n = Slot(slot < 0 ? null : slotNames![slot]);
        return GodotObject.IsInstanceValid(n) ? new ClipPlace(n, Transform3D.Identity) : null;
    }

    // the door clip's local time: the global speed times the time since its start
    float DoorTime(double now) => (float)(globalSpeed * (now - doorStart));

    // the work clip's: from its offset at the global speed times its own speed
    float WorkTime(double now) => (float)(globalSpeed * workOffset + globalSpeed * workSpeed * (now - workStart - workOffset));

    AnimationPlayer? Player(string name, AnimationLibrary? clips)
    {
        if (clips is null) return null;
        var p = new AnimationPlayer { Name = name, RootNode = "..", Active = true };
        p.AddAnimationLibrary("", clips);
        node.AddChild(p);
        return p;
    }

    // a clip on a slot from `start` (presentation time), `offset` seconds into it, at `speed` times the global speed; the slot's
    // previous clip and its events go first, the new clip's events are made
    void Play(AnimationPlayer player, string clip, double start, float offset, float speed)
    {
        bool door = player == DoorPlayer;
        if (door) EndDoorEvents();
        else EndWorkEvents();
        var name = NameOf(clip);
        if (!player.HasAnimation(name)) return;
        var c = descriptor.Clip(clip);
        ref var ended = ref door ? ref doorEnded : ref workEnded;
        ClipEventRunner? events = null;
        if (c is not null && ended is { } last && last.Clip == c && last.Events.Rearm())
        {
            events = last.Events;
            ended = null;
        }
        else if (c is not null) events = eventsOf(c);
        player.Stop(true);
        player.SpeedScale = globalSpeed * speed;
        player.Play(name);
        player.Seek(globalSpeed * offset, true);
        if (door)
        {
            doorStart = start;
            node.DoorClip = clip;
            doorEvents = events;
            doorEventsClip = c;
        }
        else
        {
            node.WorkClip = clip;
            workEvents = events;
            workEventsClip = c;
        }
        player.Active = node.InView;
    }

    // the clips' names as Godot's StringName, made once per name (main thread): a string passed where Godot takes a StringName
    // makes a new one per call, a tracked object with a finalizer, and doors open and close all the time. As many as there are
    // names played.
    static readonly Dictionary<string, StringName> names = new(StringComparer.Ordinal);

    static StringName NameOf(string clip)
    {
        if (!names.TryGetValue(clip, out var name)) names[clip] = name = new StringName(clip);
        return name;
    }

    void EndDoorEvents()
    {
        if (doorEvents is { } events)
        {
            events.End();
            if (doorEventsClip is { } clip) doorEnded = (clip, events);
        }
        doorEvents = null;
    }

    void EndWorkEvents()
    {
        if (workEvents is { } events)
        {
            events.End();
            if (workEventsClip is { } clip) workEnded = (clip, events);
        }
        workEvents = null;
    }

    // the node an event follows: its slot's bone when the skeleton has it, else the building
    Node3D Slot(string? slot)
    {
        if (string.IsNullOrEmpty(slot) || parts.Skeleton is not { } sk || sk.FindBone(slot) < 0) return node;
        slots ??= new Dictionary<string, Node3D>(StringComparer.Ordinal);
        if (slots.TryGetValue(slot, out var n) && GodotObject.IsInstanceValid(n)) return n;
        var a = new BoneAttachment3D { Name = $"Fx {slot}", BoneName = slot };
        sk.AddChild(a);
        slots[slot] = a;
        return a;
    }
}
