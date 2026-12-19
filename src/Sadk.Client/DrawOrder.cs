namespace Core.Game.Rendering;

/// <summary>
/// The render priorities that keep the original's last passes last (sadk-resurrected docs/sim/rendering.md §3.1). Godot
/// sorts its transparent objects by priority first, then back to front; the original draws, after the whole map
/// (<c>Scene::RenderPasses</c> S 0067eb20: terrain, its blend layers, streets, buildings, map objects, water), the build
/// overlay and then the particles (<c>Scene::RenderPostFxAndOverlay</c> S 00680a00: <c>RenderBuildPlacementOverlay</c>
/// S 00688c40 while the tint's alpha is above 0, then <c>RenderPasses(0x100)</c>, <c>ParticleManager::RenderAll</c> with the fog
/// off) [known: S 00680a00, S 0067eb20, S 00688c40; renderer.md §8.2 is to put the overlay before the particles]. A map
/// pass keeps its priority below <see cref="BuildOverlay"/>. Inside the map: the terrain's solid patches, its blend layers,
/// the streets, the buildings' ground decals, then everything at Godot's default 0 (the map objects).
/// </summary>
public static class DrawOrder
{
    /// <summary>
    /// The highest priority a map pass may take.
    /// </summary>
    public const int MapMax = BuildOverlay - 1;

    /// <summary>
    /// The terrain's solid patches: Godot's lowest priority, which matters only for a solid pass that reads the screen and
    /// so is drawn in Godot's transparent pass.
    /// </summary>
    public const int TerrainSolid = (int)Godot.Material.RenderPriorityMin;

    /// <summary>
    /// The first street pass (<see cref="Streets.StreetLayer.PassPriority"/>, which takes six priorities from here). The
    /// streets and crossings write no depth, so a terrain blend layer drawn after them would paint over them: every blend
    /// layer stays below this.
    /// </summary>
    public const int Streets = -7;

    /// <summary>
    /// The buildings' ground decals (<see cref="Buildings.HouseDecalSet{TKey}"/>; <c>HouseDecalRenderer::Render</c>, drawn
    /// after the streets and before the buildings, <c>CMapRenderer::Render</c> S 006898f0): after the six street passes, so
    /// a plot is blended over a street as the original's.
    /// </summary>
    public const int Plots = -1;

    /// <summary>
    /// The priorities the terrain's blend layers share (<see cref="BlendLayer"/>): after the solid patches, before the
    /// streets.
    /// </summary>
    public const int BlendLayersFirst = TerrainSolid + 1, BlendLayersLast = Streets - 1;

    /// <summary>
    /// The priority of the terrain blend layer of rank <paramref name="rank"/> among the <paramref name="count"/> a map
    /// draws (<c>RenderTransitionLayers</c> S 006bbeb0 draws them in record order, after the solid patches and before the
    /// streets, <c>Scene::RenderPasses</c> S 0067eb20): one priority each from <see cref="BlendLayersFirst"/>, which holds
    /// the original's order for up to 120 layers (the base game has 114 pattern properties; C01 uses 70 patterns).
    /// [the remake's own] More layers than that (patterns a mod adds) share the priorities in rank order, and layers sharing
    /// one sort by their distance; none passes <see cref="BlendLayersLast"/>.
    /// </summary>
    public static int BlendLayer(int rank, int count)
    {
        const int slots = BlendLayersLast - BlendLayersFirst + 1;
        return BlendLayersFirst + (count <= slots ? rank : (int)((long)rank * slots / count));
    }

    /// <summary>
    /// The build overlay's construction-place icons (<see cref="BuildMode.BuildOverlayLayer"/>): after every map pass,
    /// before the particles.
    /// </summary>
    public const int BuildOverlay = 126;

    /// <summary>
    /// The particles: the original's last 3D pass (pass 0x100).
    /// </summary>
    public const int Particles = 127;
}
