using System.Numerics;
using Sadk.Formats.Gltf;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// One clip of a baked skeleton (docs/remake/renderer.md §9, the clip table): the animation file it comes from, its first
/// row (frame) in the animation texture, its key count and its length in seconds of the file's own time axis.
/// </summary>
public readonly record struct BakedClip(string File, int FirstFrame, int FrameCount, float Length);

/// <summary>
/// Which keys a clip shows at a time and how far it is from the first to the second (the original's
/// <c>KAnimation::ComputeKeyInterp</c> S 0072d650 with the play-once hold of <c>KAnimationControl::Advance</c> S 007301e0;
/// animation-models.md §3.4, §3.5): the picture is <c>lerp(key0, key1, T)</c>.
/// </summary>
public readonly record struct ClipKeys(int Key0, int Key1, float T);

/// <summary>
/// A skeleton with every clip that plays on it sampled once on the CPU (docs/remake/renderer.md §9): per clip, per key, per
/// bone the skin matrix <c>inverseBind × world</c> in model space (animation-models.md §3.6), as three columns of four
/// floats, so a shader skins a vertex with three dot products. The clips are sampled at their own key times (the converted
/// keys are evenly spaced, key i at i × length / keyCount), so nothing is resampled; a shader blends two neighbouring keys.
/// <para>
/// The frames go into one RGBA32F texture per skeleton (<see cref="Texel"/>): a frame is <c>3 × bones</c> texels of one row,
/// several frames side by side up to <see cref="MaxWidth"/> texels, the next frames on the next rows. The clip table
/// (<see cref="Clips"/>) gives each clip's first frame, key count and length.
/// </para>
/// <para>
/// Bones are the skeleton's; meshes are bound to it by bone name when they are built (<see cref="CharacterMeshData"/>), so one
/// texture serves every mesh and every level of detail of the skeleton.
/// </para>
/// </summary>
public sealed class BakedSkeleton
{
    /// <summary>
    /// The widest animation texture in texels (the remake's own limit, inside what every renderer and integrated GPU
    /// takes).
    /// </summary>
    public const int MaxWidth = 4096;

    /// <summary>
    /// Clip 0 of every skeleton: its rest pose, one frame (what a character shows without an animation; the settler
    /// skeleton's rest pose is turned by its constant inverse bind, animation-models.md §2.6).
    /// </summary>
    public const int RestClip = 0;

    readonly List<BakedClip> clips = new();
    readonly Dictionary<string, int> clipByFile = new(StringComparer.OrdinalIgnoreCase);
    readonly List<float[]> frames = new();

    public string Name { get; }
    public int BoneCount { get; }
    public IReadOnlyList<string> BoneNames { get; }
    public IReadOnlyList<int> Parents { get; }

    /// <summary>
    /// The clip table, in the order the clips were added.
    /// </summary>
    public IReadOnlyList<BakedClip> Clips => clips;

    /// <summary>
    /// Problems met while baking (an animation without a part named like the skeleton, tracks of bones the skeleton lacks).
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// Frames held (rows of the clip table summed).
    /// </summary>
    public int FrameCount => frames.Count;

    /// <summary>
    /// Frames side by side in one row of the texture.
    /// </summary>
    public int FramesPerRow => Math.Max(1, Math.Min(MaxWidth / (3 * Math.Max(1, BoneCount)), Math.Max(1, frames.Count)));

    public int Width => FramesPerRow * 3 * BoneCount;
    public int Height => Math.Max(1, (frames.Count + FramesPerRow - 1) / FramesPerRow);

    readonly SadkSkeleton skeleton;
    readonly Matrix4x4[] restLocal;
    Vector3 boneMin = new(float.MaxValue), boneMax = new(float.MinValue);

    /// <summary>
    /// The bounds of the bones' positions in model space over every frame baked (and the rest pose).
    /// </summary>
    public (Vector3 Min, Vector3 Max) BoneBounds => (boneMin, boneMax);

    /// <summary>
    /// The skeleton baked.
    /// </summary>
    public SadkSkeleton Skeleton => skeleton;

