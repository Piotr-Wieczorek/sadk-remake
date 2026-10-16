using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Attachment points (docs/remake/renderer.md §9; animation-models.md §3.13): what hangs on a bone of a character (a carried
/// good, later tools and the boat) takes <c>boneWorld × characterWorld</c>, with <c>boneWorld</c> the bone's matrix in model
/// space (<c>KModel.boneMatrices</c>, <c>CAnimatedObject::GetBoneIndex</c> S 0076a9f0). The bone's pose is evaluated on the
/// CPU from the same baked keys the vertex shader blends (<see cref="BakedSkeleton"/>), for that one bone only.
/// </summary>
public static class CharacterAttachment
{
    /// <summary>
    /// A bone's matrix in model space at <paramref name="time"/> seconds of a clip's own axis (<see cref="CharacterInstance.ClipTime"/>):
    /// the keys <see cref="BakedSkeleton.Keys"/> picks, blended linearly as <c>sadk/skin.gdshaderinc</c> blends the skin
    /// matrices (<c>inverse(inverseBind) × lerp(skin0, skin1)</c> is <c>lerp(world0, world1)</c>). <paramref name="clip"/>
    /// below 0 is the rest pose. Row-vector convention (<c>System.Numerics</c>).
    /// </summary>
    public static System.Numerics.Matrix4x4 BonePose(BakedSkeleton baked, int clip, bool once, float time, int bone)
    {
        var c = baked.Clips[clip < 0 || clip >= baked.Clips.Count ? BakedSkeleton.RestClip : clip];
        var k = BakedSkeleton.Keys(time, c.FrameCount, c.Length, once);
        var a = baked.BoneWorld(c.FirstFrame + k.Key0, bone);
        if (k.Key1 == k.Key0 || k.T <= 0) return a;
        return System.Numerics.Matrix4x4.Lerp(a, baked.BoneWorld(c.FirstFrame + k.Key1, bone), k.T);
    }

    /// <summary>
    /// A row-vector matrix (<c>v' = v × M</c>) as a Godot transform (the converted models are in Godot's axes already).
    /// </summary>
    public static Transform3D ToTransform(System.Numerics.Matrix4x4 m) => new(
        new Basis(new Vector3(m.M11, m.M12, m.M13), new Vector3(m.M21, m.M22, m.M23), new Vector3(m.M31, m.M32, m.M33)),
        new Vector3(m.M41, m.M42, m.M43));

    /// <summary>
    /// An attachment's world transform from the character's drawn transform and the bone's model-space transform. The
    /// original bakes the character's model scale into the skeleton's positions and draws the character without scale, so
    /// the attached object follows the scaled bone positions but keeps its own size (animation-models.md §3.1); the remake's
    /// instance transform carries the scale, which is taken out of the attachment's rotation here.
    /// </summary>
    public static Transform3D World(Transform3D character, float scale, Transform3D bone)
    {
        var t = character * bone;
        if (scale > 0 && scale != 1) t.Basis = new Basis(t.Basis.X / scale, t.Basis.Y / scale, t.Basis.Z / scale);
        return t;
    }
}
