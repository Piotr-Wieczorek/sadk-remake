using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// The water streets' buoy as the streets draw it (docs/remake/renderer.md §2.2, world-objects-rendering.md §3.7): what the
/// street placement's preview draws a water street with (<c>StreetSet::CreateStreetOrWaterStreet</c>, the preview's buoys in the
/// passes <c>RenderBuoys</c> and <c>RenderBuoysUnderConstruction</c>). core.game's <see cref="StreetLayer"/> serves it; the
/// interface resolves it from <see cref="Sadk.Presentation.Rendering.WorldRenderer.Services"/> when it reads.
/// </summary>
[ModApi]
public interface IStreetBuoys
{
    /// <summary>
    /// The buoy's mesh, null while none could be loaded (water streets are not drawn then).
    /// </summary>
    Mesh? BuoyMesh { get; }

    /// <summary>
    /// The buoy pass's material (its <c>color_modifier</c> white), null while the buoy could not be loaded.
    /// </summary>
    ShaderMaterial? BuoyMaterial { get; }
}