    public BakedSkeleton(SadkSkeleton skeleton)
    {
        this.skeleton = skeleton;
        Name = skeleton.Name;
        BoneCount = skeleton.Bones.Count;
        BoneNames = skeleton.Bones.Select(b => b.Name).ToArray();
        Parents = skeleton.Bones.Select(b => b.Parent).ToArray();
        restLocal = skeleton.Bones.Select(b => b.Local).ToArray();
        foreach (var w in skeleton.RestWorld())
        {
            boneMin = Vector3.Min(boneMin, w.Translation);
            boneMax = Vector3.Max(boneMax, w.Translation);
        }
        frames.Add(SkinFrame(null, Array.Empty<int>(), 0));
        clips.Add(new BakedClip("", 0, 1, 0));
    }

    /// <summary>
    /// The clip index of an animation file, or -1 when it was not added (or had nothing for this skeleton).
    /// </summary>
    public int ClipOf(string file) => clipByFile.GetValueOrDefault(file, -1);

    /// <summary>
    /// Adds the clip of an animation file once: of the file's animations the first named like the skeleton, else the
    /// first (with a log line), as <c>CAnimatedObject::AddAnimation</c> S 0076b230 picks it. Returns its index, or -1 for a
    /// file without animations.
    /// </summary>
    public int Add(string file, IReadOnlyList<SadkAnimation> animations)
    {
        if (clipByFile.TryGetValue(file, out int known)) return known;
        var anim = animations.FirstOrDefault(a => a.Name == Name);
        if (anim is null)
        {
            if (animations.Count == 0)
            {
                Log.Add($"{file}: holds no animation (the original plays none either: AnimResMgr::LoadAnimation returns -1, S 004de400)");
                clipByFile[file] = -1;
                return -1;
            }
            anim = animations[0];
            Log.Add($"{file}: no animation named \"{Name}\" (the skeleton's name): the first, \"{anim.Name}\"");
        }
        var bind = BindTracks(anim, file);
        int first = frames.Count;
        for (int k = 0; k < anim.KeyCount; k++) frames.Add(SkinFrame(anim, bind, k));
        clips.Add(new BakedClip(file, first, anim.KeyCount, anim.Length));
        clipByFile[file] = clips.Count - 1;
        return clips.Count - 1;
    }

    /// <summary>
    /// The skin matrix of a bone in a frame (row-vector convention, as <c>System.Numerics</c> and the original:
    /// <c>v' = v × M</c>).
    /// </summary>
    public Matrix4x4 Skin(int frame, int bone)
    {
        var f = frames[frame];
        int o = bone * 12;
        // the columns stored for the shader back into a row-vector matrix
        return new Matrix4x4(
            f[o + 0], f[o + 4], f[o + 8], 0,
            f[o + 1], f[o + 5], f[o + 9], 0,
            f[o + 2], f[o + 6], f[o + 10], 0,
            f[o + 3], f[o + 7], f[o + 11], 1);
    }

    /// <summary>
    /// A bone's world matrix in model space at a frame (<c>KModel.boneMatrices</c>, what attachments hang on,
    /// animation-models.md §3.13): <c>inverse(inverseBind) × skin</c>.
    /// </summary>
    public Matrix4x4 BoneWorld(int frame, int bone)
    {
        Matrix4x4.Invert(skeleton.Bones[bone].InverseBind, out var bind);
        return bind * Skin(frame, bone);
    }

    /// <summary>
    /// The texture's data: RGBA32F texels, row by row (<see cref="Width"/> × <see cref="Height"/>); frame <c>f</c>, bone
    /// <c>b</c>, column <c>c</c> (0..2) is texel <see cref="Texel"/>. Column c holds <c>(M1c, M2c, M3c, M4c)</c> of the skin
    /// matrix, so <c>x' = dot(column0, (x, y, z, 1))</c>.
    /// </summary>
    public float[] TextureData()
    {
        int w = Width, h = Height, fpr = FramesPerRow;
        var data = new float[w * h * 4];
        for (int f = 0; f < frames.Count; f++)
        {
            var (x, y) = Texel(f, 0, 0, fpr, BoneCount);
            Array.Copy(frames[f], 0, data, (y * w + x) * 4, BoneCount * 12);
        }
        return data;
    }

    /// <summary>
    /// The texel of frame <paramref name="frame"/>, bone <paramref name="bone"/>, column <paramref name="column"/>: the shader's
    /// arithmetic (<c>sadk/skin.gdshaderinc</c>).
    /// </summary>
    public static (int X, int Y) Texel(int frame, int bone, int column, int framesPerRow, int bones) =>
        ((frame % framesPerRow) * 3 * bones + bone * 3 + column, frame / framesPerRow);

