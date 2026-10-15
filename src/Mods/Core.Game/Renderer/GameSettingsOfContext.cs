using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The original's presentation settings of a render context.
/// </summary>
public static class GameSettingsOfContext
{
    /// <summary>
    /// The original's presentation settings (<c>game/settings/*.xml</c> through the presentation documents, so a mod's patch
    /// of <c>terrain_static_data.xml</c> or <c>graphics.xml</c> counts), read once per context.
    /// </summary>
    public static GameSettings GameSettings(this RenderContext rc) =>
        rc.Shared(() => Sadk.Formats.Settings.GameSettings.Load(name => rc.Document($"game/settings/{name}")));
}
