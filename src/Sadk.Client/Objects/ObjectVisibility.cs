using Godot;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// What a change of an object's visibility asks of its batches (docs/remake/renderer.md §4.7).
/// </summary>
public enum ViewChange
{
    /// <summary>
    /// Nothing: the object's slots stay as they are.
    /// </summary>
    None,

    /// <summary>
    /// The object's slots return to its batches: it is drawn again.
    /// </summary>
    Show,

    /// <summary>
    /// The object's slots leave its batches: it is not drawn at all.
    /// </summary>
    Hide,
}

/// <summary>
/// An object's visibility as its notifier reports it (docs/remake/renderer.md §4.7). Godot reports a notifier entering
/// the view and leaving it again, but never one that was not in view to begin with (renderer_scene_cull.cpp:4444), so
/// a new object is drawn until its notifier has been tested in a drawn frame: then it is settled, and one never reported
/// in view leaves its batches.
/// </summary>
public sealed class ObjectView
{
    /// <summary>
    /// Whether the notifier last reported the object in view of a camera (the main one or the mirror).
    /// </summary>
    public bool InView { get; private set; }

    /// <summary>
    /// Whether the object's slots are in its batches.
    /// </summary>
    public bool Drawn { get; private set; } = true;

    /// <summary>
    /// Whether the notifier has answered (a report, or a drawn frame that tested it without one).
    /// </summary>
    public bool Settled { get; private set; }

    /// <summary>
    /// The count of drawn frames (<c>Engine.GetFramesDrawn</c>) after which a notifier that never reported means the
    /// object is out of view.
    /// </summary>
    public ulong SettleAfter { get; set; } = ulong.MaxValue;

    /// <summary>
    /// The notifier reported the object in view.
    /// </summary>
    public ViewChange Enter()
    {
        InView = Settled = true;
        if (Drawn) return ViewChange.None;
        Drawn = true;
        return ViewChange.Show;
    }

    /// <summary>
    /// The notifier reported the object out of view.
    /// </summary>
    public ViewChange Exit()
    {
        Settled = true;
        InView = false;
        if (!Drawn) return ViewChange.None;
        Drawn = false;
        return ViewChange.Hide;
    }

    /// <summary>
    /// Once <paramref name="framesDrawn"/> has reached <see cref="SettleAfter"/>: an object whose notifier never reported
    /// is out of view.
    /// </summary>
    public ViewChange Settle(ulong framesDrawn)
    {
        if (Settled || framesDrawn < SettleAfter) return ViewChange.None;
        Settled = true;
        if (InView || !Drawn) return ViewChange.None;
        Drawn = false;
        return ViewChange.Hide;
    }
}

/// <summary>
/// The box an object's notifier tests (docs/remake/renderer.md §4.7): its drawn bounds, grown by what a notifier cannot
/// see on its own.
/// </summary>
public static class NotifierBoxes
{
    /// <summary>
    /// The margin around an object's bounds, in world units, for the notifier's answer arriving one frame late
    /// (godot-capabilities.md §6): the map view pans by 0.8 × the eye distance per second, about 2 units per frame at a
    /// distance of 150 and 60 frames per second. The remake's own value.
    /// </summary>
    public const float Margin = 3f;

    /// <summary>
    /// The farthest a shadow is followed towards the sun, in world units (a low sun's shadows grow without bound; the
    /// shadow range ends them long before). The remake's own value.
    /// </summary>
    public const float MaxShadowReach = 40f;

    /// <summary>
    /// The notifier box of an object: its world bounds grown by <paramref name="margin"/> on every side and by the reach
    /// of its shadow, which notifiers do not see (shadow passes are not culled for them): along the light's horizontal
    /// direction by the object's height over its foot divided by the tangent of the sun's elevation, at most
    /// <paramref name="maxReach"/>, and down by as much, for ground that falls away under the shadow.
    /// </summary>
    /// <param name="bounds">the object's drawn bounds in world space</param>
    /// <param name="footY">the height the object stands on (its transform's origin)</param>
    /// <param name="lightTravel">the direction the sunlight travels (down for a sun above the world); zero for none</param>
    /// <param name="margin">the margin on every side</param>
    /// <param name="maxReach">the farthest a shadow is followed</param>
    public static Aabb For(Aabb bounds, float footY, Vector3 lightTravel, float margin = Margin, float maxReach = MaxShadowReach)
    {
        var box = bounds;
        float height = bounds.End.Y - footY;
        if (lightTravel.Y < 0 && height > 0)
        {
            var across = new Vector2(lightTravel.X, lightTravel.Z);
            float reach = MathF.Min(height * across.Length() / -lightTravel.Y, maxReach);
            if (reach > 0)
            {
                var dir = across.Normalized() * reach;
                var shadow = new Aabb(bounds.Position + new Vector3(dir.X, -reach, dir.Y), bounds.Size + new Vector3(0, reach, 0));
                box = box.Merge(shadow);
            }
        }
        return box.Grow(margin);
    }
}
