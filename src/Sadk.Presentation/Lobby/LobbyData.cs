using System.Globalization;
using Sadk.Engine.Mods;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The main menu camera's fly-by presets by index as data (<c>engine.lobbyCameraPresets</c>): the registry's entries in the
/// current scope (an index of a mod's own, which its main menu panel declares as its <c>preset</c>, or one of the exe's
/// replaced), then the exe's three (<see cref="Base"/>, <c>CLobbyCamera</c> mode 5 S 004ff420); an index neither has is
/// preset 0, as the exe's camera takes an index past its three.
/// <code><![CDATA[
/// ctx.Register(LobbyCameraPresets.Registry, "3", new LobbyCameraPreset(new Vector3(-30f, 3f, -20f), -0.05f, -6.2f));
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class LobbyCameraPresets
{
    /// <summary>
    /// The presets by their index as text (<c>"3"</c>).
    /// </summary>
    public static readonly RegistryKey<LobbyCameraPreset> Registry = new("engine.lobbyCameraPresets");

    /// <summary>
    /// The exe's presets 0 to 2 (<see cref="LobbyCameraMath.Presets"/>).
    /// </summary>
    public static IReadOnlyList<LobbyCameraPreset> Base => LobbyCameraMath.Presets;

    /// <summary>
    /// Whether the registry or the exe has a preset of the index.
    /// </summary>
    public static bool Has(int index) => index >= 0 && (index < Base.Count || Own(index) is not null);

    /// <summary>
    /// The preset of the index: the registry's, else the exe's, else preset 0. Asked when a panel is shown, not per frame.
    /// </summary>
    public static LobbyCameraPreset Of(int index) =>
        Own(index) ?? (index >= 0 && index < Base.Count ? Base[index] : Base[0]);

    static LobbyCameraPreset? Own(int index)
    {
        var registry = Registry.Current;
        return registry.Entries.Count > 0 && registry.TryGet(index.ToString(CultureInfo.InvariantCulture), out var p) ? p : null;
    }
}

/// <summary>
/// The render categories of <c>lod_class</c> values of <c>lobbyobj.xml</c> as data (<c>engine.lobbyLodClasses</c>): the
/// registry's entries in the current scope (a mod's class of its own, which then follows the details option as the category it
/// names does), then the exe's six (<see cref="Base"/>, S 0051d410); any other value is <see cref="LobbyRenderCategory.Default"/>.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class LobbyLodClasses
{
    /// <summary>
    /// The categories by <c>lod_class</c>.
    /// </summary>
    public static readonly RegistryKey<LobbyRenderCategory> Registry = new("engine.lobbyLodClasses");

    /// <summary>
    /// The exe's: <c>building_major</c> 8, <c>building_minor</c> 0x10, <c>vegetation_major</c> 0x20, <c>vegetation_minor</c>
    /// 0x40, <c>terrain</c> 2, <c>character</c> 4. [known] S 0051d410
    /// </summary>
    public static IReadOnlyDictionary<string, LobbyRenderCategory> Base { get; } = new Dictionary<string, LobbyRenderCategory>(StringComparer.Ordinal)
    {
        ["building_major"] = LobbyRenderCategory.BuildingMajor,
        ["building_minor"] = LobbyRenderCategory.BuildingMinor,
        ["vegetation_major"] = LobbyRenderCategory.VegetationMajor,
        ["vegetation_minor"] = LobbyRenderCategory.VegetationMinor,
        ["terrain"] = LobbyRenderCategory.Terrain,
        ["character"] = LobbyRenderCategory.Character,
    };

    /// <summary>
    /// The category of a <c>lod_class</c>: the registry's, else the exe's; null for none (absent or unknown).
    /// </summary>
    public static LobbyRenderCategory? Find(string? lodClass)
    {
        if (string.IsNullOrEmpty(lodClass)) return null;
        var registry = Registry.Current;
        if (registry.Entries.Count > 0 && registry.TryGet(lodClass, out var own)) return own;
        return Base.TryGetValue(lodClass, out var original) ? original : null;
    }
}

/// <summary>
/// How the world view draws a <c>gfx_class</c> of <c>lobbyobj.xml</c>.
/// </summary>
/// <param name="StaticMesh">its objects are a mesh of a model file (the phase the remake builds)</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record LobbyGfxClass(bool StaticMesh);

/// <summary>
/// The <c>gfx_class</c> values of <c>lobbyobj.xml</c> as data (<c>engine.lobbyGfxClasses</c>): the registry's entries in the
/// current scope, then the exe's static meshes (<see cref="Base"/>: <c>std</c> and <c>skydome</c>, S 00502a90); any other class
/// (<c>avatar</c>, the minigame boards) is not drawn.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class LobbyGfxClasses
{
    /// <summary>
    /// The classes by <c>gfx_class</c>.
    /// </summary>
    public static readonly RegistryKey<LobbyGfxClass> Registry = new("engine.lobbyGfxClasses");

    /// <summary>
    /// The exe's static meshes: <c>std</c> (scenery, buildings) and <c>skydome</c> (the sky's dome and cloud planes). [known]
    /// S 00502a90
    /// </summary>
    public static IReadOnlyDictionary<string, LobbyGfxClass> Base { get; } = new Dictionary<string, LobbyGfxClass>(StringComparer.Ordinal)
    {
        ["std"] = new(StaticMesh: true),
        ["skydome"] = new(StaticMesh: true),
    };

    /// <summary>
    /// The class of a <c>gfx_class</c>: the registry's, else the exe's; null for one neither knows.
    /// </summary>
    public static LobbyGfxClass? Find(string? gfxClass)
    {
        if (string.IsNullOrEmpty(gfxClass)) return null;
        var registry = Registry.Current;
        if (registry.Entries.Count > 0 && registry.TryGet(gfxClass, out var own)) return own;
        return Base.TryGetValue(gfxClass, out var original) ? original : null;
    }
}
