using Core.Game.Rendering.Audio;
using Godot;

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
/// The footsteps of the figures the settler feed marks as walking (sadk-resurrected <c>docs/sim/audio.md</c> §3.9,
/// <see cref="FootstepClock"/>); the clips' <c>&lt;Sound&gt;</c> events are <see cref="CharacterClipEvents"/>.
/// </summary>
internal sealed class CharacterSounds
{
    sealed class Figure
    {
        public bool Moving;
        public readonly FootstepClock Steps = new();
    }

    readonly Dictionary<long, Figure> figures = new();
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
    /// The character goes: its footsteps.
    /// </summary>
    public void Remove(long id) => figures.Remove(id);

    public void Clear() => figures.Clear();

    /// <summary>
    /// Every frame: the footsteps and the proximity of the drawn figures, in the order of <c>CCharacterMgr::Update</c>
    /// S 00692a30 (the figure's update with its step, then its camera distance).
    /// </summary>
    public void Tick(WorldSounds? sounds, IReadOnlyList<CharacterRecord> drawn, Vector3 eye, float dt, float globalSpeed)
    {
        if (figures.Count == 0) return;
        // 0.5 / g_AnimTimeScale, computed once (S 0088d524)
        if (interval < 0) interval = FootstepClock.StepSeconds / globalSpeed;
        // [inferred] the figures in the view rectangle of S 00692a30 are taken as the drawn ones; the others keep their state.
        // By index: a foreach over the interface makes an enumerator every frame
        for (int i = 0; i < drawn.Count; i++)
        {
            var r = drawn[i];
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
}
