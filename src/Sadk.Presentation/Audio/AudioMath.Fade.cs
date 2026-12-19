namespace Sadk.Presentation.Audio;

/// <summary>
/// The audio arithmetic of the music's fades, in a file of its own without Godot or the engine (the audio probe,
/// <c>tools/audio-probe</c>, plays its fades with it).
/// </summary>
public static partial class AudioMath
{
    /// <summary>
    /// FMOD's volume steps: channel volumes are 0..255 (<c>FSOUND_SetVolume</c>), the master volume <c>trunc(v × 255)</c> with
    /// 255.0 at S 007df6e0.
    /// </summary>
    public const float VolumeSteps = 255f;

    /// <summary>
    /// The music player's ramp, 256 volume steps per second (S 007df10c, <c>MusicPlayer::UpdateChannelVolume</c> S 0056ec40).
    /// </summary>
    public const float MusicRamp = 256f;

    /// <summary>
    /// The longest time a fade advances by in one update, in real seconds: the step of an update at 30 frames a second (the
    /// remake's own value; see <see cref="FadeStep"/>).
    /// </summary>
    public const float MaxFadeStep = 1f / 30f;

    /// <summary>
    /// The real time a fade advances by in an update whose frame took <paramref name="dt"/> seconds: the frame's time, at
    /// most <see cref="MaxFadeStep"/>, so one update moves a music channel by at most 8.5 of its 255 volume steps. The
    /// original advances its music fades by the frame's whole time (<c>MusicPlayer::Update</c> S 0056f1f0 →
    /// <c>UpdateChannelVolume</c> S 0056ec40), so a long frame of the main thread (a collection, a load's step, a stall of
    /// 300 ms) makes one step of up to the whole volume when the next frame comes, and a load whose frames all take a
    /// second turns a cross-fade into a cut. Here a long frame holds the fade for the rest of its length, and the fade goes
    /// on from there: under 30 frames a second a fade takes longer than the original's (at 15 frames, twice as long; while a
    /// map loads at 3 or 4 frames a second, about eight times). [deviation of the presentation: Godot has no volume ramp of
    /// a player off the main thread (godot-capabilities.md §7), so a fade cannot run on while the main thread stands]
    /// </summary>
    public static float FadeStep(float dt) => Math.Clamp(dt, 0f, MaxFadeStep);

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
    /// A music channel's gain (S 0056ec40): the ramped volume truncated.
    /// </summary>
    public static float MusicGain(float current) => Trunc(current) / VolumeSteps;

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
