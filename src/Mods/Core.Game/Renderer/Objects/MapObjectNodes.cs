using Godot;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// The proxy node of one region's map objects (docs/remake/renderer.md §4.6): it draws nothing — the objects are in
/// the region's batches — and shows in the remote inspector what the region holds. A single object's node is made on
/// demand under it (<see cref="MapObjectLayer.Inspect"/>) and freed again.
/// </summary>
public sealed partial class MapObjectRegion : Node3D
{
    /// <summary>
    /// The region's index (columns and rows of <see cref="RenderSettings.RegionBlocks"/> terrain blocks).
    /// </summary>
    [Export] public Vector2I Region { get; set; }

    /// <summary>
    /// The map objects drawn in the region.
    /// </summary>
    [Export] public int Objects { get; set; }

    /// <summary>
    /// The region's batches (one per visual and render state).
    /// </summary>
    [Export] public int Batches { get; set; }

    /// <summary>
    /// The objects per landscape element, as "element: count" lines.
    /// </summary>
    [Export] public string[] Elements { get; set; } = Array.Empty<string>();
}

/// <summary>
/// The node of one map object, made when it is inspected or selected and freed when it no longer is
/// (renderer.md §4.6): at the object's transform, with its identity, element and render kind. It draws nothing and
/// keeps no state of its own.
/// </summary>
public sealed partial class MapObjectNode : Node3D
{
    /// <summary>
    /// The simulation entity (until the simulation runs: the map's id for the object, see <see cref="ObjectId"/>).
    /// </summary>
    [Export] public long Entity { get; set; }

    /// <summary>
    /// The part of the entity (a sea route's second buoy is 1).
    /// </summary>
    [Export] public int Sub { get; set; }

    /// <summary>
    /// The landscape element (<c>map_objects.xml</c>).
    /// </summary>
    [Export] public string Element { get; set; } = "";

    /// <summary>
    /// The render kind (<c>mapobject.tree</c>, ...).
    /// </summary>
    [Export] public string Kind { get; set; } = "";

    /// <summary>
    /// The map list and index the object comes from, while the map provides the objects.
    /// </summary>
    [Export] public string Source { get; set; } = "";
}
