using Sadk.Engine;

namespace Core.Game.Rendering.FogOfWar;

/// <summary>
/// The fog of war as the map's other layers hide by it (docs/remake/renderer.md §2.2, §4.5): the viewing player's
/// exploration and whether it is drawn. core.game's <see cref="FogOfWarLayer"/> serves it; a layer resolves it from
/// <see cref="WorldRenderer.Services"/> when it is shown, and draws everything when there is none.
/// </summary>
[ModApi]
public interface IFogOfWar
{
    /// <summary>
    /// Whether a viewing player's exploration is followed (none in the map view).
    /// </summary>
    bool HasViewer { get; }

    /// <summary>
    /// Whether the fog of war is drawn: a viewing player and the setting on.
    /// </summary>
    bool Active { get; }

    /// <summary>
    /// Whether the viewing player has explored a cell, whether the fog is drawn or not; true without a viewing player.
    /// </summary>
    bool IsExplored(int x, int y);

    /// <summary>
    /// Whether a cell is drawn as explored: always while the fog of war is not drawn.
    /// </summary>
    bool ShowsCell(int x, int y);

    /// <summary>
    /// Whether a cell's block is drawn as revealed: always while the fog of war is not drawn.
    /// </summary>
    bool ShowsBlockOf(int x, int y);
}
