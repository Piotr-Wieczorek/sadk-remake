using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// A plane <c>a·x + b·y + c·z + d</c> with a unit normal (<c>Plane::FromPoints</c> S 006eb9c0). Every step is a float, as the
/// original's x87 at 24-bit precision computes it (<see cref="TerrainGrid"/>).
/// </summary>
public readonly record struct DecalPlane(Vector3 Normal, float D)
{
    /// <summary>
    /// <c>Plane::FromPoints</c> S 006eb9c0 [known, disassembly]: <c>a = p1 − p0</c>, <c>b = p2 − p0</c>, the normal
    /// <c>(a.y·b.z − a.z·b.y, a.z·b.x − a.x·b.z, a.x·b.y − a.y·b.x)</c> normalised by <c>Math_Vec3_Normalize</c> S 004d8bb0
    /// (times <c>1 / √((x² + y²) + z²)</c>, no zero test), <c>d = −((p0.y·n.y + p0.x·n.x) + p0.z·n.z)</c>.
    /// </summary>
    public static DecalPlane FromPoints(Vector3 p0, Vector3 p1, Vector3 p2)
    {
        float ax = p1.X - p0.X, ay = p1.Y - p0.Y, az = p1.Z - p0.Z;
        float bx = p2.X - p0.X, by = p2.Y - p0.Y, bz = p2.Z - p0.Z;
        var n = TerrainGrid.Normalize(ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);
        return new DecalPlane(n, -((p0.Y * n.Y + p0.X * n.X) + p0.Z * n.Z));
    }

    /// <summary>
    /// <c>Plane::DotCoord</c> S 006eb4d0 [known, disassembly]: <c>((p.y·n.y + p.x·n.x) + p.z·n.z)</c>, stored as a float, then
    /// <c>+ d</c>.
    /// </summary>
    public float Distance(Vector3 p) => ((p.Y * Normal.Y + p.X * Normal.X) + p.Z * Normal.Z) + D;
}
