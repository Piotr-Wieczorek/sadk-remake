using Godot;
using Core.Game.Rendering.Selection;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A plane as the original stores it (<c>ai::math::Plane</c>: <c>a, b, c, d</c> with <c>a·x + b·y + c·z + d = 0</c> on the plane);
/// unlike Godot's <c>Plane</c>, whose <c>D</c> is the other sign.
/// </summary>
public readonly record struct PickPlane(Vector3 Normal, float D);

/// <summary>
/// A building type's picking mesh (<c>ai::render::PickMesh</c>, built by <c>PickMesh::ctor</c> from a loaded <c>CMesh</c> with
/// no bone source): its vertex positions as loaded, in model space and without a pose, and its triangles in index order.
/// <c>BuildingDesc::LoadResources</c> S 006d4060 makes two per type: one of LOD part 0 (the <c>mesh</c> file's <c>House</c>
/// mesh, else its first; <c>BuildingDesc +0x60</c>) and one of the merged construction frame (<c>+0xac</c>, the KEX meshes
/// <c>"0" .. "N − 1"</c> in that order).
/// </summary>
public sealed class BuildingPickMesh
{
    /// <summary>
    /// The vertex positions in model space.
    /// </summary>
    public required Vector3[] Positions { get; init; }

    /// <summary>
    /// Three vertex indices per triangle.
    /// </summary>
    public required int[] Indices { get; init; }

    /// <summary>
    /// The number of triangles.
    /// </summary>
    public int TriangleCount => Indices.Length / 3;

    /// <summary>
    /// The whole mesh of a model: its positions and the indices of every primitive in order.
    /// </summary>
    public static BuildingPickMesh Of(Sadk.Formats.Gltf.SadkMesh m) => new()
    {
        Positions = m.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray(),
        Indices = m.Primitives.SelectMany(p => p.Indices.Select(i => (int)i)).ToArray(),
    };

    /// <summary>
    /// <c>PickMesh::IntersectRay</c> S 0076ff90 with no hit outputs: the ray taken into the mesh's space by the inverse of
    /// <paramref name="world"/> (<c>Ray::Transform</c> S 006ec4c0: the origin as a point, the direction by the 3 × 3 part, not
    /// normalised again), then the triangles from the first in index order, <paramref name="count"/> of them (all when it is
    /// below 1), until one is crossed (<see cref="WorldPicks.CrossesTriangle"/>, <c>Ray::IntersectTriangle</c> S 006ec8a0 with the
    /// flags 0). With a clip plane a triangle is skipped when <c>Plane::ClassifyTriangle</c> S 006eb5e0 puts it wholly behind
    /// the plane (no vertex in front of it); the plane is tested against the model-space vertices as they are.
    /// </summary>
    /// <param name="origin">the ray's origin in world space</param>
    /// <param name="dir">the ray's direction in world space</param>
    /// <param name="world">the building's world matrix</param>
    /// <param name="clip">the clip plane, or null</param>
    /// <param name="count">the number of triangles to test from the first; all when below 1</param>
    public bool IntersectRay(Vector3 origin, Vector3 dir, Transform3D world, PickPlane? clip, int count)
    {
        if (count < 1) count = TriangleCount;
        count = Math.Min(count, TriangleCount);
        var inv = world.AffineInverse();
        var o = inv * origin;
        var d = inv.Basis * dir;
        for (int t = 0; t < count; t++)
        {
            var v0 = Positions[Indices[3 * t]];
            var v1 = Positions[Indices[3 * t + 1]];
            var v2 = Positions[Indices[3 * t + 2]];
            if (clip is { } plane && Behind(plane, v0, v1, v2)) continue;
            if (WorldPicks.CrossesTriangle(o, d, v0, v1, v2)) return true;
        }
        return false;
    }

    /// <summary>
    /// The nearest crossing of the half ray from <paramref name="origin"/> along <paramref name="dir"/> with the triangles that
    /// <see cref="IntersectRay"/> tests (the remake's own, for a mod's body against a building's walls: the original only asks
    /// whether a line crosses), as the ray's parameter in world units of <paramref name="dir"/>; null when none crosses within
    /// <paramref name="max"/>.
    /// </summary>
    public float? NearestHit(Vector3 origin, Vector3 dir, Transform3D world, PickPlane? clip, int count, float max)
    {
        float? best = null;
        foreach (float hit in Hits(origin, dir, world, clip, count))
            if (hit <= max && (best is null || hit < best)) best = hit;
        return best;
    }

