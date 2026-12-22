using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Clips;

/// <summary>
/// Where an event of a playing clip is (<c>EventBase::GetWorldTransform</c>: its <c>slot</c> bone's world matrix, the model's
/// own without a slot): <paramref name="At"/> in the space of <paramref name="Owner"/>, the node the event's effects hang
/// under (null: the world's space, the effects free of any node).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct ClipPlace(Node3D? Owner, Transform3D At)
{
    /// <summary>
    /// The place in the world, or null when its owner has left the tree.
    /// </summary>
    public Vector3? WorldPosition =>
        Owner is null ? At.Origin : GodotObject.IsInstanceValid(Owner) && Owner.IsInsideTree() ? Owner.GlobalTransform * At.Origin : null;
}

/// <summary>
/// The places of the clip events of many models, asked by owner and slot: what a model's clips pass to
/// <see cref="ClipEventRunner.Of(IReadOnlyList{AnimationEvent}, ClipEventContext, IClipPlaces, long)"/> and a clip event kind
/// passes on to its event (<see cref="ClipEventKind.Make"/>), where a delegate per event would be made at every play of a clip
/// (the characters start clips all the time). One object serves every owner.
/// </summary>
[ModApi(Since = "0.4")]
public interface IClipPlaces
{
    /// <summary>
    /// The key of a slot of <paramref name="owner"/>'s model, asked once when an event is made (a bone's index; the model
    /// itself for no slot), and passed back to <see cref="PlaceOf"/>.
    /// </summary>
    int SlotOf(long owner, string? slot);

    /// <summary>
    /// The place of <paramref name="owner"/>'s slot now; null when the owner is gone.
    /// </summary>
    ClipPlace? PlaceOf(long owner, int slot);
}

/// <summary>
/// One timed event of a playing clip, <c>S2CG::EventBase</c> (sadk-resurrected docs/sim/animation-models.md §3.12,
/// audio.md §3.9): its descriptor's <c>start</c> (+0x04) and <c>duration</c> (+0x08) on the clip's local time, whether it
/// has started (+0x18) and whether it is still ticked (+0x20); <see cref="ClipEventRunner.Tick"/> drives it.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class ClipEvent
{
    protected ClipEvent(float start, float duration)
    {
        Start = start;
        Duration = duration;
    }

    public float Start { get; }
    public float Duration { get; }

    /// <summary>
    /// <c>EventBase +0x18</c>: started by the runner.
    /// </summary>
    public bool Started { get; internal set; }

    /// <summary>
    /// <c>EventBase +0x20</c>: ticked; false once its update returned false.
    /// </summary>
    public bool Active { get; internal set; } = true;

    /// <summary>
    /// The event's <c>Start(time, localTime)</c> (vftable slot 1).
    /// </summary>
    /// <param name="now">the presentation time of the frame</param>
    /// <param name="localTime">the clip's local time now</param>
    /// <param name="rate">the clip's local seconds per presentation second (its speed times <c>g_AnimTimeScale</c>)</param>
    protected internal abstract void Begin(double now, float localTime, float rate);

    /// <summary>
    /// The event's <c>Update(localTime)</c> (vftable slot 2): whether it stays active.
    /// </summary>
    protected internal abstract bool Update(float localTime);

    /// <summary>
    /// The event's destructor (vftable slot 0), when its clip goes.
    /// </summary>
    protected internal abstract void Destroy();

    /// <summary>
    /// Made as new after its destructor ran, for its clip played again on the same model (<see cref="ClipEventRunner.Rearm"/>):
    /// not started, active, and the kind's own state as its constructor left it; false for a kind that cannot (a mod's), whose
    /// events are made anew.
    /// </summary>
    internal bool Rearm()
    {
        if (!RearmOwn()) return false;
        Started = false;
        Active = true;
        return true;
    }

    // the kind's own state as new (the base game's kinds), or false
    private protected virtual bool RearmOwn() => false;
}

