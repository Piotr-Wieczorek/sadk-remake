namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The ground the refined terrain keeps (docs/remake/renderer.md §10.3): where a house stands on levelled height samples, which
/// must not move with the camera. The building plots and the harbour plots claim their decal's x, z box here
/// (<c>DecalMeshes.Claim</c>); the terrain layer keeps the blocks under every claim (<see cref="TerrainLodScales.Keep"/>): never
/// coarser than the fine grid, the finest level that keeps every sample, whose vertices there do not blend. The plot's decal
/// is projected onto the level drawn there (<see cref="Buildings.HouseDecalSet{TKey}"/>). The faithful look keeps the original's levels and ignores the
/// claims. An open registry: any owner may claim ground, by its own key. Main thread only.
/// </summary>
public sealed class KeptGround
{
    /// <summary>
    /// A claimed box in Godot's x and z.
    /// </summary>
    public readonly record struct Area(float MinX, float MinZ, float MaxX, float MaxZ);

    readonly Dictionary<object, Area> areas = new();

    /// <summary>
    /// A claim changed: the box it held before (null: a new claim) and the one it holds now (null: released).
    /// </summary>
    public event Action<Area?, Area?>? Changed;

    /// <summary>
    /// Every claimed box.
    /// </summary>
    public IEnumerable<Area> Areas => areas.Values;

    /// <summary>
    /// How many owners claim ground.
    /// </summary>
    public int Count => areas.Count;

    /// <summary>
    /// An owner claims a box (replacing its earlier one).
    /// </summary>
    public void Claim(object owner, Area area)
    {
        bool had = areas.TryGetValue(owner, out var old);
        if (had && old == area) return;
        areas[owner] = area;
        Changed?.Invoke(had ? old : null, area);
    }

    /// <summary>
    /// An owner lets its box go.
    /// </summary>
    public void Release(object owner)
    {
        if (areas.Remove(owner, out var old)) Changed?.Invoke(old, null);
    }
}
