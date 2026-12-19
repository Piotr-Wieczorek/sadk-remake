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
        // most clips have no events: the places' closure is made only for a clip that has some
        if (clip is null || clip.Events.Count == 0) return;
        if (RunnerOf(layer, sounds, particles, r.Id, clip) is { } events) clips[r.Id] = events;
    }

    static ClipEventRunner? RunnerOf(CharacterLayer layer, WorldSounds? sounds, IParticles? particles, long id, CharacterAnimation clip) =>
        ClipEventRunner.Of(clip.Events, sounds, particles, slot => PlaceOf(layer, id, slot));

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

    // the event's place: its slot's bone in the world, else the character's own transform, its position only while it is not
    // drawn; null once the character is gone
    static Func<ClipPlace?> PlaceOf(CharacterLayer layer, long id, string? slot)
    {
        int bone = string.IsNullOrEmpty(slot) ? -1 : layer.BoneIndex(id, slot);
        return () =>
        {
            if (layer.Get(id) is not { } r) return null;
            return new ClipPlace(null, layer.TryAttachment(id, bone, out var world) ? world : new Transform3D(Basis.Identity, r.Current.Position));
        };
    }
}
