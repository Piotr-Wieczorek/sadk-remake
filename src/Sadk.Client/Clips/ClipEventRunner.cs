using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Clips;

/// <summary>
/// Where an event of a playing clip is (<c>EventBase::GetWorldTransform</c>: its <c>slot</c> bone's world matrix, the model's
/// own without a slot): <paramref name="At"/> in the space of <paramref name="Owner"/>, the node the event's effects hang
/// under (null: the world's space, the effects free of any node).
/// </summary>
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
/// <see cref="ClipEventRunner.Of(IEnumerable{AnimationEvent}, WorldSounds?, IParticles?, IClipPlaces, long)"/> where a delegate
/// per event would be made at every play of a clip (the characters start clips all the time). One object serves every owner.
/// </summary>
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
public sealed class ClipParticleEvent : ClipEvent
{
    readonly IParticles particles;
    readonly string effect;
    readonly Vector3 offset;
    // the event's place: a delegate, or an owner's slot of shared places
    readonly Func<ClipPlace?>? place;
    readonly IClipPlaces? places;
    readonly long owner;
    readonly int slot;

    /// <param name="particles">the renderer's particles the effect is started on</param>
    /// <param name="e">the descriptor: <c>start</c>, <c>duration</c> (0 when absent), <c>name</c> and <c>offset</c> (S 006b09f0)</param>
    /// <param name="place">the event's place now; null when its model is gone</param>
    public ClipParticleEvent(IParticles particles, AnimationEvent e, Func<ClipPlace?> place) : this(particles, e) => this.place = place;

    /// <param name="particles">the renderer's particles the effect is started on</param>
    /// <param name="e">the descriptor: <c>start</c>, <c>duration</c> (0 when absent), <c>name</c> and <c>offset</c> (S 006b09f0)</param>
    /// <param name="places">the places the event's is asked of</param>
    /// <param name="owner">the event's model among them</param>
    /// <param name="slot">its slot's key (<see cref="IClipPlaces.SlotOf"/>)</param>
    public ClipParticleEvent(IParticles particles, AnimationEvent e, IClipPlaces places, long owner, int slot) : this(particles, e)
    {
        this.places = places;
        this.owner = owner;
        this.slot = slot;
    }

    ClipParticleEvent(IParticles particles, AnimationEvent e) : base(e.Start, e.Duration)
    {
        this.particles = particles;
        effect = e.Name;
        // the original's axes: Godot's z is its negation
        offset = e.Offset is { Length: 3 } o ? new Vector3(o[0], o[1], -o[2]) : Vector3.Zero;
    }

    ClipPlace? Place() => places is not null ? places.PlaceOf(owner, slot) : place!();

    /// <summary>
    /// The effect it started, or null (none yet, unknown, the detail off or the budget full).
    /// </summary>
    public IEffectHandle? Emitter { get; private set; }

    protected internal override void Begin(double now, float localTime, float rate)
    {
        if (Place() is not { } p) return;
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
        if (Place() is { } p) em.TurnTo(Turned(p.At));
        return true;
    }

    protected internal override void Destroy()
    {
        if (Emitter is { Alive: true } em) particles.Stop(em, immediate: true);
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
/// same visual, so both use this runner.
/// <code><![CDATA[
/// var events = ClipEventRunner.Of(clip.Events, sounds, particles, slot => () => PlaceOf(slot));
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
/// <item><term><c>PlayAnimationWithEffects</c> S 006d8670</term><description>the events' part: <see cref="Of"/> per play; the
/// clip itself is the caller's</description></item>
/// <item><term><c>RemoveAnimation</c> S 006d8500</term><description>the events' part: <see cref="End"/></description></item>
/// <item><term><c>ParticleEvent::Start</c> S 006b05e0, <c>::Update</c> S 006b0710, dtor S 006b0250</term><description>complete:
/// <see cref="ClipParticleEvent"/></description></item>
/// <item><term><c>SoundEvent::Start</c> S 006b0550, <c>::Update</c> S 006b01f0, dtor S 006b0180</term><description>complete:
/// <see cref="ClipSoundEvent"/></description></item>
/// </list>
/// </summary>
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
    /// The events of a clip's <c>&lt;Sound&gt;</c> and <c>&lt;Particle&gt;</c> list, each placed by <paramref name="placeOf"/> of its
    /// slot (null or empty: the model itself); a kind without its service (no sounds, no particle layer) is left out. Null
    /// when the clip has none.
    /// </summary>
    public static ClipEventRunner? Of(IEnumerable<AnimationEvent> list, WorldSounds? sounds, IParticles? particles,
        Func<string?, Func<ClipPlace?>> placeOf)
    {
        // counted first, then made into an array of that length: a runner is made per play of a clip with events
        var events = list as IReadOnlyList<AnimationEvent> ?? list.ToArray();
        int count = 0;
        for (int k = 0; k < events.Count; k++)
            if (Makes(events[k], sounds, particles)) count++;
        if (count == 0) return null;
        var made = new ClipEvent[count];
        int i = 0;
        for (int k = 0; k < events.Count; k++)
        {
            var e = events[k];
            if (Makes(e, sounds, particles))
                made[i++] = e.Kind == "Sound" ? SoundOf(sounds!, e, placeOf(e.Slot)) : new ClipParticleEvent(particles!, e, placeOf(e.Slot));
        }
        return new ClipEventRunner(made);

        static ClipSoundEvent SoundOf(WorldSounds sounds, AnimationEvent e, Func<ClipPlace?> place) =>
            new(sounds, e.Start, e.Duration, sounds.IdOf(e.Name), () => place() is { } p ? p.WorldPosition : null);
    }

    /// <summary>
    /// The events of a clip's <c>&lt;Sound&gt;</c> and <c>&lt;Particle&gt;</c> list on <paramref name="owner"/>'s model, each
    /// placed by <paramref name="places"/> at its slot; as the overload with a delegate, without a delegate or a closure per
    /// event. Null when the clip has none.
    /// </summary>
    public static ClipEventRunner? Of(IEnumerable<AnimationEvent> list, WorldSounds? sounds, IParticles? particles, IClipPlaces places,
        long owner)
    {
        var events = list as IReadOnlyList<AnimationEvent> ?? list.ToArray();
        int count = 0;
        for (int k = 0; k < events.Count; k++)
            if (Makes(events[k], sounds, particles)) count++;
        if (count == 0) return null;
        var made = new ClipEvent[count];
        int i = 0;
        for (int k = 0; k < events.Count; k++)
        {
            var e = events[k];
            if (!Makes(e, sounds, particles)) continue;
            int slot = places.SlotOf(owner, e.Slot);
            made[i++] = e.Kind == "Sound"
                ? new ClipSoundEvent(sounds!, e.Start, e.Duration, sounds!.IdOf(e.Name), places, owner, slot)
                : new ClipParticleEvent(particles!, e, places, owner, slot);
        }
        return new ClipEventRunner(made);
    }

    static bool Makes(AnimationEvent e, WorldSounds? sounds, IParticles? particles) => e.Kind switch
    {
        "Sound" => sounds is not null,
        "Particle" => particles is not null && e.Name.Length > 0,
        _ => false,
    };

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
}
