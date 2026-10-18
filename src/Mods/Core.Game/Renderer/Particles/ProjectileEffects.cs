using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One <c>&lt;Projectile name mesh rotation flightPFX impactPFX impactSound&gt;</c> of <c>game/settings/projectiles.xml</c> (a
/// presentation document; the remake reads the effect names and the impact sound here, <c>ProjectileTable::LoadProjectilesXml</c>
/// S 006a4440): <c>impactSound</c> is a sound's <c>sn_setName</c> name, found with <c>FindSoundIdByName</c> (−1 without the
/// attribute).
/// </summary>
public sealed record ProjectileLook(string Name, string? FlightEffect, string? ImpactEffect, string? ImpactSound = null);

/// <summary>
/// The projectiles' looks by the simulation's projectile type (0 arrow, 1 catapult stone, 2 bolt, 3 sling stone):
/// <c>ProjectileTable::AddProjectile</c> S 006a3d90 takes type 0 from the table's record 1, type 1 from record 0, type 2 from
/// record 3 and type 3 from record 2; the records are the <c>&lt;Projectile&gt;</c> elements in file order [known:
/// <c>ProjectileTable::LoadProjectilesXml</c> S 006a4440 appends one record per <c>Projectile</c> child of the root, walking
/// <c>XmlDoc::GetFirstChild</c> S 006e7870 and the siblings; the <c>name</c> attribute only sets a type index AddProjectile does
/// not use. The shipped file lists CatapultStone, Arrow, SlingStone, Bolt, which the slot map pairs with the right types].
/// A missing <c>flightPFX</c> / <c>impactPFX</c> stays empty, which AddProjectile passes as no effect (null here). With fewer than
/// four records the original reads past its table; the remake gives no look.
/// </summary>
public sealed class ProjectileLooks
{
    /// <summary>
    /// The document the looks are read from.
    /// </summary>
    public const string File = "game/settings/projectiles.xml";

    // S 006a3d90: projectile type → record
    static readonly int[] RecordOfType = { 1, 0, 3, 2 };

    readonly List<ProjectileLook> records = new();

    public IReadOnlyList<ProjectileLook> Records => records;

    public static ProjectileLooks Parse(XDocument? doc)
    {
        var looks = new ProjectileLooks();
        if (doc?.Root is not { } root) return looks;
        foreach (var p in root.Elements("Projectile"))
            looks.records.Add(new ProjectileLook(p.Attribute("name")?.Value ?? "", Text(p, "flightPFX"), Text(p, "impactPFX"),
                p.Attribute("impactSound")?.Value));
        return looks;
    }

    /// <summary>
    /// The look of a projectile type, or null for a type outside 0..3 or a record the file lacks.
    /// </summary>
    public ProjectileLook? Of(int type) =>
        type >= 0 && type < RecordOfType.Length && RecordOfType[type] < records.Count ? records[RecordOfType[type]] : null;

    static string? Text(XElement e, string name) => e.Attribute(name)?.Value is { Length: > 0 } v ? v : null;
}

/// <summary>
/// A projectile's flight as the scene draws it (<c>Projectile::Launch</c> S 006a3a40, <c>ComputeLaunchVelocity</c> S 006a32b0,
/// <c>Update</c> S 006a3400): a ballistic arc from the launch point that reaches the target point after the remaining flight
/// ticks at a fixed 0.1 s per tick, under the gravity 2.44269 (S 00881a10) for a catapult stone and 1.4715 for every other
/// projectile: the horizontal speed is the horizontal distance over the flight time, the vertical speed
/// <c>g / 2 · T + dy / T</c>, and the position at <c>t</c> seconds after the launch <c>start + v · t − (0, g t² / 2, 0)</c>. Presentation only.
/// </summary>
public readonly record struct ProjectileFlight(Vector3 Start, Vector3 Velocity, float Gravity)
{
    /// <summary>
    /// The seconds per flight tick in <c>ComputeLaunchVelocity</c> S 006a32b0 (a constant, not the tick length).
    /// </summary>
    public const float TickSeconds = 0.1f;

    /// <summary>
    /// The catapult stone's gravity (type 1, S 00881a10 = 0x401c5509).
    /// </summary>
    public const float CatapultGravity = 2.44269013f;

    /// <summary>
    /// Every other projectile's gravity (the constant in S 006a32b0 and S 006a3400).
    /// </summary>
    public const float DefaultGravity = 1.4715f;

    /// <summary>
    /// The flight from <paramref name="start"/> to <paramref name="target"/> in <paramref name="flightTicks"/> ticks (0 or less:
    /// one hundredth of a tick, so the projectile lands at once).
    /// </summary>
    public static ProjectileFlight Launch(Vector3 start, Vector3 target, int flightTicks, int projectileType)
    {
        float g = projectileType == 1 ? CatapultGravity : DefaultGravity;
        float t = Math.Max(flightTicks, 0) * TickSeconds;
        if (t <= 0) t = TickSeconds / 100;
        var d = target - start;
        var flat = new Vector3(d.X, 0, d.Z);
        var v = flat / t;
        v.Y = g * 0.5f * t + d.Y / t;
        return new ProjectileFlight(start, v, g);
    }

    /// <summary>
    /// The position <paramref name="t"/> seconds after the launch.
    /// </summary>
    public Vector3 At(float t) => Start + Velocity * t - new Vector3(0, t * t * Gravity * 0.5f, 0);

    /// <summary>
    /// The point a projectile aims at on a target's box (<c>Projectile::ComputeImpactPoint</c> S 006a3610): the box's bottom
    /// centre, pulled towards the launch point by 0.3 of the box's width and depth and 0.5 of its height along the normalised
    /// direction from the launch point.
    /// </summary>
    public static Vector3 ImpactPoint(Aabb box, Vector3 start)
    {
        var size = box.Size;
        var p = box.GetCenter();
        p.Y -= size.Y * 0.5f;
        var dir = (p - start).Normalized();
        return new Vector3(p.X - size.X * dir.X * 0.3f, p.Y - dir.Y * size.Y * 0.5f, p.Z - size.Z * dir.Z * 0.3f);
    }
}
