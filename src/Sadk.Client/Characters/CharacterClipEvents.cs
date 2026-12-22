using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Clips;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The events of the clips the characters play, made by their kinds (<see cref="ClipEventKinds"/>: the base game's
/// <c>&lt;Sound&gt;</c> and <c>&lt;Particle&gt;</c>) (sadk-resurrected
/// docs/sim/animation-models.md §3.12, audio.md §3.9, particles.md §3.13; in the shipped data the forester's
/// <c>WorkLoop0Forester</c> with <c>StoneDust</c>), one <see cref="ClipEventRunner"/> per character: made when a clip starts on
/// it, ticked every frame by the clip's time (<c>(now − clip start) · g_AnimTimeScale · the clip's speed</c>), started only
/// while the character is drawn [inferred: the character's enabled flag], and destroyed with the next clip or the
/// character. An event's place is its slot bone's world transform, the character's own position without a slot or while it
/// is not drawn.
/// </summary>
internal sealed class CharacterClipEvents
{
    // a clip's events with what they were made for: the clip, the character's visual (its bones) and the context
    readonly record struct Played(CharacterAnimation Clip, CharacterVisual? Visual, ClipEventContext Context, ClipEventRunner Events);

    readonly Dictionary<long, Played> clips = new();
    // the events of each character's last clip with events after it ended: the same clip played again (a work step, which the
    // character repeats with clips without events between) takes them re-armed instead of new ones
    readonly Dictionary<long, Played> ended = new();
    // the characters' places for the events, one object for all of them (Places)
    Places? places;

    /// <summary>
    /// The characters with events of their clip.
    /// </summary>
    public int Count => clips.Count;

    /// <summary>
    /// A clip starts on a character: its old events go (their destructors), the clip's events are made, or the ones of its last
    /// play re-armed (<see cref="ClipEventRunner.Rearm"/>) when it is the same clip on the same visual.
    /// </summary>
    public void Begin(CharacterLayer layer, ClipEventContext? context, CharacterRecord r, CharacterAnimation? clip)
    {
        if (clips.Remove(r.Id, out var playing))
        {
            playing.Events.End();
            ended[r.Id] = playing;
        }
        if (context is null || clip is null || clip.Events.Count == 0) return;
        if (ended.Remove(r.Id, out var last) && last.Clip == clip && last.Visual == r.Visual && last.Context == context && last.Events.Rearm())
        {
            clips[r.Id] = last;
            return;
        }
        if (places?.Layer != layer) places = new Places(layer);
        if (ClipEventRunner.Of(clip.Events, context, places, r.Id) is { } events) clips[r.Id] = new Played(clip, r.Visual, context, events);
    }

    /// <summary>
    /// The character goes: its events go.
    /// </summary>
    public void End(long id)
    {
        if (clips.Remove(id, out var playing)) playing.Events.End();
        ended.Remove(id);
    }

    public void Clear()
    {
        foreach (var playing in clips.Values) playing.Events.End();
        clips.Clear();
        ended.Clear();
    }

    /// <summary>
    /// Every frame, after the characters were placed: each clip's events by its time.
    /// </summary>
    public void Tick(CharacterLayer layer, double now, float globalSpeed)
    {
        foreach (var (id, playing) in clips)
        {
            if (layer.Get(id) is not { } r) continue;
            float rate = globalSpeed * r.Speed;
            playing.Events.Tick(now, (float)((now - r.ClipStart) * rate), rate, r.Drawn);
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
