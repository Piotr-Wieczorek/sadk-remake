using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// A character's instance data in its batch (docs/remake/renderer.md §7.4, as built for characters). The Compatibility
/// renderer hands a MultiMesh's <c>COLOR</c> and <c>INSTANCE_CUSTOM</c> to the shader as half floats (gles3
/// <c>scene.glsl</c>: <c>unpackHalf2x16(instance_color_custom_data)</c>), exact for whole numbers up to 2048 and to about a
/// thousandth below 2, so every value is laid out to survive that:
/// <list type="bullet">
/// <item><description><c>COLOR.r</c>: the owner's index in the player colour table (<c>sadk_player_colors</c>), -1 none.</description></item>
/// <item><description><c>COLOR.g</c>, <c>COLOR.b</c>: the palette's block in the atlas (column, row; 0..63), -1 none; for a
/// character without a palette, its instance time (<see cref="CharacterLayer.SetInstanceTime"/>, the ship's swell) on the
/// presentation clock as <c>2 × g + b</c> like the clip's start, when it has one.</description></item>
/// <item><description><c>COLOR.a</c>: the clip's speed factor (the slot speed, 1 by default).</description></item>
/// <item><description><c>INSTANCE_CUSTOM.x</c>: the clip index in the skeleton's clip table; <c>-(index + 1)</c> for a clip played once.</description></item>
/// <item><description><c>INSTANCE_CUSTOM.y</c>, <c>.z</c>: the clip's start on the presentation clock (<c>sadk_time</c>, which wraps every
/// hour) as <c>2 × y + z</c>, <c>y</c> a whole number, <c>z</c> in [0, 2).</description></item>
/// <item><description><c>INSTANCE_CUSTOM.w</c>: the character's instance value (<see cref="CharacterLayer.SetInstanceValue"/>), a small whole
/// number its family's shader reads (the ship's swell, <c>characters/ship.gdshader</c>); 0 by default.</description></item>
/// </list>
/// </summary>
public static class CharacterInstance
{
    /// <summary>
    /// The presentation clock's wrap in the shaders (<c>ClockDriver</c>: <c>sadk_time = Game % 3600</c>).
    /// </summary>
    public const double ClockWrap = 3600;

    /// <summary>
    /// The instance's <c>COLOR</c>; <paramref name="time"/> (presentation seconds, any value; wrapped here) takes the palette's
    /// place when there is none.
    /// </summary>
    public static Color Colour(int owner, (int X, int Y)? palette, float speed, double? time = null)
    {
        float o = owner is >= 0 and <= 7 ? owner : -1;
        if (palette is null && time is { } t)
        {
            var (hi, lo) = Split(t);
            return new Color(o, hi, lo, speed);
        }
        return new Color(o, palette?.X ?? -1, palette?.Y ?? -1, speed);
    }

    /// <summary>
    /// The instance's <c>INSTANCE_CUSTOM</c>: the clip (below 0 for none: the rest pose, <see cref="BakedSkeleton.RestClip"/>),
    /// its start in presentation seconds (any value; wrapped here) and the instance value.
    /// </summary>
    public static Color Custom(int clip, bool once, double start, float value = 0)
    {
        var (hi, lo) = Split(start);
        float x = clip < 0 ? BakedSkeleton.RestClip : once ? -(clip + 1) : clip;
        return new Color(x, hi, lo, value);
    }

    // a presentation time wrapped as sadk_time is, as 2 × hi + lo: hi a whole number (exact in a half float), lo in [0, 2)
    static (float Hi, float Lo) Split(double time)
    {
        double t = time % ClockWrap;
        if (t < 0) t += ClockWrap;
        double hi = Math.Floor(t / 2);
        return ((float)hi, (float)(t - 2 * hi));
    }

    /// <summary>
    /// The start a shader reads back from <c>INSTANCE_CUSTOM.y</c> and <c>.z</c>, and the instance time from <c>COLOR.g</c> and
    /// <c>.b</c>.
    /// </summary>
    public static double Start(float y, float z) => 2.0 * y + z;

    /// <summary>
    /// The seconds of a clip's own axis shown at presentation time <paramref name="now"/> (wrapped as <c>sadk_time</c>), as
    /// <c>sadk/skin.gdshaderinc</c> computes it, for whatever the CPU needs of a pose (attachments, events): a looping clip
    /// runs on the global clock, so every character playing it is in phase (the original's shared pose pool,
    /// animation-models.md §3.8), unless <paramref name="ownPhase"/> lets each run from its own start; a clip played once
    /// runs from its start (negative before it). Times <paramref name="globalSpeed"/> (<c>&lt;Animations globalSpeed&gt;</c>)
    /// and the clip's <paramref name="speed"/>.
    /// </summary>
    public static double ClipTime(double now, double start, bool once, bool ownPhase, float globalSpeed, float speed = 1)
    {
        double since = ((now - start + 0.5 * ClockWrap) % ClockWrap + ClockWrap) % ClockWrap - 0.5 * ClockWrap;
        return (once || ownPhase ? since : now) * globalSpeed * speed;
    }
}

/// <summary>
/// The levels of detail by distance (animation-models.md §3.14): the level is raised while the squared distance from the
/// eye is not below the square of the next range (compared with ≥, no hysteresis), then clamped to the levels the
/// character has (<c>SkinnedMeshRenderer::SetInstanceLod</c> S 0076e850, a set with fewer meshes keeps its last).
/// </summary>
public static class CharacterLod
{
    /// <summary>
    /// The level for a squared eye distance; <paramref name="ranges"/> null or <paramref name="levels"/> 1: level 0.
    /// <paramref name="forced"/> (≥ 0) replaces the distance's choice (the original's console variable
    /// <c>Character/ForceLOD</c>, S 00694808), clamped as well.
    /// </summary>
    public static int Band(float distanceSquared, float[]? ranges, int levels, int forced = -1)
    {
        int band = 0;
        if (forced >= 0) band = forced;
        else if (ranges is not null)
            while (band < ranges.Length && distanceSquared >= ranges[band] * ranges[band]) band++;
        return Math.Clamp(band, 0, Math.Max(0, levels - 1));
    }
}
