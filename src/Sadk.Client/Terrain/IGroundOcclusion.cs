using Sadk.Engine;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// Which reporter an occluder belongs to and its id there (a map object's entity and sub id, a building's entity).
/// </summary>
[ModApi]
public readonly record struct OccluderKey(string Source, long Id, int Sub = 0);

/// <summary>
/// The ground's baked ambient occlusion as the layers standing on the ground report to it (docs/remake/renderer.md §2.2,
/// §25 item 1): every object that shades the ground under it hands in its occluder. core.game's
/// <see cref="GroundOcclusionLayer"/> serves it; without one, nothing is reported.
/// </summary>
[ModApi]
public interface IGroundOcclusion
{
    /// <summary>
    /// An object occludes the ground (or occludes it otherwise: it moved, grew or changed); null takes its occluder away.
    /// </summary>
    void SetOccluder(OccluderKey key, Occluder? occluder);

    /// <summary>
    /// An object's occluder goes.
    /// </summary>
    void RemoveOccluder(OccluderKey key);

    /// <summary>
    /// Every occluder of a reporter goes (the reporter's layer is cleared).
    /// </summary>
    void RemoveOccluders(string source);
}
