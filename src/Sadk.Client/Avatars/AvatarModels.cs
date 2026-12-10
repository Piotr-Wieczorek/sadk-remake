using Core.Game.Rendering.Buildings;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Formats.Lobby;
using Sadk.Formats.Settings;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Avatars;

/// <summary>
/// The in-game avatars (<c>S2CG::InGameAvatar</c>, ctor S 0068bc10, the shared renderer <c>g_pAvatarRenderer</c> S 0088b900): an
/// avatar is loaded once by its name and kept (<c>InGameAvatar::EnsureAvatarLoaded</c> S 0068c460: <c>FindAvatarIndex</c>
/// S 0068b7a0 by the exact name, else <c>LoadAvatar</c> S 0068bf30). <c>LoadAvatar</c> opens <c>"%s.npc"</c> (S 007e6380) by the
/// name alone, which the remake reads converted as <c>game/npc/&lt;name&gt;.xml</c> (<see cref="NpcFile"/>); a name with no file
/// shows nothing, silently. The models it names (<c>[data]/avatars/…</c>) are the lobby's, found by their file name in
/// <c>lobby/avatars</c> (<see cref="NpcFile.Stem"/>).
/// <para>
/// [TODO] S 0068bf30: a network player's own avatar (<c>bUser</c>: <c>&lt;MyDocuments&gt;\…\users\%s.avo</c>, S 007e6388), which
/// needs the lobby's avatar files.
/// </para>
/// </summary>
[ModApi]
public sealed class AvatarModels
{
    /// <summary>
    /// The avatars' shader (<c>ingame_avatar.fx</c>, technique <c>InGameDisplay</c>); a mod replaces it by shipping the file.
    /// </summary>
    public const string ShaderPath = "shaders/characters/avatar.gdshader";

    /// <summary>
    /// The folder the avatars' models and textures are found in.
    /// </summary>
    public const string ModelFolder = "lobby/avatars";

    readonly RenderContext rc;
    readonly Dictionary<string, AvatarModel?> loaded = new(StringComparer.Ordinal);
    Dictionary<string, VfsEntry>? files;
    Shader? shader;
    float? scale;

    /// <summary>
    /// The model scale every avatar is loaded with: <c>&lt;Characters scale&gt;</c> of <c>settler_config.xml</c> (the float S 008816e0
    /// that <c>CCharacterMgr::LoadFromXml</c> S 00695130 fills, 1.0 in the image), which <c>InGameAvatarData::LoadFromFile</c>
    /// S 0068b850 passes to <c>CAnimatedObject::Load</c> S 0076b4a0 and <c>CMesh::Load</c> S 0076e0d0 as the target unit scale
    /// (<c>KFile::ApplyImportTransform</c> S 0072a9a0 scales meshes, bones and keys by it): the settlers' 1.2.
    /// </summary>
    public float Scale => scale ??= CharacterSettings.Load(rc.Document).Scale ?? 1f;

    /// <param name="rc">where the files are read</param>
    public AvatarModels(RenderContext rc) => this.rc = rc;

