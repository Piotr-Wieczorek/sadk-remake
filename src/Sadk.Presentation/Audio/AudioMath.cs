using Godot;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The original's audio arithmetic (sadk-resurrected <c>docs/sim/audio.md</c> §3), as pure functions: the audibility cut-off of
/// <c>Play3D</c>, FMOD 3's distance attenuation, the emitter volume, the linear ramps, the listener placement and the
/// channel gains. Every constant is the executable's, with its address. Presentation only: nothing here touches the
/// simulation.
/// <para>
/// Gains are linear 0..1 (FMOD 3's channel volume is linear, 0..255). The category volumes (the options sliders) are not in
/// these gains: they are the volumes of the Godot buses the channels play on (<see cref="AudioBuses"/>), so the original's
/// truncation of <c>trunc(volume × category)</c> to whole volume steps is not reproduced (at most 1/255 apart).
/// </para>
/// </summary>
public static class AudioMath
{
    /// <summary>
    /// FMOD's volume steps: channel volumes are 0..255 (<c>FSOUND_SetVolume</c>), the master volume <c>trunc(v × 255)</c> with
    /// 255.0 at S 007df6e0.
    /// </summary>
    public const float VolumeSteps = 255f;

    /// <summary>
    /// <c>FSOUND_3D_SetRolloffFactor(4.0)</c> in <c>Sound_Init</c> S 0056b310.
    /// </summary>
    public const float Rolloff = 4f;

    /// <summary>
    /// <c>Play3D</c> S 0056a2f0: a non-looping effect is not started while the game speed (<c>UserProfile +0x24</c>) is above 3.0.
    /// </summary>
    public const float FastSpeedCutoff = 3f;

    /// <summary>
    /// The ducking factor of effects and emitters during a cinematic (0.25 at S 007e5df8; S 0056d8d0, S 0056bab0); music is
    /// ducked by an integer division by 4 (S 0056ec40).
    /// </summary>
    public const float Duck = 0.25f;

    /// <summary>
    /// The emitters' height fade: 80.0 at S 007e9978 (S 0056bab0).
    /// </summary>
    public const float EmitterHeightFade = 80f;

    /// <summary>
    /// The emitters' ramp, 255 volume steps per second (255.0 at S 007deef4, S 0056bab0).
    /// </summary>
    public const float EmitterRamp = 255f;

    /// <summary>
    /// The music player's ramp, 256 volume steps per second (S 007df10c, <c>MusicPlayer::UpdateChannelVolume</c> S 0056ec40).
    /// </summary>
    public const float MusicRamp = 256f;

    /// <summary>
    /// The listener's place on the view line: 0.8 of the eye's height above the ground (0.8 at S 007e7ad8,
    /// <c>Scene::GetListenerTransform</c> S 00681c10).
    /// </summary>
    public const float ListenerHeightShare = 0.8f;

    /// <summary>
    /// <c>Play3D</c> step 2 and 3 (S 0056a2f0): whether an effect starts at all. Not while the game speed is above 3.0 unless the
    /// record loops; not unless the listener is closer than the record's cut-off (<c>SoundProperty +0x58</c>, the squared
    /// <c>30 × minDistance3D</c>; all three axes), whatever <c>is3D</c> says.
    /// </summary>
    public static bool Audible(SoundRecord record, Vector3 listener, Vector3 position, float gameSpeed)
    {
        if (!(gameSpeed <= FastSpeedCutoff) && !record.Looping) return false;
        float dx = listener.X - position.X, dy = listener.Y - position.Y, dz = listener.Z - position.Z;
        return dz * dz + dy * dy + dx * dx < record.AudibleDistanceSq;
    }

    /// <summary>
    /// FMOD 3's inverse-distance roll-off of a 3D channel with the roll-off factor 4.0: full gain up to the minimum distance,
    /// then <c>min / (min + 4 (d − min))</c>; beyond the maximum distance (1e9, never set) the gain stays at its value there.
    /// [inferred from the FMOD 3 documentation, not from this binary: audio.md §3.3.]
    /// </summary>
    public static float Attenuation(float minDistance, float maxDistance, float distance)
    {
        if (!(minDistance > 0)) return 1f;
        float d = Math.Min(distance, maxDistance);
        if (d <= minDistance) return 1f;
        return minDistance / (minDistance + Rolloff * (d - minDistance));
    }

