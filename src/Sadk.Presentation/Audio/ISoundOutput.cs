using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// What the sound system needs of the mixer: the original's <c>ai::audio::SoundManager</c> over FMOD 3 (audio.md §2.2, §3.1),
/// here Godot's players and buses (<see cref="GodotSoundOutput"/>), or a recording fake in tests. Channels are handles; a
/// channel starts paused (<c>PlayEntry</c> S 005c7550 starts every channel with <c>startpaused = 1</c>) and plays when the caller
/// unpauses it, after setting its gain and position.
/// </summary>
[ModApi(Since = "0.4")]
public interface ISoundOutput
{
    /// <summary>
    /// <c>SoundManager::PlayEntry</c> S 005c7550: a channel for a loaded file on a bus, paused; −1 when none is free or the file
    /// does not load.
    /// </summary>
    int PlayEntry(int entry, string bus);

    /// <summary>
    /// <c>SoundManager::PlayOneShotFile</c> S 005c7510: a channel for a file that is not in the table (a voice), 2D, not
    /// looping, paused; −1 when it does not load.
    /// </summary>
    int PlayFile(string path, string bus);

    /// <summary>
    /// <c>FSOUND_SetVolume</c>: the channel's linear gain 0..1 (before the distance attenuation of a positional channel).
    /// </summary>
    void SetGain(int channel, float gain);

    /// <summary>
    /// <c>FSOUND_SetPaused</c>.
    /// </summary>
    void SetPaused(int channel, bool paused);

    /// <summary>
    /// <c>FSOUND_SetLoopMode(channel, FSOUND_LOOP_OFF)</c> (<c>Sound_SetChannelLoopMode</c> S 005c66b0): the channel plays its file
    /// once whatever the entry's loop mode.
    /// </summary>
    void SetLoopOff(int channel);

    /// <summary>
    /// <c>FSOUND_3D_SetAttributes</c>: a positional channel's place in the world.
    /// </summary>
    void SetPosition(int channel, Vector3 position);

    /// <summary>
    /// <c>FSOUND_IsPlaying</c>: the channel exists and has not ended (a paused channel is playing).
    /// </summary>
    bool IsPlaying(int channel);

    /// <summary>
    /// <c>FSOUND_GetCurrentPosition == 0</c>: the channel was started and has not been mixed yet (started this frame).
    /// </summary>
    bool IsFresh(int channel);

    /// <summary>
    /// <c>SoundManager::StopChannel</c> S 005c6fc0: stops and frees the channel.
    /// </summary>
    void Stop(int channel);

    /// <summary>
    /// A loaded file's length in seconds (<c>SoundEntry +0x28</c> for streams; <c>GetEntryDuration</c> S 005c6840 for samples); 0
    /// when it does not load.
    /// </summary>
    float Duration(int entry);

    /// <summary>
    /// The listener's position (<c>SoundManager +0x30</c>), the last one set.
    /// </summary>
    Vector3 ListenerPosition { get; }

    /// <summary>
    /// The listener (<c>FSOUND_3D_Listener_SetAttributes</c>): position, forward and up.
    /// </summary>
    void SetListener(Vector3 position, Vector3 forward, Vector3 up);
}

/// <summary>
/// The object a tracked sound follows (<c>NSound::ICallback</c>, slot 0: position and velocity; the velocity is always the zero
/// vector at S 0088f1b0, so there is none here). A presentation object that starts sounds at itself (an animation event, an
/// effect element) implements it and calls <see cref="SoundSystem.RemoveSource"/> when it goes.
/// </summary>
[ModApi(Since = "0.4")]
public interface ISoundSource
{
    /// <summary>
    /// The position the sound is heard from now (world space, y up).
    /// </summary>
    Vector3 SoundPosition { get; }
}
