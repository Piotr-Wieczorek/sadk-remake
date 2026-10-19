using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The <c>&lt;Particle start duration name slot offset&gt;</c> events of the clips the characters play (<c>S2CG::ParticleEvent</c>,
/// sadk-resurrected docs/sim/animation-models.md §3.12, particles.md §3.13; in the shipped data the forester's
/// <c>WorkLoop0Forester</c> with <c>StoneDust</c>). When a clip starts on a character, each of its particle events waits for
/// its start in the clip's time (<c>EventBase::Tick</c> S 006b00f0: elapsed · the global speed · the clip's speed); then
/// <c>ParticleEvent::Start</c> S 006b05e0 starts the effect at the slot bone's world transform plus the offset turned by the
/// bone's rotation (the character's own transform without a slot), turned by that rotation too (<c>StartByIndex</c> with the
/// quaternion of the bone's world matrix), dated to the event's moment; an event without a duration lets the effect go at once
/// (<c>Stop(false)</c>: an endless effect stays). Every frame <c>ParticleEvent::Update</c> S 006b0710 moves and turns the effect
/// with the bone (<c>SetEmitterPositionAndColor</c> S 00696450) and stops its emitting at <c>start + duration</c>. A new clip or the character's removal
/// ends the events (their handles' destructors stop what still emits).
/// </summary>
internal sealed class CharacterParticles
{
    sealed class Running
    {
        public required AnimationEvent Event;
        public required Vector3 Offset;
        public int Bone = -1;
        public bool Started, Ended;
        public EffectEmitter? Emitter;
    }

    readonly Dictionary<long, List<Running>> events = new();

    /// <summary>
    /// The characters with particle events of their clip.
    /// </summary>
    public int Count => events.Count;

    /// <summary>
    /// A clip starts on a character: its old events end, the clip's particle events wait for their start.
    /// </summary>
    public void Begin(CharacterLayer layer, ParticleLayer? particles, CharacterRecord r, CharacterAnimation? clip)
    {
        End(particles, r.Id);
        if (clip is null) return;
        List<Running>? list = null;
        foreach (var e in clip.Events)
        {
            if (e.Kind != "Particle" || e.Name.Length == 0) continue;
            var offset = e.Offset is { Length: 3 } o ? new Vector3(o[0], o[1], -o[2]) : Vector3.Zero;
            (list ??= new()).Add(new Running
            {
                Event = e, Offset = offset, Bone = string.IsNullOrEmpty(e.Slot) ? -1 : layer.BoneIndex(r.Id, e.Slot),
            });
        }
        if (list is not null) events[r.Id] = list;
    }

    /// <summary>
    /// The character's events end (a new clip, its removal): what still emits stops (<c>Particles::dtor</c> S 00696570).
    /// </summary>
    public void End(ParticleLayer? particles, long id)
    {
        if (!events.Remove(id, out var list)) return;
        foreach (var e in list)
            if (e.Emitter is { } em && GodotObject.IsInstanceValid(em) && em.Setup?.Lasts is null) particles?.Stop(em, immediate: true);
    }

    public void Clear() => events.Clear();

    /// <summary>
    /// Every frame, after the characters were placed: starts, moves and ends the events by each clip's time.
    /// </summary>
    public void Tick(CharacterLayer layer, ParticleLayer? particles, double now, float globalSpeed)
    {
        if (events.Count == 0 || particles is null) return;
        List<long>? done = null;
        foreach (var (id, list) in events)
        {
            if (layer.Get(id) is not { } r) { (done ??= new()).Add(id); continue; }
            float rate = globalSpeed * r.Speed;
            double local = (now - r.ClipStart) * rate;
            bool open = false;
            foreach (var e in list)
            {
                if (e.Ended) continue;
                var ev = e.Event;
                if (!e.Started)
                {
                    if (local < ev.Start) { open = true; continue; }
                    e.Started = true;
                    // dated to the event's moment: start / rate after the clip's start
                    double at = rate > 0 ? r.ClipStart + ev.Start / rate : now;
                    e.Emitter = particles.Start(ev.Name, null, Where(layer, r, e), at);
                    if (e.Emitter is null) { e.Ended = true; continue; }
                    // no duration: Stop(false) lets an effect with maxLoops > 0 go (it runs out where it is); an endless one stays
                    if (ev.Duration <= 0 && e.Emitter.Setup?.Lasts is not null) { e.Ended = true; continue; }
                }
                if (ev.Duration > 0 && local >= ev.Start + ev.Duration)
                {
                    // SetEmitterLooping(false): no more births, the particles in flight finish
                    particles.Stop(e.Emitter, immediate: true);
                    e.Ended = true;
                    continue;
                }
                if (e.Emitter is not { } em || !GodotObject.IsInstanceValid(em)) { e.Ended = true; continue; }
                em.TurnTo(Where(layer, r, e));
                open = true;
            }
            if (!open) (done ??= new()).Add(id);
        }
        if (done is not null)
            foreach (var id in done) events.Remove(id);
    }

    // the slot bone's world transform (the character's own without a slot): its position plus the offset turned by its
    // rotation, and that rotation; the last sample's position, unturned, while the character is not drawn
    static Transform3D Where(CharacterLayer layer, CharacterRecord r, Running e)
    {
        if (!layer.TryAttachment(r.Id, e.Bone, out var world)) return new Transform3D(Basis.Identity, r.Current.Position);
        var turn = EffectEmitter.RotationOf(world.Basis);
        return new Transform3D(turn, world.Origin + turn * e.Offset);
    }
}
