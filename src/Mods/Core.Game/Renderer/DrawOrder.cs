namespace Core.Game.Rendering;

/// <summary>
/// The render priorities that keep the original's last passes last (sadk-resurrected docs/sim/rendering.md §3.1). Godot
/// sorts its transparent objects by priority first, then back to front; the original draws, after the whole map
/// (<c>Scene::RenderPasses</c> S 0067eb20: terrain, its blend layers, streets, buildings, map objects, water), the build
/// overlay and then the particles (<c>Scene::RenderPostFxAndOverlay</c> S 00680a00: <c>RenderBuildPlacementOverlay</c>
/// S 00688c40, then <c>RenderPasses(0x100)</c>). A map pass keeps its priority below <see cref="BuildOverlay"/>.
/// </summary>
public static class DrawOrder
{
    /// <summary>
    /// The highest priority a map pass may take (the terrain's blend layers clamp their rank to it).
    /// </summary>
    public const int MapMax = BuildOverlay - 1;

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