    /// <summary>
    /// The clip table as RGBA32F texels, one per clip: first frame, key count, length, 0.
    /// </summary>
    public float[] ClipTableData()
    {
        var data = new float[Math.Max(1, clips.Count) * 4];
        for (int i = 0; i < clips.Count; i++)
        {
            data[i * 4] = clips[i].FirstFrame;
            data[i * 4 + 1] = clips[i].FrameCount;
            data[i * 4 + 2] = clips[i].Length;
        }
        return data;
    }

    // each track's bone (the first of its name, KSkeleton::FindBoneIndex); a track whose bone is missing is ignored (S 00730070)
    int[] BindTracks(SadkAnimation anim, string file)
    {
        var bind = new int[anim.Tracks.Count];
        var missing = new List<string>();
        for (int t = 0; t < bind.Length; t++)
        {
            bind[t] = skeleton.FindBone(anim.Tracks[t].Bone);
            if (bind[t] < 0) missing.Add(anim.Tracks[t].Bone);
        }
        if (missing.Count > 0) Log.Add($"{file}: tracks of bones the skeleton lacks, ignored: {string.Join(", ", missing.Take(6))}");
        return bind;
    }

    // one key: bones without a track keep their bind key (the blend's fallback, animation-models.md §3.5); world and skin
    // matrices as KModel::UpdateBoneMatrices S 0072c340 with the identity root (pool instances, S 006ad380)
    float[] SkinFrame(SadkAnimation? anim, int[] bind, int key)
    {
        var local = (Matrix4x4[])restLocal.Clone();
        for (int t = 0; t < bind.Length; t++)
        {
            if (bind[t] < 0) continue;
            var tr = anim!.Tracks[t];
            var bone = skeleton.Bones[bind[t]];
            var m = Matrix4x4.CreateFromQuaternion(tr.Rotations is { } r ? r[key] : bone.Rotation);
            m.Translation = tr.Translations is { } p ? p[key] : bone.Translation;
            local[bind[t]] = m;
        }
        var world = new Matrix4x4[BoneCount];
        var frame = new float[BoneCount * 12];
        for (int b = 0; b < BoneCount; b++)
        {
            world[b] = Parents[b] >= 0 ? local[b] * world[Parents[b]] : local[b];
            boneMin = Vector3.Min(boneMin, world[b].Translation);
            boneMax = Vector3.Max(boneMax, world[b].Translation);
            var s = skeleton.Bones[b].InverseBind * world[b];
            int o = b * 12;
            frame[o + 0] = s.M11; frame[o + 1] = s.M21; frame[o + 2] = s.M31; frame[o + 3] = s.M41;
            frame[o + 4] = s.M12; frame[o + 5] = s.M22; frame[o + 6] = s.M32; frame[o + 7] = s.M42;
            frame[o + 8] = s.M13; frame[o + 9] = s.M23; frame[o + 10] = s.M33; frame[o + 11] = s.M43;
        }
        return frame;
    }

    /// <summary>
    /// The keys a clip of <paramref name="keyCount"/> keys over <paramref name="length"/> seconds shows at
    /// <paramref name="time"/> seconds of its own axis (animation-models.md §3.4, §3.5). Looping: the fraction of the current
    /// loop picks the key, the interval after the last key blends back to key 0. Played once: the same within the first
    /// loop, except that from the last key on (the final <c>length / keyCount</c> seconds) the last key shows unblended,
    /// and from <c>length</c> on it is held; before 0 the first key shows. The shader computes the same
    /// (<c>sadk/skin.gdshaderinc</c>).
    /// </summary>
    public static ClipKeys Keys(float time, int keyCount, float length, bool once)
    {
        if (keyCount <= 1 || !(length > 0)) return new ClipKeys(0, 0, 0);
        if (once)
        {
            if (time <= 0) return new ClipKeys(0, 0, 0);
            if (time >= length) return new ClipKeys(keyCount - 1, keyCount - 1, 0);
        }
        double u = time / (double)length;
        double f = (u - Math.Floor(u)) * keyCount;
        int key0 = Math.Min((int)Math.Floor(f), keyCount - 1);
        if (key0 == keyCount - 1 && once) return new ClipKeys(key0, key0, 0);
        int key1 = key0 < keyCount - 1 ? key0 + 1 : 0;
        return new ClipKeys(key0, key1, (float)(f - key0));
    }
}
