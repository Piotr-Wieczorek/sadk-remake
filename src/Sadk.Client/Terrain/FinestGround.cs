namespace Core.Game.Rendering.Terrain;

/// <summary>
/// The ground the refined terrain keeps at its finest level's shape at every distance (docs/remake/renderer.md §10.3): where
/// something is laid on the finest level and must not move with the camera. The building plots and the harbour plots claim
/// their decal's x, z box here (<c>DecalMeshes.Claim</c>): a house stands at its levelled height and its plot lies on the
/// finest level, and the coarser levels the terrain blends to away from the eye do not keep that ground. The terrain layer
/// keeps the blocks under every claim (<see cref="TerrainLodScales.Keep"/>); the faithful look keeps the original's levels and
/// ignores the claims. An open registry: any owner may claim ground, by its own key. Main thread only.
/// </summary>
public sealed class FinestGround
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
