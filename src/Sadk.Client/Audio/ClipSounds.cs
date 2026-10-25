using Godot;
using Sadk.Presentation.Audio;

namespace Core.Game.Rendering.Audio;

/// <summary>
/// One <c>&lt;Sound start duration name slot&gt;</c> event of a playing clip, <c>S2CG::SoundEvent</c> (0x28; ctor S 006b0350,
/// sadk-resurrected <c>docs/sim/audio.md</c> §2.6, §3.9): its sound follows the event's world transform (the model's, or its
/// <c>slot</c> bone's; the <c>NSound::ICallback</c> face S 006b0500), so the event is the effect's <see cref="ISoundSource"/>.
/// </summary>
public sealed class ClipSoundEvent : ISoundSource
{
    readonly Func<Vector3?> where;
    Vector3 last;

    /// <param name="start">the descriptor's <c>start</c> (+0x04), seconds of the clip's local time</param>
    /// <param name="duration">the descriptor's <c>duration</c> (+0x08), 0 when absent</param>
    /// <param name="sound">the record id of its <c>name</c> (+0x28, <c>FindSoundIdByName</c>), −1 for none</param>
    /// <param name="where">the event's world position now; null when its model is gone (the last one is kept)</param>
    public ClipSoundEvent(float start, float duration, int sound, Func<Vector3?> where)
    {
        Start = start;
        Duration = duration;
        Sound = sound;
        this.where = where;
        last = where() ?? Vector3.Zero;
    }

    public float Start { get; }
    public float Duration { get; }
    public int Sound { get; }

    /// <summary>
    /// <c>EventBase +0x18</c>: <see cref="ClipSounds.Tick"/> has started it.
    /// </summary>
    public bool Started { get; internal set; }

    /// <summary>
    /// <c>EventBase +0x20</c>: ticked; false once its update returned false.
    /// </summary>
    public bool Active { get; internal set; } = true;

    /// <summary>
    /// Whether its start played the sound (false: dropped as late, or no sound).
    /// </summary>
    public bool Played { get; internal set; }

    public Vector3 SoundPosition
    {
        get
        {
            if (where() is { } p) last = p;
            return last;
        }
    }
}

/// <summary>
/// The sound events of one clip playing on a model (the events <c>AnimatedVisual::PlayAnimationWithEffects</c> S 006d8670 makes
/// once per play of the animation, from <c>EffectScriptMgr::FindAnimEvents</c> S 006d8610), driven each frame as
/// <c>AnimatedVisual::Callback_OnAnimUpdate</c> S 006d8570 drives them through <c>EventBase::Tick</c> S 006b00f0; destroyed with
/// the animation (<see cref="End"/>, the destructor S 006b0180). Times are the clip's local time: the caller computes
/// <c>(time − eventStart) · g_AnimTimeScale</c> (with the clip's speed) as the original's tick does.
/// </summary>
public sealed class ClipSounds
{
    /// <summary>
    /// <c>SoundEvent::Start</c> S 006b0550: a non-looping one-shot without duration is dropped when the clip is more than this
    /// many seconds past its start.
    /// </summary>
    public const float LateLimit = 0.5f;

    readonly WorldSounds sounds;
    readonly List<ClipSoundEvent> events;

    ClipSounds(WorldSounds sounds, List<ClipSoundEvent> events)
    {
        this.sounds = sounds;
        this.events = events;
    }

    /// <summary>
    /// The events in descriptor order.
    /// </summary>
    public IReadOnlyList<ClipSoundEvent> Events => events;

    /// <summary>
    /// The sound events of a clip's <c>&lt;Sound&gt;</c> list (<c>start</c>, <c>duration</c> 0 when absent, <c>name</c>,
    /// <c>slot</c>), each placed by <paramref name="where"/> of its slot (null or empty: the model itself); null when the
    /// clip has none.
    /// </summary>
    public static ClipSounds? Of(WorldSounds sounds, IEnumerable<(float Start, float Duration, string Name, string? Slot)> list,
        Func<string?, Func<Vector3?>> where)
    {
        List<ClipSoundEvent>? events = null;
        foreach (var (start, duration, name, slot) in list)
            (events ??= new()).Add(new ClipSoundEvent(start, duration, sounds.IdOf(name), where(slot)));
        return events is null ? null : new ClipSounds(sounds, events);
    }

    /// <summary>
    /// <c>EventBase::Tick(time, enabled)</c> S 006b00f0 for every event: an inactive one is skipped; one not started starts once
    /// <c>start &lt;= localTime</c> while <paramref name="allowStart"/> (the visual's enabled flag); a started one is updated
    /// and stays active while its update says so.
    /// </summary>
    public void Tick(float localTime, bool allowStart)
    {
        foreach (var e in events)
        {
            if (!e.Active) continue;
            if (e.Start <= localTime && allowStart && !e.Started)
            {
                Begin(e, localTime);
                e.Started = true;
            }
            if (!e.Started) continue;
            e.Active = Update(e, localTime);
        }
    }

    // SoundEvent::Start S 006b0550: played at the event's position as its own source, unless it is a non-looping sound without
    // duration more than 0.5 s late
    void Begin(ClipSoundEvent e, float localTime)
    {
        if (e.Sound == -1) return;
        if (!sounds.Loops(e.Sound) && e.Duration == 0f && !(localTime <= (double)e.Start + LateLimit)) return;
        sounds.Play(e.Sound, e.SoundPosition, e);
        e.Played = true;
    }

    // SoundEvent::Update S 006b01f0: an event with a duration lives until start + duration, then its sound stops; one without
    // ends at once (its sound plays on)
    bool Update(ClipSoundEvent e, float localTime)
    {
        if (!(e.Duration > 0f)) return false;
        float end = e.Start + e.Duration;
        if (localTime < end) return true;
        sounds.Stop(e.Sound, e);
        return false;
    }

    /// <summary>
    /// The animation goes: every event's destructor (S 006b0180) removes it as a source (its looping sounds stop, the others
    /// play on where it was).
    /// </summary>
    public void End()
    {
        foreach (var e in events) sounds.RemoveSource(e);
    }
}
