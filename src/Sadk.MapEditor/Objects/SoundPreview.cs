using Godot;
using Sadk.Presentation.Audio;

namespace Core.MapEditor.Objects;

/// <summary>
/// A sound heard once from the object list (the maintainer, 2026-12-10: a click on an ambient sound plays it): played at the
/// listener and following it while the camera moves, so it is heard at its full volume, until the next click in the list, the
/// editor's close, or <see cref="Seconds"/> (an ambient sound loops). The map's own ambient sounds are held silent meanwhile
/// (<see cref="AudioService.AmbientsHeld"/>; the maintainer, 2026-12-11), so the one chosen is heard alone. The listener, not the camera: a positional sound starts
/// only within its record's audible distance of the listener (<see cref="AudioMath.Audible"/>), one unit for the ambient
/// records, and the listener lies on the camera's line of sight near the ground, far below the camera.
/// </summary>
internal static class SoundPreview
{
    /// <summary>
    /// The longest a preview plays.
    /// </summary>
    public const double Seconds = 8;

    sealed class Source(AudioService audio) : ISoundSource
    {
        public Vector3 SoundPosition => audio.ListenerPosition;
    }

    static Source? playing;

    /// <summary>
    /// Plays a sound record at the listener, the last preview stopped.
    /// </summary>
    public static void Play(EditorContext c, int sound)
    {
        Stop();
        if (AudioService.Current is not { } audio || !c.Renderer.IsInsideTree()) return;
        var source = playing = new Source(audio);
        audio.AmbientsHeld = true;
        audio.Play3D(sound, audio.ListenerPosition, source);
        c.Renderer.GetTree().CreateTimer(Seconds).Timeout += () =>
        {
            if (playing == source) Stop();
        };
    }

    /// <summary>
    /// Stops the preview playing (its looping sound ends; a sound that does not loop plays to its end).
    /// </summary>
    public static void Stop()
    {
        if (playing is null) return;
        if (AudioService.Current is { } audio)
        {
            audio.RemoveSource(playing);
            audio.AmbientsHeld = false;
        }
        playing = null;
    }
}
