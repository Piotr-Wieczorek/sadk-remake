namespace Sadk.Presentation.Rendering;

/// <summary>
/// Render layers (<c>VisualInstance3D.Layers</c>, <c>Camera3D.CullMask</c>) of the world renderers: which view draws what.
/// A light's layers decide which cameras it lights.
/// </summary>
public static class RenderLayers
{
    /// <summary>
    /// The ground (a map's terrain, the lobby's terrain mesh).
    /// </summary>
    public const uint Terrain = 1u << 0;

    /// <summary>
    /// Objects on the ground (map objects, buildings, characters).
    /// </summary>
    public const uint Objects = 1u << 1;

    public const uint Water = 1u << 2;

    /// <summary>
    /// What lies beyond the world's edge (a map's border skirt); the mirror leaves it out.
    /// </summary>
    public const uint Border = 1u << 3;

    public const uint Particles = 1u << 4;
    public const uint Overlays = 1u << 5;

    /// <summary>
    /// The sun with its shadow map (the main view).
    /// </summary>
    public const uint Sun = 1u << 6;

    /// <summary>
    /// The sun's shadowless copy that lights the mirror view.
    /// </summary>
    public const uint MirrorSun = 1u << 7;

    /// <summary>
    /// A marker only the mirror camera has in its cull mask: shaders tell the mirror pass by it
    /// (<c>sadk_is_mirror_pass</c> in <c>shaders/sadk/mirror.gdshaderinc</c>, renderer.md §8.3).
    /// </summary>
    public const uint MirrorMarker = 1u << 19;

    /// <summary>
    /// What the main camera draws.
    /// </summary>
    public const uint MainView = 0xFFFFF & ~(MirrorSun | MirrorMarker);
}
