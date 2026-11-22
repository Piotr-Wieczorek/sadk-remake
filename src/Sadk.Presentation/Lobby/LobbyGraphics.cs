using Sadk.Engine;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The lobby world's graphics options, taken from the game's own settings (<see cref="RenderSettings"/>). The original keeps a
/// second set for its lobby (<c>UserProfile +0x98</c> shadows 0..3, <c>+0x9c</c> mirror, <c>+0xa0</c> texture quality, <c>+0xa4</c>
/// object details 0..2, <c>+0xa8</c> shader detail; all lowest in a fresh profile, S 00579c00; lobby-rendering.md §3.1, §3.3).
/// The remake draws the lobby with the same engine as the match, so one set of settings serves both (the maintainer,
/// 2026-11-21), and the lobby's defaults are the game's.
/// </summary>
[ModApi]
public static class LobbyGraphics
{
    /// <summary>
    /// The lobby's object details 0..2 (<see cref="LobbyObjectRules.CategoriesAtDetails"/>) from the game's: the value the
    /// options' "object details" shows (1 while the buildings draw part 0 everywhere, <see cref="BuildingLodMode.Part0"/>, else
    /// <see cref="RenderSettings.ObjectDetails"/>) on the lobby's three steps, rounded to the nearest.
    /// </summary>
    public static int ObjectDetails(RenderSettings s) => ObjectDetails(s.BuildingLod == BuildingLodMode.Part0 ? 1f : s.ObjectDetails);

    /// <summary>
    /// The lobby's object details 0..2 for the game's object details <paramref name="fraction"/> (0..1, clamped).
    /// </summary>
    public static int ObjectDetails(float fraction) => (int)MathF.Round(Math.Clamp(fraction, 0f, 1f) * 2f, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The lobby draws shadows (its shadow option above 0): the game's <see cref="RenderSettings.Shadows"/>.
    /// </summary>
    public static bool Shadows(RenderSettings s) => s.Shadows;

    /// <summary>
    /// The water mirrors the world (the lobby's mirror option): unless the game's reflections are off
    /// (<see cref="RenderSettings.Reflections"/>).
    /// </summary>
    public static bool Mirror(RenderSettings s) => s.Reflections != ReflectionMode.Off;

    /// <summary>
    /// The high shader detail (the per-pixel variants of the lobby's techniques): the game's per-pixel light
    /// (<see cref="RenderSettings.PixelLight"/>).
    /// </summary>
    public static bool HighShaderDetail(RenderSettings s) => s.PixelLight;

    /// <summary>
    /// The zone's distance fog is drawn: unless the game's fog is off (<see cref="RenderSettings.Fog"/>; the lobby's camera
    /// does not zoom, so <see cref="FogMode.Dynamic"/> and <see cref="FogMode.Fixed"/> are the same there). The original has
    /// no such option; its lobby always fogs.
    /// </summary>
    public static bool Fog(RenderSettings s) => s.Fog != FogMode.Off;
}
