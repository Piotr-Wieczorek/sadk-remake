using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The world renderers' quick switches (reflections, fog, sky, shadows, per-pixel light, blended foliage) for any view
/// that draws a world (core.game's map view, later the lobby): a <see cref="SettingsForm"/> over a few settings of
/// <see cref="RenderSettings"/>, normally <see cref="RenderSettings.Current"/>, so they change the run's settings, apply at
/// once, are saved, and show what the options screen (<c>engine.options</c>) changes. Its texts are keys of the engine's
/// tables (<c>game/language/&lt;lang&gt;/engine.txt</c> in the engine layer).
/// </summary>
public sealed partial class RenderSettingsPanel : SettingsForm
{
    /// <summary>
    /// The switches shown, in order.
    /// </summary>
    public static IReadOnlyList<string> Shown { get; } = new[]
    {
        nameof(RenderSettings.Reflections), nameof(RenderSettings.Fog), nameof(RenderSettings.FogCurve), nameof(RenderSettings.TerrainDetail), nameof(RenderSettings.TerrainLod), nameof(RenderSettings.TerrainOcclusion), nameof(RenderSettings.Sky),
        nameof(RenderSettings.Shadows), nameof(RenderSettings.PixelLight), nameof(RenderSettings.BlendedFoliage),
    };

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public RenderSettingsPanel() { }

    public RenderSettingsPanel(RenderSettings settings) : base(settings, only: Shown, headings: false)
    {
        Name = "RenderSettings";
    }
}
