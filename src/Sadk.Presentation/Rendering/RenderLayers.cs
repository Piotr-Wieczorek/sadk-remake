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
    /// The buildings' houses and frames (the original's map layer 0x8; their military flags stay <see cref="Objects"/>, its layer
    /// 0x200, and their ground decals, its layer 0x100, are drawn with the ground on <see cref="Terrain"/>): the mirror draws them from its detail level 2 on.
    /// </summary>
    public const uint Buildings = 1u << 8;

    /// <summary>
    /// The characters (the original's scene pass 0x008): the mirror draws them from its detail level 3 on.
    /// </summary>
    public const uint Characters = 1u << 9;

    /// <summary>
    /// What the minimap's overview picture draws (the original's <c>CMapRenderer::RenderWaterPass</c> S 00688f70, called by
    /// <c>Scene::RenderOverviewTexture</c> S 00680d90): the terrain, the map objects its detail level 0 lets through, the
    /// water. A layer joins the overview by adding this bit to its instances; the overview camera sees nothing else.
    /// </summary>
    public const uint Overview = 1u << 10;

    /// <summary>
    /// The terrain's levels finer than the fine grid (the refined details near the eye): the main view draws them, the mirror
    /// draws <see cref="MirrorTerrain"/> in their place.
    /// </summary>
    public const uint TerrainFiner = 1u << 16;
    /// <summary>
    /// The terrain only the mirror draws: the blocks the main view draws finer than the fine grid, at the fine grid's level
    /// (renderer.md §8.3).
    /// </summary>
    public const uint MirrorTerrain = 1u << 17;
    /// <summary>
    /// A marker only the overview camera has in its cull mask: shaders tell the overview pass by it
    /// (<c>sadk_is_overview_pass</c> in <c>shaders/sadk/overview.gdshaderinc</c>): no fog, no fog of war, no mirror.
    /// </summary>
    public const uint OverviewMarker = 1u << 18;

    /// <summary>
    /// A marker only the mirror camera has in its cull mask: shaders tell the mirror pass by it
    /// (<c>sadk_is_mirror_pass</c> in <c>shaders/sadk/mirror.gdshaderinc</c>, renderer.md §8.3).
    /// </summary>
    public const uint MirrorMarker = 1u << 19;

    /// <summary>
    /// What the main camera draws.
    /// </summary>
    public const uint MainView = 0xFFFFF & ~(MirrorSun | MirrorTerrain | MirrorMarker | OverviewMarker);

    /// <summary>
    /// The layers a comma-separated list names (terrain, objects, water, border, particles, overlays, buildings, characters;
    /// case ignored), for measuring what a kind of content costs by leaving it out of the views; an unknown name is an error.
    /// </summary>
    public static uint Parse(string names)
    {
        uint mask = 0;
        foreach (var name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            mask |= name.ToLowerInvariant() switch
            {
                "terrain" => Terrain | TerrainFiner | MirrorTerrain,
                "objects" => Objects,
                "water" => Water,
                "border" => Border,
                "particles" => Particles,
                "overlays" => Overlays,
                "buildings" => Buildings,
                "characters" => Characters,
                _ => throw new ArgumentException($"no render layer is named {name}", nameof(names)),
            };
        return mask;
    }
}
