using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The info map's construction icons over the map (docs/remake/renderer.md §2.2, §17): what the build placement feeds them,
/// the cells' flags, the fade, the cursor's cell and the map's changes. core.game's <see cref="BuildOverlayLayer"/> serves it;
/// the build placement resolves it from <see cref="WorldRenderer.Services"/>, so a mod's layer that serves it is fed the same.
/// </summary>
[ModApi]
public interface IBuildOverlay
{
    /// <summary>
    /// The construction flags of a cell for the player whose overlay this is (the local player), or null: no icons.
    /// </summary>
    Func<MapPos, uint>? Flags { get; set; }

    /// <summary>
    /// The looks of the match's placement classes, which pick a cell's icon (<see cref="ConstructionIcons.IconIndex(uint, PlotLookSet)"/>);
    /// null: the base game's classes alone. An overlay that ignores it (the default) draws the base game's icons.
    /// </summary>
    [ModApi(Since = "0.4")]
    PlotLookSet? Looks { get => null; set { } }

    /// <summary>
    /// The overlay colour's alpha (faded by the info-map toggle); 0 draws nothing.
    /// </summary>
    float Alpha { get; set; }

    /// <summary>
    /// The cell drawn without an icon (the cursor's cell), or <see cref="MapPos.None"/>.
    /// </summary>
    MapPos Excluded { get; set; }

    /// <summary>
    /// A tick record's map change, which marks the icons under it for the player <paramref name="player"/>.
    /// </summary>
    void Note(MapChanged e, int player);
}
