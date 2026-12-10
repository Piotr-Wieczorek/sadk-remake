using Godot;
using Sadk.Presentation.Audio;

namespace Core.MapEditor.Objects;

/// <summary>
/// A sound heard once from the object list (the maintainer, 2026-12-10: a click on an ambient sound plays it): played at the
/// camera, so it is heard at its full volume, until the next click in the list, the editor's close, or <see cref="Seconds"/>
/// (an ambient sound loops).
/// </summary>
internal static class SoundPreview
{
    /// <summary>
    /// The longest a preview plays.
    /// </summary>
    public const double Seconds = 8;

    sealed class Source(Vector3 at) : ISoundSource
    {
        public Vector3 SoundPosition => at;
    }

    static Source? playing;

    /// <summary>
    /// Plays a sound record at the camera, the last preview stopped.
    /// </summary>
    public static void Play(EditorContext c, int sound)
    {
        Stop();
        if (AudioService.Current is not { } audio || !c.Renderer.IsInsideTree()) return;
        var at = c.Renderer.Camera.GlobalPosition;
        var source = playing = new Source(at);
        audio.Play3D(sound, at, source);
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
        AudioService.Current?.RemoveSource(playing);
        playing = null;
    }
}
