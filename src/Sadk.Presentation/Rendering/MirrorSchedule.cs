namespace Sadk.Presentation.Rendering;

/// <summary>
/// What the planar mirror does in a frame (<see cref="MirrorSchedule.Next"/>).
/// </summary>
public enum MirrorDraw
{
    /// <summary>The mirror is not drawn: nobody wants it, or no requested box is in view.</summary>
    Off,

    /// <summary>The last picture and the camera it was taken with stay (a frame between two pictures of a lower update rate).</summary>
    Keep,

    /// <summary>One picture is drawn in this frame.</summary>
    Once,

    /// <summary>A picture is drawn in every frame.</summary>
    Always,
}

/// <summary>
/// When the planar mirror (<see cref="MirrorView"/>, renderer.md §8.3) is drawn: while a requested box is in view, every n-th
/// frame at a lower update rate, and in the first <see cref="WarmFrames"/> frames after it became wanted whether or not a
/// box is in view.
/// <para>
/// The warm-up is the remake's own. The mirror's first picture is the most expensive one: the graphics driver builds the
/// mirror view's pipelines for everything it draws. Drawn only when water first comes into view, that froze the game for
/// 0.7 s in the middle of play on a map whose start shows no water (the maintainer's rig, a 1024 x 1024 map, 2026-12-19:
/// a frame of 409 ms, then one of 313 ms). Drawn when the world is shown, the cost lies under the loading panel
/// (<see cref="WorldRenderer.Preparing"/> is true while <see cref="Warming"/>).
/// </para>
/// </summary>
public sealed class MirrorSchedule
{
    /// <summary>
    /// How many pictures the mirror draws when it becomes wanted, before any requested box is in view.
    /// </summary>
    public const int WarmFrames = 2;

    bool wanted;
    int warm, frame;

    /// <summary>
    /// Whether pictures of the warm-up are still to be drawn.
    /// </summary>
    public bool Warming => warm > 0;

    /// <summary>
    /// The world was taken away, or the mirror is not looked after for another reason: the next time it is wanted it warms
    /// up again.
    /// </summary>
    public void Rest()
    {
        wanted = false;
        warm = 0;
    }

    /// <summary>
    /// The update rate's count starts anew (the settings changed).
    /// </summary>
    public void RestartRate() => frame = 0;

    /// <summary>
    /// The frame's decision.
    /// </summary>
    /// <param name="wanted">whether the planar mode is on and someone requests the mirror somewhere</param>
    /// <param name="inView">whether a requested box is in the main camera's view</param>
    /// <param name="rate">a picture every how many frames (1 or less: every frame)</param>
    public MirrorDraw Next(bool wanted, bool inView, int rate)
    {
        if (!wanted)
        {
            Rest();
            return MirrorDraw.Off;
        }
        if (!this.wanted)
        {
            this.wanted = true;
            warm = WarmFrames;
        }
        if (warm > 0)
        {
            warm--;
            return MirrorDraw.Once;
        }
        if (!inView) return MirrorDraw.Off;
        if (rate <= 1) return MirrorDraw.Always;
        return frame++ % rate == 0 ? MirrorDraw.Once : MirrorDraw.Keep;
    }
}
