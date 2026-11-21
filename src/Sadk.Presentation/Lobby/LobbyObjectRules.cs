using Sadk.Formats.Lobby;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The render-mask categories of the lobby's objects (<c>IGfxObj::SetRenderMaskFromCategory</c> S 0051d410, the bits of
/// <c>CLobby.renderMask</c> +0x50 and its switches <c>rmDefault</c> .. <c>rmMiniGame</c> at +0x25c..+0x263; lobby-world-client.md
/// §2.1, §2.4). An object is drawn only while its category's bit is set. [known] the six names and their bits; the minigame
/// bit is [inferred] from the order of the switches.
/// </summary>
[Flags]
public enum LobbyRenderCategory
{
    None = 0,
    Default = 1,
    Terrain = 2,
    Character = 4,
    BuildingMajor = 8,
    BuildingMinor = 0x10,
    VegetationMajor = 0x20,
    VegetationMinor = 0x40,
    MiniGame = 0x80,
    All = 0xff,
}

/// <summary>
/// How an object class fades with distance: opaque up to <see cref="Start"/>, falling linearly to nothing at
/// <see cref="End"/>, nothing drawn beyond (<c>CGfxObjStd</c> S 00518b70; lobby-world-client.md §3.11).
/// </summary>
public readonly record struct LobbyFade(float Start, float End);

/// <summary>
/// What Godot's visibility range needs for a <see cref="LobbyFade"/>: the object is seen from <see cref="Begin"/> to
/// <see cref="End"/> and fades over the last <see cref="Margin"/> units (<c>visibility_range_end_margin</c> with
/// <c>VisibilityRangeFadeMode.Self</c>). [inferred] that Godot's end margin is the fade zone below <c>End</c>.
/// </summary>
public readonly record struct LobbyVisibilityRange(float Begin, float End, float Margin);

/// <summary>
/// The rules that turn a <see cref="LobbyObjectClass"/> (<c>lobbyobj.xml</c>) into what the world view builds, apart from
/// Godot's nodes so they can be tested.
/// </summary>
public static class LobbyObjectRules
{
    /// <summary>
    /// The gfx classes whose objects are a mesh of a model file: <c>std</c> (scenery, buildings) and <c>skydome</c> (the sky's
    /// dome and cloud planes). The others (<c>avatar</c> and the minigame boards) are the later phases'. [known] S 00502a90
    /// </summary>
    public static bool IsStaticMesh(LobbyObjectClass c) => c.GfxClass is "std" or "skydome";

    /// <summary>
    /// Whether the class's objects are drawn at all: a static mesh with a file and without <c>visible="false"</c> (such an
    /// object, the table spots, is only pickable). [known] S 005191c0
    /// </summary>
    public static bool IsDrawn(LobbyObjectClass c) => IsStaticMesh(c) && c.File is { Length: > 0 } && c.Visible;

    /// <summary>
    /// The category of <c>lod_class</c>: <c>building_major</c> 8, <c>building_minor</c> 0x10, <c>vegetation_major</c> 0x20,
    /// <c>vegetation_minor</c> 0x40, <c>terrain</c> 2, <c>character</c> 4, absent or any other value 1. [known] S 0051d410
    /// </summary>
    public static LobbyRenderCategory Category(LobbyObjectClass c) => c.LodClass switch
    {
        "building_major" => LobbyRenderCategory.BuildingMajor,
        "building_minor" => LobbyRenderCategory.BuildingMinor,
        "vegetation_major" => LobbyRenderCategory.VegetationMajor,
        "vegetation_minor" => LobbyRenderCategory.VegetationMinor,
        "terrain" => LobbyRenderCategory.Terrain,
        "character" => LobbyRenderCategory.Character,
        _ => LobbyRenderCategory.Default,
    };

    /// <summary>
    /// The categories drawn at the option "object details" 0, 1 and 2: all but <c>building_minor</c> and
    /// <c>vegetation_minor</c> at 0, all but <c>building_minor</c> at 1, all at 2 (<c>LobbyRenderSettings::Apply</c>; the
    /// switches are rewritten every frame from the option). A value above 2 draws all, one below 0 as 0. [known] S 005006e0,
    /// S 004f5290; the range is [inferred]
    /// </summary>
    public static LobbyRenderCategory CategoriesAtDetails(int objectDetails) => objectDetails switch
    {
        <= 0 => LobbyRenderCategory.All & ~(LobbyRenderCategory.BuildingMinor | LobbyRenderCategory.VegetationMinor),
        1 => LobbyRenderCategory.All & ~LobbyRenderCategory.BuildingMinor,
        _ => LobbyRenderCategory.All,
    };

    /// <summary>
    /// The class's fade, or null without one. Beyond <c>fadeout_end</c> nothing is drawn; an end without a start is a hard cut
    /// (the start's default is the largest float, so there is no ramp before it); a start without an end never ends.
    /// [known] S 005191c0, S 00518b70
    /// </summary>
    public static LobbyFade? Fade(LobbyObjectClass c) =>
        c.FadeoutEnd is { } end ? new LobbyFade(Math.Min(c.FadeoutStart ?? end, end), end) : null;

    /// <summary>
    /// Godot's visibility range for a fade: seen from the object's origin out to <c>End</c>, fading over the distance
    /// <c>End − Start</c>.
    /// </summary>
    public static LobbyVisibilityRange VisibilityRange(LobbyFade fade) => new(0, fade.End, fade.End - fade.Start);

    /// <summary>
    /// The model file and the mesh the class names (<c>file</c>, <c>mesh</c>); the mesh is null when the class names none
    /// (the file's every drawn mesh: <c>CMesh::Load</c> S 0050b5b0 is handed a null name) [inferred]. Null without a file.
    /// </summary>
    public static (string File, string? Mesh)? Model(LobbyObjectClass c) =>
        c.File is { Length: > 0 } f ? (f, c.Mesh is { Length: > 0 } m ? m : null) : null;
}

/// <summary>
/// The draw order of ranked objects (the sky's cloud planes, the water): <c>rank</c> is a fixed key (default −1) and ranked
/// objects are drawn after the opaque items and before the sorted transparents, lower ranks first (<c>CGfxObjStd</c> +0xe4;
/// lobby-rendering.md §2.3, §3.5). Godot's material render priority orders the surfaces of one pass, and a higher one is
/// drawn later, so the ranked surfaces get the priorities below the unranked 0: the highest rank −1, the one below it −2, and
/// so on (at most 127 distinct ranks are told apart).
/// </summary>
public sealed class LobbyRanks
{
    readonly int[] ranks;

    /// <summary>
    /// The priorities for the ranks the given classes use.
    /// </summary>
    public LobbyRanks(IEnumerable<LobbyObjectClass> classes) =>
        ranks = classes.Select(c => c.Rank).Where(r => r >= 0).Distinct().Order().ToArray();

    /// <summary>
    /// The render priority of <paramref name="rank"/>: 0 for an unranked object (−1), else a negative one that grows with the
    /// rank.
    /// </summary>
    public int Priority(int rank)
    {
        if (rank < 0) return 0;
        int i = Array.BinarySearch(ranks, rank);
        return i < 0 ? 0 : -Math.Min(ranks.Length - i, 127);
    }
}