    /// <summary>
    /// Whether the mesh encloses a point (the remake's own): the half rays from it up and in eight level directions all meet
    /// the triangles <see cref="IntersectRay"/> tests within <paramref name="reach"/>. A hollow room of a model encloses its
    /// inside; a point beside a wall or under a beam has a way out. A model need not be closed for it, which a count of
    /// crossings would need (beams and scaffolds are open).
    /// </summary>
    public bool Encloses(Vector3 point, Transform3D world, PickPlane? clip, int count, float reach)
    {
        if (NearestHit(point, Vector3.Up, world, clip, count, reach) is null) return false;
        foreach (var dir in Around)
            if (NearestHit(point, dir, world, clip, count, reach) is null) return false;
        return true;
    }

    static readonly Vector3[] Around = Enumerable.Range(0, 8)
        .Select(i => new Vector3(MathF.Cos((i + 0.5f) * MathF.PI / 4), 0, MathF.Sin((i + 0.5f) * MathF.PI / 4))).ToArray();

    // the ray's parameters at the triangles it crosses ahead of its origin (Möller–Trumbore; the parameter is the same in the
    // mesh's space, which an affine map keeps)
    IEnumerable<float> Hits(Vector3 origin, Vector3 dir, Transform3D world, PickPlane? clip, int count)
    {
        if (count < 1) count = TriangleCount;
        count = Math.Min(count, TriangleCount);
        var inv = world.AffineInverse();
        var o = inv * origin;
        var d = inv.Basis * dir;
        for (int t = 0; t < count; t++)
        {
            var v0 = Positions[Indices[3 * t]];
            var v1 = Positions[Indices[3 * t + 1]];
            var v2 = Positions[Indices[3 * t + 2]];
            if (clip is { } plane && Behind(plane, v0, v1, v2)) continue;
            var e1 = v1 - v0;
            var e2 = v2 - v0;
            var p = d.Cross(e2);
            float det = e1.Dot(p);
            if (MathF.Abs(det) < 1e-8f) continue;
            float inverse = 1f / det;
            var s = o - v0;
            float u = s.Dot(p) * inverse;
            if (u < 0f || u > 1f) continue;
            var q = s.Cross(e1);
            float v = d.Dot(q) * inverse;
            if (v < 0f || u + v > 1f) continue;
            float hit = e2.Dot(q) * inverse;
            if (hit >= 0f) yield return hit;
        }
    }

    /// <summary>
    /// <c>Plane::ClassifyTriangle</c> S 006eb5e0 returning 2: no vertex lies in front of the plane
    /// (<c>a·x + b·y + c·z + d &gt; 0</c>), so a triangle on the plane counts as behind it.
    /// </summary>
    public static bool Behind(PickPlane plane, Vector3 v0, Vector3 v1, Vector3 v2) =>
        !(Side(plane, v0) > 0f) && !(Side(plane, v1) > 0f) && !(Side(plane, v2) > 0f);

    // the plane's value at a point in the original's operand order (z·c + x·a + y·b + d)
    static float Side(PickPlane p, Vector3 v) => v.Z * p.Normal.Z + v.X * p.Normal.X + v.Y * p.Normal.Y + p.D;

    /// <summary>
    /// The plane of the rising building's cut as the pick takes it (<c>Building::GetConstructionClipPlaneStatic</c> S 006aad50,
    /// a building under construction and not upgrading): through <c>(worldPos.x, planeY, worldPos.z)</c> with the normal
    /// <c>(0, −1, 0)</c> (<c>−g_DefaultMeshNormal</c>), <c>planeY = (modelHeight − 0.1) · constrProgress / 0.9 + worldPos.y</c>
    /// (<see cref="BuildingRules.CutHeight"/>) with the latest progress, not the one glided between ticks;
    /// <c>Plane::FromPointNormal</c> stores <c>d = −n·p</c>. The original hands this world-space plane to the model-space test
    /// (<see cref="IntersectRay"/>), so the pick keeps every triangle that reaches below <c>planeY</c> in model space: the
    /// building's own ground height (<c>worldPos.y</c>) more than the drawn cut.
    /// </summary>
    /// <param name="worldY">the building's world position's height (<c>Building +0x20 .. +0x28</c>, <c>worldPos.y</c>)</param>
    /// <param name="modelHeight">the type's <c>maxY − minY</c> (<c>BuildingDesc +0x74 − +0x68</c>)</param>
    /// <param name="progress">the building's <c>constrProgress</c> (<c>+0xcc</c>), the last value written</param>
    public static PickPlane ConstructionPlane(float worldY, float modelHeight, float progress)
    {
        float planeY = BuildingRules.CutHeight(modelHeight, progress) + worldY;
        // normal (0, −1, 0), d = −(n · p) = planeY
        return new PickPlane(new Vector3(0, -1, 0), planeY);
    }
}
