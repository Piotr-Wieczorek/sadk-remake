using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Clips;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The <c>&lt;Sound&gt;</c> and <c>&lt;Particle&gt;</c> events of the clips the characters play (sadk-resurrected
/// docs/sim/animation-models.md §3.12, audio.md §3.9, particles.md §3.13; in the shipped data the forester's
/// <c>WorkLoop0Forester</c> with <c>StoneDust</c>), one <see cref="ClipEventRunner"/> per character: made when a clip starts on
/// it, ticked every frame by the clip's time (<c>(now − clip start) · g_AnimTimeScale · the clip's speed</c>), started only
/// while the character is drawn [inferred: the character's enabled flag], and destroyed with the next clip or the
/// character. An event's place is its slot bone's world transform, the character's own position without a slot or while it
/// is not drawn.
/// </summary>
internal sealed class CharacterClipEvents
{
    readonly Dictionary<long, ClipEventRunner> clips = new();
    // the characters' places for the events, one object for all of them (Places)
    Places? places;

    /// <summary>
    /// The characters with events of their clip.
    /// </summary>
    public int Count => clips.Count;

    /// <summary>
    /// A clip starts on a character: its old events go (their destructors), the clip's events are made.
    /// </summary>
    public void Begin(CharacterLayer layer, WorldSounds? sounds, IParticles? particles, CharacterRecord r, CharacterAnimation? clip)
    {
        End(r.Id);
        if (clip is null || clip.Events.Count == 0) return;
        if (places?.Layer != layer) places = new Places(layer);
        if (ClipEventRunner.Of(clip.Events, sounds, particles, places, r.Id) is { } events) clips[r.Id] = events;
    }

    /// <summary>
    /// The character goes, or its clip changes: its events go.
    /// </summary>
    public void End(long id)
    {
        if (clips.Remove(id, out var events)) events.End();
    }

    public void Clear()
    {
        foreach (var events in clips.Values) events.End();
        clips.Clear();
    }

    /// <summary>
    /// Every frame, after the characters were placed: each clip's events by its time.
    /// </summary>
    public void Tick(CharacterLayer layer, double now, float globalSpeed)
    {
        foreach (var (id, events) in clips)
        {
            if (layer.Get(id) is not { } r) continue;
            float rate = globalSpeed * r.Speed;
            events.Tick(now, (float)((now - r.ClipStart) * rate), rate, r.Drawn);
        }
    }

    // an event's place: its slot's bone in the world, else the character's own transform, its position only while it is not
    // drawn; null once the character is gone. The characters start clips all the time, so the events ask this one object by
    // character and bone, not a delegate each
    sealed class Places(CharacterLayer layer) : IClipPlaces
    {
        public CharacterLayer Layer => layer;

        public int SlotOf(long owner, string? slot) => string.IsNullOrEmpty(slot) ? -1 : layer.BoneIndex(owner, slot);

        public ClipPlace? PlaceOf(long owner, int slot)
        {
            if (layer.Get(owner) is not { } r) return null;
            return new ClipPlace(null, layer.TryAttachment(owner, slot, out var world) ? world : new Transform3D(Basis.Identity, r.Current.Position));
        }
    }
}
