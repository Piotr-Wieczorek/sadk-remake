using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// Where the buildings are drawn, for what the scene's effects put on them (docs/remake/renderer.md §2.2, §13, §16): a
/// sacrifice's movie on its building's bones, a projectile's start and target. core.game's <see cref="BuildingLayer"/>
/// serves it; a layer or the scene resolves it from <see cref="WorldRenderer.Services"/> once a map is shown.
/// </summary>
[ModApi]
public interface IBuildingPlaces
{
    /// <summary>
    /// A building's node (what its effects are put under), or null when there is no such building.
    /// </summary>
    Node3D? Node(long id);

    /// <summary>
    /// A building's box in world space, or null when there is no such building.
    /// </summary>
    Aabb? WorldBounds(long id);

    /// <summary>
    /// Where a bone of a building's model is now and how it is turned, in the building node's space (the node's own
    /// transform when the model has no such bone or no name is given); null when there is no such building.
    /// </summary>
    Transform3D? LinkTransform(long id, string? bone);
}