    /// <summary>
    /// The emitter volume target, <c>UpdateChannelVolume</c> S 0056bab0: full within <c>distance2D</c> of the listener
    /// (horizontally), fading linearly to nothing at twice that (no lower clamp), times a fade over 80 units of height, times the
    /// record's volume, truncated. A NaN (the listener at <c>−FLT_MAX</c> of a channel fading out, step 4 of
    /// <c>SoundEmitterManager::Update</c> S 0056d2e0) gives 0. [known] The original's <c>__ftol2_sse</c> S 006f2af0 gives
    /// −2147483648 (<c>CVTTSD2SI</c>) when the CRT found SSE2 (<c>[0x00898044] != 0</c>), so the channel is never freed (the stop
    /// needs both results 0); without SSE2 <c>__ftol2</c> S 006f2b26 returns 0 (audio.md §3.4). The remake takes the result
    /// without SSE2, a fix of a presentation-only bug.
    /// </summary>
    public static float EmitterTarget(float distance2D, int volume, Vector3 listener, Vector3 emitter)
    {
        float dx = listener.X - emitter.X, dy = listener.Y - emitter.Y, dz = listener.Z - emitter.Z;
        float r = distance2D;
        float sq = dz * dz + dx * dx + 0f;
        float near = (r + r - MathF.Sqrt(sq)) / r;
        if (!(near <= 1f)) near = 1f;
        float height = 1f - MathF.Abs(dy) / EmitterHeightFade;
        if (!(0f <= height)) height = 0f;
        return Trunc(near * height * volume);
    }

    /// <summary>
    /// <c>RampedFloat::RampTowardTarget</c> S 0056f8f0: the current value moves towards the target by <c>rate × dt</c>, and takes
    /// it when it is closer than that.
    /// </summary>
    public static float Ramp(float current, float target, float rate, float dt)
    {
        float delta = target - current;
        float step = rate * dt;
        if (MathF.Abs(delta) < step) return target;
        return current + step * MathF.Sign(delta);
    }

    /// <summary>
    /// The music target, <c>MusicPlayer::UpdateChannelVolume</c> S 0056ec40: the record's volume for the current track
    /// (integer-divided by 4 while ducked), else 0.
    /// </summary>
    public static float MusicTarget(bool current, int volume, bool ducked) => current ? (ducked ? volume / 4 : volume) : 0f;

    /// <summary>
    /// An effect's channel gain, <c>SoundChannelEntry_ApplyVolume</c> S 0056d8d0: the record's volume, a quarter of it for a
    /// <c>Sound</c> record while ducked (the category is the bus's). [known] The original truncates once, after the category:
    /// <c>ftol(volume × (category[type] × 0.25 when type 3 and ducked))</c>, the factor stored as float, 0.25 the double at
    /// 007e5df8. The remake truncates <c>volume × 0.25</c> and multiplies the category on the bus: a documented
    /// presentation-only deviation of less than one step in 255.
    /// </summary>
    public static float EffectGain(SoundRecord record, bool ducked) =>
        Trunc(record.Volume * (ducked && record.Type == Sadk.Engine.Content.SoundType.Sound ? Duck : 1f)) / VolumeSteps;

    /// <summary>
    /// An emitter channel's gain (S 0056bab0): the ramped volume truncated, a quarter of it while ducked.
    /// </summary>
    public static float EmitterGain(float current, bool ducked) => Trunc(Trunc(current) * (ducked ? Duck : 1f)) / VolumeSteps;

    /// <summary>
    /// A music channel's gain (S 0056ec40): the ramped volume truncated.
    /// </summary>
    public static float MusicGain(float current) => Trunc(current) / VolumeSteps;

    /// <summary>
    /// The master volume as FMOD keeps it: <c>trunc(v × 255)</c> steps (<c>SetSfxVolume</c> S 0056a050).
    /// </summary>
    public static float MasterGain(float master) => Trunc(Math.Clamp(master, 0f, 1f) * VolumeSteps) / VolumeSteps;

    /// <summary>
    /// The in-match listener, <c>Scene::GetListenerTransform</c> S 00681c10 (audio.md §3.2): from the camera's eye along its view
    /// direction <paramref name="look"/> by <c>0.8 × (eye.y − ground) / |look|</c>; forward the normalised view direction; up the
    /// world's Y made orthogonal to it, or the world's Z when the view is exactly horizontal.
    /// </summary>
    /// <param name="eye">the camera's eye</param>
    /// <param name="look">the camera's view direction (target − eye; of length 1 in a match)</param>
    /// <param name="ground">the terrain height at the eye's x and z</param>
    public static (Vector3 Position, Vector3 Forward, Vector3 Up) Listener(Vector3 eye, Vector3 look, float ground)
    {
        float lengthSq = look.X * look.X + look.Y * look.Y + look.Z * look.Z;
        float inv = lengthSq > 0 ? 1f / lengthSq : 0f;
        var position = eye + look * (inv * (eye.Y - ground) * ListenerHeightShare);
        var forward = lengthSq > 0 ? look / MathF.Sqrt(lengthSq) : Vector3.Forward;
        var axis = forward.Dot(Vector3.Up) == 0f ? new Vector3(0, 0, 1) : Vector3.Up;
        var up = axis - forward * forward.Dot(axis);
        float upLength = up.Length();
        return (position, forward, upLength > 0 ? up / upLength : Vector3.Up);
    }

    /// <summary>
    /// <c>__ftol2</c> on a finite value: truncation towards zero; a NaN gives 0 (see <see cref="EmitterTarget"/>); out of the
    /// integer range saturates.
    /// </summary>
    public static float Trunc(float v)
    {
        if (float.IsNaN(v)) return 0f;
        if (v >= int.MaxValue) return int.MaxValue;
        if (v <= int.MinValue) return int.MinValue;
        return (int)v;
    }
}
