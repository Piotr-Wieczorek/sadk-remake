using Core.Game.Rendering.Clips;
using Godot;
using Sadk.Presentation.Audio;

namespace Core.Game.Rendering.Audio;

/// <summary>
/// One <c>&lt;Sound start duration name slot&gt;</c> event of a playing clip, <c>S2CG::SoundEvent</c> (0x28; ctor S 006b0350,
/// sadk-resurrected <c>docs/sim/audio.md</c> §2.6, §3.9), ticked by the clip's <see cref="ClipEventRunner"/>: its sound follows
/// the event's world position (the model's, or its <c>slot</c> bone's; the <c>NSound::ICallback</c> face S 006b0500), so the
/// event is the effect's <see cref="ISoundSource"/>.
/// </summary>
public sealed class ClipSoundEvent : ClipEvent, ISoundSource
{
    /// <summary>
    /// <c>SoundEvent::Start</c> S 006b0550: a non-looping one-shot without duration is dropped when the clip is more than this
    /// many seconds past its start.
    /// </summary>
    public const float LateLimit = 0.5f;

    readonly WorldSounds sounds;
    // the event's world position: a delegate, or an owner's slot of shared places
    readonly Func<Vector3?>? where;
    readonly IClipPlaces? places;
    readonly long owner;
    readonly int slot;
    Vector3 last;

    /// <param name="sounds">the sounds it plays through</param>
    /// <param name="start">the descriptor's <c>start</c> (+0x04), seconds of the clip's local time</param>
    /// <param name="duration">the descriptor's <c>duration</c> (+0x08), 0 when absent</param>
    /// <param name="sound">the record id of its <c>name</c> (+0x28, <c>FindSoundIdByName</c>), −1 for none</param>
    /// <param name="where">the event's world position now; null when its model is gone (the last one is kept)</param>
    public ClipSoundEvent(WorldSounds sounds, float start, float duration, int sound, Func<Vector3?> where) : base(start, duration)
    {
        this.sounds = sounds;
        Sound = sound;
        this.where = where;
        last = where() ?? Vector3.Zero;
    }

    /// <param name="sounds">the sounds it plays through</param>
    /// <param name="start">the descriptor's <c>start</c> (+0x04), seconds of the clip's local time</param>
    /// <param name="duration">the descriptor's <c>duration</c> (+0x08), 0 when absent</param>
    /// <param name="sound">the record id of its <c>name</c> (+0x28, <c>FindSoundIdByName</c>), −1 for none</param>
    /// <param name="places">the places the event's is asked of; null from them when its model is gone (the last one is kept)</param>
    /// <param name="owner">the event's model among them</param>
    /// <param name="slot">its slot's key (<see cref="IClipPlaces.SlotOf"/>)</param>
    public ClipSoundEvent(WorldSounds sounds, float start, float duration, int sound, IClipPlaces places, long owner, int slot)
        : base(start, duration)
    {
        this.sounds = sounds;
        Sound = sound;
        this.places = places;
        this.owner = owner;
        this.slot = slot;
        last = Where() ?? Vector3.Zero;
    }

    Vector3? Where() => places is not null ? places.PlaceOf(owner, slot) is { } p ? p.WorldPosition : null : where!();

    public int Sound { get; }

    /// <summary>
    /// Whether its start played the sound (false: dropped as late, or no sound).
    /// </summary>
    public bool Played { get; private set; }

    public Vector3 SoundPosition
    {
        get
        {
            if (Where() is { } p) last = p;
            return last;
        }
    }

    // SoundEvent::Start S 006b0550: played at the event's position as its own source, unless it is a non-looping sound without
    // duration more than 0.5 s late
    protected internal override void Begin(double now, float localTime, float rate)
    {
        if (Sound == -1) return;
        if (!sounds.Loops(Sound) && Duration == 0f && !(localTime <= (double)Start + LateLimit)) return;
        sounds.Play(Sound, SoundPosition, this);
        Played = true;
    }

    // SoundEvent::Update S 006b01f0: an event with a duration lives until start + duration, then its sound stops; one without
    // ends at once (its sound plays on)
    protected internal override bool Update(float localTime)
    {
        if (!(Duration > 0f)) return false;
        float end = Start + Duration;
        if (localTime < end) return true;
        sounds.Stop(Sound, this);
        return false;
    }

    // the destructor S 006b0180 removes it as a source (its looping sound stops, a one-shot plays on where it was)
    protected internal override void Destroy() => sounds.RemoveSource(this);
}