/// <summary>
/// A <c>&lt;Particle start duration name slot offset&gt;</c> event, <c>S2CG::ParticleEvent</c> (particles.md §3.13): its start
/// (<c>ParticleEvent::Start</c> S 006b05e0) starts the effect at the event's place plus the <c>offset</c> turned by the place's
/// rotation, turned by that rotation too (<c>StartByIndex</c> with the quaternion of the world matrix), dated to the event's
/// own moment, <c>start / rate</c> after the clip's start (the clock's time minus the event's lateness); an event without a
/// duration lets the effect go at once (<c>Stop(false)</c>: one with <c>maxLoops &gt; 0</c> runs out, an endless one stays).
/// Every frame its update (<c>ParticleEvent::Update</c> S 006b0710) moves and turns the effect with its place
/// (<c>SetEmitterPositionAndColor</c> S 00696450) while the emitter lives, and at <c>start + duration</c> of an event with a
/// duration ends its births (<c>SetEmitterLooping(false)</c> S 00696480) and the event. Its destructor S 006b0250 stops what
/// still emits (<c>Particles::Stop(true)</c> S 00696400, then <c>Particles::dtor</c> S 00696570).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ClipParticleEvent : ClipEvent
{
    readonly IParticles particles;
    readonly string effect;
    readonly Vector3 offset;
    // the event's place: an owner's slot of shared places
    readonly IClipPlaces places;
    readonly long owner;
    readonly int slot;

    /// <param name="particles">the renderer's particles the effect is started on</param>
    /// <param name="e">the descriptor: <c>start</c>, <c>duration</c> (0 when absent), <c>name</c> and <c>offset</c> (S 006b09f0)</param>
    /// <param name="places">the places the event's is asked of</param>
    /// <param name="owner">the event's model among them</param>
    /// <param name="slot">its slot's key (<see cref="IClipPlaces.SlotOf"/>)</param>
    public ClipParticleEvent(IParticles particles, AnimationEvent e, IClipPlaces places, long owner, int slot) : base(e.Start, e.Duration)
    {
        this.particles = particles;
        this.places = places;
        this.owner = owner;
        this.slot = slot;
        effect = e.Name;
        // the original's axes: Godot's z is its negation
        offset = e.Offset is { Length: 3 } o ? new Vector3(o[0], o[1], -o[2]) : Vector3.Zero;
    }

    /// <summary>
    /// The effect it started, or null (none yet, unknown, the detail off or the budget full).
    /// </summary>
    public IEffectHandle? Emitter { get; private set; }

    protected internal override void Begin(double now, float localTime, float rate)
    {
        if (places.PlaceOf(owner, slot) is not { } p) return;
        // the event's own moment: the clock's time minus its lateness on the clip's local time
        double at = rate > 0 ? now - (localTime - Start) / rate : now;
        Emitter = particles.Start(effect, p.Owner, Turned(p.At), at);
        if (Emitter is not null && Duration == 0f) particles.Stop(Emitter, immediate: false);
    }

    protected internal override bool Update(float localTime)
    {
        if (Emitter is not { Alive: true } em) return false;
        if (Duration > 0f && localTime >= Start + Duration)
        {
            particles.Stop(em, immediate: true);
            return false;
        }
        if (places.PlaceOf(owner, slot) is { } p) em.TurnTo(Turned(p.At));
        return true;
    }

    protected internal override void Destroy()
    {
        if (Emitter is { Alive: true } em) particles.Stop(em, immediate: true);
    }

    private protected override bool RearmOwn()
    {
        Emitter = null;
        return true;
    }

    // the place's position plus the offset turned by its rotation, and that rotation (Quaternion::FromMatrix44, RotateVec3)
    Transform3D Turned(Transform3D at)
    {
        var turn = EffectEmitter.RotationOf(at.Basis);
        return new Transform3D(turn, at.Origin + turn * offset);
    }
}