    /// <summary>
    /// The renderer of a render context: one per context, as the original has one (<c>g_pAvatarRenderer</c>).
    /// </summary>
    public static AvatarModels Of(RenderContext rc)
    {
        lock (shared)
        {
            if (!shared.TryGetValue(rc, out var m)) shared.Add(rc, m = new AvatarModels(rc));
            return m;
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RenderContext, AvatarModels> shared = new();

    /// <summary>
    /// What went wrong while loading (a missing model, texture or clip).
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// <c>PanelCinematic::PreloadSpeaker</c> S 0062d520 and <c>EnsureAvatarLoaded</c> S 0068c460: the avatar of a name, loaded on
    /// the first call; null for <c>none</c> (S 007e0ed8), an empty name or a name without a file.
    /// </summary>
    public AvatarModel? Load(string name)
    {
        if (name.Length == 0 || name == "none") return null;
        if (loaded.TryGetValue(name, out var known)) return known;
        AvatarModel? model = null;
        if (Description(name) is { } npc)
        {
            try { model = Build(name, npc); }
            catch (AssetLoadException x) { Report($"avatar {name}: {x.Message}"); }
        }
        loaded[name] = model;
        return model;
    }

    /// <summary>
    /// The converted description of an avatar: <c>game/npc/&lt;name&gt;.xml</c>, its name's case as the file system takes it
    /// [inferred: the original opens the file on a Windows file system].
    /// </summary>
    public NpcFile? Description(string name)
    {
        string path = NpcFile.ConvertedPath(name);
        var entry = rc.Vfs.Find(path) ?? rc.Vfs.EnumerateFiles().FirstOrDefault(e => e.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;
        return rc.Document(entry.Path)?.Root is { } root ? NpcFile.FromXml(root) : null;
    }

    VfsEntry? File(string reference, params string[] extensions)
    {
        files ??= rc.Vfs.EnumerateFiles()
            .Where(e => e.Path.StartsWith(ModelFolder + "/", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.Path.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First());
        string stem = NpcFile.Stem(reference).ToLowerInvariant();
        foreach (var ext in extensions)
            if (files.TryGetValue($"{ModelFolder}/{stem}{ext}".ToLowerInvariant(), out var e)) return e;
        return null;
    }

    ModelAsset? Model(string reference)
    {
        if (File(reference, ".glb") is not { } e)
        {
            Report($"{reference}: no model {NpcFile.Stem(reference)}.glb in {ModelFolder}");
            return null;
        }
        return rc.Assets.Load<object>(e.Path, AssetKinds.Model) as ModelAsset;
    }

    AvatarModel? Build(string name, NpcFile npc)
    {
        // InGameAvatarData::LoadFromFile S 0068b850: the skeleton (CAnimatedObject::Load S 0076b4a0, scale 1.0)
        if (Model(npc.Skeleton) is not { } skeletonModel || skeletonModel.Data.Skeletons.Count == 0)
        {
            Report($"avatar {name}: skeleton {npc.Skeleton} not found: not drawn");
            return null;
        }
        var skeleton = skeletonModel.Data.Skeletons[0];
        shader ??= LoadShader();
        if (shader is null) return null;
        var parts = new List<AvatarPart>();
        foreach (var part in npc.Parts)
        {
            if (Model(part.Mesh) is not { } mesh) continue;
            // the colour-index texture (Texture_DecrementIndexChannel S 00692170 is the shader's) and the palette block
            var index = File(part.ColorIndex, ".dds", ".png") is { } t ? rc.Texture(t.Path) : null;
            if (index is null) Report($"avatar {name}: texture {part.ColorIndex} not found");
            var palette = AvatarPalette.Texture(part.Palette);
            foreach (var m in mesh.Data.Meshes)
            {
                // the parts' skinned meshes; the files' unskinned markers (a 6-vertex "Bip01") hang on no bone and are not drawn
                // [inferred: SkinnedMeshRenderer draws the skinned subsets]
                if (!m.IsSkinned || !mesh.Meshes.TryGetValue(m.Name, out var array)) continue;
                var skin = new Skin();
                foreach (var bone in m.BoneNames)
                {
                    int b = skeleton.FindBone(bone);
                    if (b < 0) { Report($"avatar {name}: {part.Mesh}: bone {bone} is not in {npc.Skeleton}: bound to its first bone"); b = 0; }
                    skin.AddBind(b, BuildingVisuals.ToGodot(skeleton.Bones[b].InverseBind));
                }
                var material = new ShaderMaterial { Shader = shader };
                material.SetShaderParameter("index_tex", index!);
                material.SetShaderParameter("palette_tex", palette);
                parts.Add(new AvatarPart(array, skin, material));
            }
        }
        // the idle clip (AnimResMgr::LoadAnimation S 004de400 when the string is not empty; a .gr2 of two files has no
        // converted model and leaves the rest pose)
        Animation? idle = null;
        if (npc.Idle.Length > 0)
        {
            if (File(npc.Idle, ".glb") is { } clipFile && rc.Assets.Load<object>(clipFile.Path, AssetKinds.Model) is ModelAsset clip
                && Pick(clip.Data.Animations, skeleton) is { } anim)
            {
                idle = BuildingVisuals.ToAnimation(anim, skeleton, AvatarModel.SkeletonNode);
                idle.LoopMode = Animation.LoopModeEnum.Linear;
            }
            else Report($"avatar {name}: idle clip {npc.Idle} not found: the rest pose");
        }
        return new AvatarModel(name, npc, skeleton, parts, idle, Scale);
    }

    // AddAnimation S 0076b230: the variant whose name is the skeleton's, else the first
    static SadkAnimation? Pick(List<SadkAnimation> clips, SadkSkeleton skeleton) =>
        clips.FirstOrDefault(a => a.Name == skeleton.Name) ?? (clips.Count > 0 ? clips[0] : null);

    Shader? LoadShader()
    {
        try { return rc.Assets.Load<Shader>(ShaderPath, AssetKinds.Shader); }
        catch (AssetLoadException x)
        {
            Report($"{ShaderPath}: {x.Message}: no avatar is drawn");
            return null;
        }
    }

    void Report(string line)
    {
        if (Log.Contains(line)) return;
        Log.Add(line);
        GD.PrintErr($"core.game: {line}");
    }
}

/// <summary>
/// A drawn part: its mesh, its binding to the skeleton and its material.
/// </summary>
public sealed record AvatarPart(ArrayMesh Mesh, Skin Skin, ShaderMaterial Material);

/// <summary>
/// A loaded avatar (<c>InGameAvatarData</c>): the skeleton, the parts and the idle clip, from which a view makes its nodes
/// (<see cref="Instantiate"/>).
/// </summary>
public sealed class AvatarModel
{
    /// <summary>
    /// The skeleton node's name under the avatar's root (the clip's tracks are bound to it).
    /// </summary>
    public const string SkeletonNode = "Skeleton";

    internal AvatarModel(string name, NpcFile npc, SadkSkeleton skeleton, IReadOnlyList<AvatarPart> parts, Animation? idle, float scale)
    {
        Scale = scale;
        Name = name;
        Npc = npc;
        Skeleton = skeleton;
        Parts = parts;
        Idle = idle;
    }

    /// <summary>
    /// The avatar's name (the <c>.npc</c> file's).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Its description.
    /// </summary>
    public NpcFile Npc { get; }

    /// <summary>
    /// The skeleton, in Godot's axes (the converted model's: the engine's with z negated, <c>ImportTransform</c>).
    /// </summary>
    public SadkSkeleton Skeleton { get; }

    /// <summary>
    /// The drawn parts.
    /// </summary>
    public IReadOnlyList<AvatarPart> Parts { get; }

    /// <summary>
    /// The idle clip, looped; null for the rest pose.
    /// </summary>
    public Animation? Idle { get; }

    /// <summary>
    /// The model scale (<see cref="AvatarModels.Scale"/>), applied to the avatar's root node: the same as the original's
    /// scaling of the mesh, the bones and the keys at load, since it scales about the origin.
    /// </summary>
    public float Scale { get; }

    /// <summary>
    /// The avatar's nodes: a root at the origin with the identity matrix (<c>Avatar::ctor</c> S 0068b530, <c>SetWorldTransform</c>), the skeleton
    /// with the parts, and a player that loops the idle clip in real time (<c>Avatar::ctor</c> S 0068b530: speed
    /// <c>1 / g_AnimTimeScale</c> × <c>g_AnimTimeScale</c>). Every material is the avatar's own copy.
    /// </summary>
    public Node3D Instantiate(out AnimationPlayer? player, out IReadOnlyList<MeshInstance3D> meshes)
    {
        var root = new Node3D { Name = Name, Scale = new Vector3(Scale, Scale, Scale) };
        var sk = new Skeleton3D { Name = SkeletonNode };
        foreach (var b in Skeleton.Bones)
        {
            int i = sk.AddBone(sk.FindBone(b.Name) < 0 ? b.Name : $"{b.Name}#{sk.GetBoneCount()}");
            if (b.Parent >= 0) sk.SetBoneParent(i, b.Parent);
            sk.SetBoneRest(i, BuildingVisuals.ToGodot(b.Local));
        }
        sk.ResetBonePoses();
        root.AddChild(sk);
        var list = new List<MeshInstance3D>();
        foreach (var p in Parts)
        {
            var mi = new MeshInstance3D { Mesh = p.Mesh, Skin = p.Skin, MaterialOverride = (Material)p.Material.Duplicate() };
            sk.AddChild(mi);
            mi.Skeleton = "..";
            list.Add(mi);
        }
        meshes = list;
        player = null;
        if (Idle is not null)
        {
            player = new AnimationPlayer { Name = "Idle" };
            var lib = new AnimationLibrary();
            lib.AddAnimation("idle", Idle);
            player.AddAnimationLibrary("", lib);
            root.AddChild(player);
            player.RootNode = player.GetPathTo(root);
        }
        return root;
    }
}

/// <summary>
/// A part's palette as a texture (<c>Palette256::CreateTexture</c> S 0050e4a0): 16 × 16 texels, entry i at (i % 16, i / 16), each
/// entry's four bytes moved as they are into an X8R8G8B8 texel (memory B, G, R, X).
/// </summary>
public static class AvatarPalette
{
    /// <summary>
    /// The entries as RGB colours (the fourth byte is not read: the texture is X8R8G8B8).
    /// </summary>
    public static Color[] Colours(byte[] palette)
    {
        var c = new Color[256];
        for (int i = 0; i < 256 && i * 4 + 3 < palette.Length; i++)
            c[i] = Color.Color8(palette[i * 4 + 2], palette[i * 4 + 1], palette[i * 4]);
        return c;
    }

    /// <summary>
    /// The 16 × 16 texture.
    /// </summary>
    public static ImageTexture Texture(byte[] palette)
    {
        var image = Image.CreateEmpty(16, 16, false, Image.Format.Rgb8);
        var c = Colours(palette);
        for (int i = 0; i < 256; i++) image.SetPixel(i % 16, i / 16, c[i]);
        return ImageTexture.CreateFromImage(image);
    }
}
