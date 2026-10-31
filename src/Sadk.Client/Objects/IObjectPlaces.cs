using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// Where the map objects are drawn (docs/remake/renderer.md §2.2, §8): what the interface reads of them (the selection
/// picture's box, a buoy's pick box, the minimap's overview) and what a mod's camera sets (the near fade). core.game's
/// <see cref="ObjectLayer"/> serves it; the interface resolves it from <see cref="WorldRenderer.Services"/> when it reads.
/// </summary>
[ModApi]
public interface IObjectPlaces
{
    /// <summary>
    /// The render record of a map object (its element, kind, transform and visual), or null when there is none.
    /// </summary>
    MapObjectRecord? Get(ObjectId id);

    /// <summary>
    /// The map's objects as drawn.
    /// </summary>
    IEnumerable<MapObjectRecord> Records { get; }

    /// <summary>
    /// A map object's box in world space (its mesh's box turned by its transform), or null when there is no such object or it
    /// has no visual.
    /// </summary>
    Aabb? WorldBounds(ObjectId id);

    /// <summary>
    /// The distance from the camera within which the map objects fade out (0: drawn whole, the original's look); the setter
    /// puts 0 back when it is done.
    /// </summary>
    float NearFade { get; set; }

    /// <summary>
    /// Puts every object into its batches, whether the main camera sees it or not, until <see cref="ReleaseAll"/>: for a view
    /// that draws the whole map once (the minimap's overview). Holds nest.
    /// </summary>
    void HoldAll();

    /// <summary>
    /// Ends a <see cref="HoldAll"/>.
    /// </summary>
    void ReleaseAll();
}