/// <summary>
/// The events of one clip playing on a model: the events <c>AnimatedVisual::PlayAnimationWithEffects</c> S 006d8670 makes
/// once per play of the clip (from <c>EffectScriptMgr::FindAnimEvents</c> S 006d8610), in descriptor order, ticked every
/// frame by <c>AnimatedVisual::Callback_OnAnimUpdate</c> S 006d8570 through <c>EventBase::Tick</c> S 006b00f0, and destroyed
/// with the clip (<c>AnimatedVisual::RemoveAnimation</c> S 006d8500). Buildings and characters play their clips through the
/// same visual, so both use this runner. Each of the clip's events is made by the clip event kind of its element's name
/// (<see cref="ClipEventKinds"/>); the original's closed list of <c>Sound</c>, <c>Particle</c> and <c>Item</c> is the
/// registry's base entries (its <c>Item</c> not made: <c>[TODO] S 006b0800</c>).
/// <code><![CDATA[
/// var events = ClipEventRunner.Of(clip.Events, context, places, id);
/// events?.Tick(now, localTime, rate, enabled);   // every frame
/// events?.End();                                  // the clip goes
/// ]]></code>
/// <para>
/// The caller computes the clip's local time, <c>(time − eventStart) · g_AnimTimeScale</c> with the clip's speed and offset as
/// it plays the clip, and passes the visual's enabled flag (<c>+0x50</c>), without which no event starts.
/// </para>
/// <list type="table">
/// <listheader><term>original</term><description>state</description></listheader>
/// <item><term><c>EventBase::Tick</c> S 006b00f0</term><description>complete: <see cref="Tick"/>, the local time the caller's</description></item>
/// <item><term><c>Callback_OnAnimUpdate</c> S 006d8570</term><description>complete for the events (the time base is the
/// caller's clip time)</description></item>
/// <item><term><c>PlayAnimationWithEffects</c> S 006d8670</term><description>the events' part: <see cref="Of(IReadOnlyList{AnimationEvent}, ClipEventContext, IClipPlaces, long)"/> per play; the
/// clip itself is the caller's</description></item>
/// <item><term><c>RemoveAnimation</c> S 006d8500</term><description>the events' part: <see cref="End"/></description></item>
/// <item><term><c>ParticleEvent::Start</c> S 006b05e0, <c>::Update</c> S 006b0710, dtor S 006b0250</term><description>complete:
/// <see cref="ClipParticleEvent"/></description></item>
/// <item><term><c>SoundEvent::Start</c> S 006b0550, <c>::Update</c> S 006b01f0, dtor S 006b0180</term><description>complete:
/// <see cref="ClipSoundEvent"/></description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ClipEventRunner
{
    readonly ClipEvent[] events;

    /// <summary>
    /// A runner over events made by the caller (a mod's own kind of event, derived from <see cref="ClipEvent"/>), in the order
    /// they are ticked.
    /// </summary>
    public ClipEventRunner(IEnumerable<ClipEvent> events) => this.events = events.ToArray();

    // a runner over an array made for it alone (Of): no copy
    ClipEventRunner(ClipEvent[] events) => this.events = events;

    /// <summary>
    /// The events in descriptor order.
    /// </summary>
    public IReadOnlyList<ClipEvent> Events => events;

    /// <summary>
    /// The events of a clip's list on <paramref name="owner"/>'s model, each made by the clip event kind of its element's name
    /// (<see cref="ClipEventKinds"/>: <c>&lt;Sound&gt;</c> and <c>&lt;Particle&gt;</c> the base game's, a mod's own kinds beside
    /// them) and placed by <paramref name="places"/> at its slot (null or empty: the model itself), without a delegate or a
    /// closure per event. A kind that makes nothing (no sounds, no particle layer, no effect named) is left out, and so is an
    /// event of a kind without an entry (reported once by the context). Null when the clip has none.
    /// </summary>
    public static ClipEventRunner? Of(IReadOnlyList<AnimationEvent> events, ClipEventContext context, IClipPlaces places, long owner)
    {
        // an array only when the clip has events here: a runner is made per play of a clip with events
        ClipEvent[]? made = null;
        int count = 0;
        for (int k = 0; k < events.Count; k++)
        {
            var e = events[k];
            // the slot is looked up only for an event that is made
            if (context.KindOf(e.Kind) is not { } kind || !kind.Makes(context, e)) continue;
            if (kind.Make(context, e, places, owner, places.SlotOf(owner, e.Slot)) is not { } ev) continue;
            made ??= new ClipEvent[events.Count - k];
            made[count++] = ev;
        }
        if (made is null) return null;
        if (count < made.Length) Array.Resize(ref made, count);
        return new ClipEventRunner(made);
    }

    /// <summary>
    /// <see cref="Of(IReadOnlyList{AnimationEvent}, ClipEventContext, IClipPlaces, long)"/> for one model whose places are
    /// functions: <paramref name="placeOf"/> gives the function of a slot once per event made, which answers the slot's place
    /// now. For a caller with a model of its own; a layer of many models passes its <see cref="IClipPlaces"/>.
    /// </summary>
    public static ClipEventRunner? Of(IReadOnlyList<AnimationEvent> events, ClipEventContext context, Func<string?, Func<ClipPlace?>> placeOf) =>
        Of(events, context, new PlaceFunctions(placeOf), 0);

    // one model's places as functions, one per event made: the slot's key is its function's index
    sealed class PlaceFunctions(Func<string?, Func<ClipPlace?>> placeOf) : IClipPlaces
    {
        readonly List<Func<ClipPlace?>> functions = new();

        public int SlotOf(long owner, string? slot)
        {
            functions.Add(placeOf(slot));
            return functions.Count - 1;
        }

        public ClipPlace? PlaceOf(long owner, int slot) => functions[slot]();
    }

    /// <summary>
    /// Whether an event waits to start by <paramref name="localTime"/> (the caller's enabled flag decides then).
    /// </summary>
    public bool Due(float localTime)
    {
        foreach (var e in events)
            if (e.Active && !e.Started && e.Start <= localTime) return true;
        return false;
    }

    /// <summary>
    /// <c>EventBase::Tick(time, enabled)</c> S 006b00f0 for every event: an inactive one is skipped; one not started starts once
    /// <c>start &lt;= localTime</c> while <paramref name="allowStart"/>; a started one is updated in the same tick and stays
    /// active while its update says so.
    /// </summary>
    /// <param name="now">the presentation time of the frame</param>
    /// <param name="localTime">the clip's local time</param>
    /// <param name="rate">the clip's local seconds per presentation second</param>
    /// <param name="allowStart">the visual's enabled flag</param>
    public void Tick(double now, float localTime, float rate, bool allowStart)
    {
        foreach (var e in events)
        {
            if (!e.Active) continue;
            if (e.Start <= localTime && allowStart && !e.Started)
            {
                e.Begin(now, localTime, rate);
                e.Started = true;
            }
            if (!e.Started) continue;
            e.Active = e.Update(localTime);
        }
    }

    /// <summary>
    /// The clip goes: every event's destructor (<c>RemoveAnimation</c> S 006d8500 deletes them all).
    /// </summary>
    public void End()
    {
        foreach (var e in events) e.Destroy();
    }

    /// <summary>
    /// After <see cref="End"/>, the same events as new for the clip played again on the same model, in the place of the events
    /// <c>PlayAnimationWithEffects</c> makes per play (a runner per play of a clip was the clip events' garbage: the events and
    /// the array); false when an event cannot be (<see cref="ClipEvent.Rearm"/>), and the caller makes them anew.
    /// </summary>
    internal bool Rearm()
    {
        foreach (var e in events)
            if (!e.Rearm()) return false;
        return true;
    }
}
