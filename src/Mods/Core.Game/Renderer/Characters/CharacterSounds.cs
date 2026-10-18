using Core.Game.Rendering.Audio;
using Godot;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// A settler figure's footsteps (sadk-resurrected <c>docs/sim/audio.md</c> §3.9), separate from Godot so the tests can run it:
/// <c>CCharacter::UpdateFootstepSound</c> S 006904f0 with the proximity level of <c>CCharacter::UpdateProximityLevel</c>
/// S 006903f0 (<c>CCharacter +0x8c</c>, <c>+0x90</c>).
/// </summary>
public sealed class FootstepClock
{
    /// <summary>
    /// <c>UpdateProximityLevel</c> S 006903f0: within this squared distance of the camera a visible figure's level rises.
    /// </summary>
    public const float NearSq = 50f;

    /// <summary>
    /// The level's rise per frame (S 006903f0), its fall, and its top.
    /// </summary>
    public const int Rise = 5, Fall = 3, Top = 100;

    /// <summary>
    /// The step interval before the global animation speed: <c>0.5 / g_AnimTimeScale</c> (S 006904f0, cached at its first use).
    /// </summary>
    public const float StepSeconds = 0.5f;

    /// <summary>
    /// <c>+0x8c</c>: the frame time since the last step; 1.0 while the figure stands.
    /// </summary>
    public float Accumulator { get; private set; } = 1f;

    /// <summary>
    /// <c>+0x90</c>: 0..100.
    /// </summary>
    public int Proximity { get; private set; }

    /// <summary>
    /// <c>UpdateFootstepSound</c> S 006904f0, in the figure's frame update: a standing figure's accumulator is 1.0; a moving one adds
    /// the frame's time and, each time it reaches the interval, gives the interval back and steps, heard when its proximity
    /// level is above 0 and it is visible. True when the step's sound plays.
    /// </summary>
    /// <param name="moving">the logic settler's step runs (<c>CharacterMovement::IsMoving</c> S 006c4770: progress &gt;= 0)</param>
    /// <param name="dt">the simulation's frame time (time info +0x10: frame seconds times the game speed)</param>
    /// <param name="interval"><see cref="StepSeconds"/> / <c>g_AnimTimeScale</c></param>
    /// <param name="visible">the figure was drawn (<c>CCharacter +0x0c</c>)</param>
    public bool Step(bool moving, float dt, float interval, bool visible)
    {
        if (!moving)
        {
            Accumulator = 1f;
            return false;
        }
        float a = dt + Accumulator;
        Accumulator = a;
        if (!(interval <= a)) return false;
        Accumulator = a - interval;
        return Proximity > 0 && visible;
    }

    /// <summary>
    /// <c>UpdateProximityLevel</c> S 006903f0 after <c>UpdateCameraDistance</c> S 00691060 (the squared distance from the figure's
    /// position to the camera's, <c>FLT_MAX</c> when it is not visible): up by 5 (to 100) while visible and nearer than 50, held
    /// at exactly 50, else down by 3 (to 0).
    /// </summary>
    public void UpdateProximity(bool visible, float distanceSq)
    {
        if (!visible) distanceSq = float.MaxValue;
        if (visible && distanceSq < NearSq)
        {
            Proximity = Math.Min(Top, Proximity + Rise);
            return;
        }
        if (visible && distanceSq <= NearSq) return;
        Proximity = Math.Max(0, Proximity - Fall);
    }
}

/// <summary>
/// The sounds of the characters (sadk-resurrected <c>docs/sim/audio.md</c> §3.9): the footsteps of the figures the settler feed
/// marks as walking (<see cref="FootstepClock"/>), and the <c>&lt;Sound&gt;</c> events of the clips they play
/// (<see cref="ClipSounds"/>, <c>SoundEvent</c> S 006b0550, S 006b01f0), made once per play of a clip, ticked by the clip's
/// time and destroyed with the next clip or the character.
/// </summary>
internal sealed class CharacterSounds
{
    sealed class Figure
    {
        public bool Moving;
        public readonly FootstepClock Steps = new();
    }

    readonly Dictionary<long, Figure> figures = new();
    readonly Dictionary<long, ClipSounds> clips = new();
    float interval = -1;

    /// <summary>
    /// The steps played since the counter was last read.
    /// </summary>
    public int Footsteps { get; private set; }

    /// <summary>
    /// Whether a figure's logic step runs (the settler feed's motion samples); only marked figures step.
    /// </summary>
    public void SetMoving(long id, bool moving)
    {
        if (!figures.TryGetValue(id, out var f)) figures[id] = f = new Figure();
        f.Moving = moving;
    }

    /// <summary>
    /// A clip starts on a character: its old events go (their destructors), the clip's sound events are made.
    /// </summary>
    public void Begin(CharacterLayer layer, WorldSounds? sounds, CharacterRecord r, CharacterAnimation? clip)
    {
        End(r.Id);
        if (sounds is null || clip is null) return;
        var events = clip.Events.Where(e => e.Kind == "Sound").Select(e => (e.Start, e.Duration, e.Name, e.Slot));
        if (ClipSounds.Of(sounds, events, slot => Where(layer, r.Id, slot)) is { } set) clips[r.Id] = set;
    }

    /// <summary>
    /// The character goes, or its clip changes: its events' sources go.
    /// </summary>
    public void End(long id)
    {
        if (clips.Remove(id, out var set)) set.End();
    }

    /// <summary>
    /// The character goes: its events and its footsteps.
    /// </summary>
    public void Remove(long id)
    {
        End(id);
        figures.Remove(id);
    }

    public void Clear()
    {
        foreach (var set in clips.Values) set.End();
        clips.Clear();
        figures.Clear();
    }

    /// <summary>
    /// Every frame: the clips' events by each clip's time (<c>EventBase::Tick</c> S 006b00f0, started only while the character is
    /// drawn [inferred: the character's enabled flag]), then the footsteps and the proximity of the drawn figures, in the order
    /// of <c>CCharacterMgr::Update</c> S 00692a30 (the figure's update with its step, then its camera distance).
    /// </summary>
    public void Tick(CharacterLayer layer, WorldSounds? sounds, IReadOnlyList<CharacterRecord> drawn, Vector3 eye, double now, float dt,
        float globalSpeed)
    {
        foreach (var (id, set) in clips)
            if (layer.Get(id) is { } r)
                set.Tick((float)((now - r.ClipStart) * globalSpeed * r.Speed), r.Drawn);
        if (figures.Count == 0) return;
        // 0.5 / g_AnimTimeScale, computed once (S 0088d524)
        if (interval < 0) interval = FootstepClock.StepSeconds / globalSpeed;
        // [inferred] the figures in the view rectangle of S 00692a30 are taken as the drawn ones; the others keep their state
        foreach (var r in drawn)
        {
            if (!figures.TryGetValue(r.Id, out var f)) continue;
            var at = r.Transform.Origin;
            if (f.Steps.Step(f.Moving, dt, interval, true))
            {
                sounds?.Play(WorldSounds.Steps, at);
                Footsteps++;
            }
            f.Steps.UpdateProximity(true, (at - eye).LengthSquared());
        }
    }

    // the event's world transform: its slot's bone, else the character's own (EventBase::GetWorldTransform)
    static Func<Vector3?> Where(CharacterLayer layer, long id, string? slot)
    {
        int bone = string.IsNullOrEmpty(slot) ? -1 : layer.BoneIndex(id, slot);
        return () =>
        {
            if (layer.Get(id) is not { } r) return null;
            return layer.TryAttachment(id, bone, out var world) ? world.Origin : r.Current.Position;
        };
    }
}
