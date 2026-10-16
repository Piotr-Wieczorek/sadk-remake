using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The character families core.game draws, each from one of the original's descriptor documents (docs/remake/renderer.md
/// §5.1); a mod adds a family of its own with <see cref="CharacterFamilies.Register"/>.
/// </summary>
public static class CharacterFamily
{
    /// <summary>
    /// Settlers and soldiers: <c>character/settler_config.xml &lt;Character&gt;</c> by name, <c>&lt;tribe&gt;_&lt;character&gt;</c>
    /// (<c>Bavarian_Woodcutter</c>); skeleton from <c>&lt;Models&gt;</c>, animations from <c>settler_animations.xml</c>.
    /// </summary>
    public const string Settler = "settler";

    /// <summary>
    /// The transport ox (the active <c>&lt;Donkey&gt;</c> of <c>settler_config.xml</c>); its type is empty.
    /// </summary>
    public const string Ox = "ox";

    /// <summary>
    /// Animals: <c>settings/animals.xml</c> by element name (<c>Deer</c>).
    /// </summary>
    public const string Animal = "animal";

    /// <summary>
    /// Ships: <c>settings/ships.xml &lt;Ship&gt;</c> by tribe (<c>Bavarian</c>).
    /// </summary>
    public const string Ship = "ship";
}

/// <summary>
/// What a character is (the payload of the simulation's <c>EntityAdded</c> for a settler, animal, ship or ox, as the
/// presentation adapter maps it): its family (<see cref="CharacterFamily"/>), its type within the family (see there), the
/// owning player's colour index (0..7 in the player colour table, <c>scripts/menu.cfg</c>; -1 for none, drawn white as the
/// original's other fallbacks), and the owner's tribe for the per-tribe animation tables (<see cref="TribeId"/>: the tribe's
/// original id; null leaves those tables out).
/// </summary>
public sealed record CharacterSpec(string Family, string Type, int Owner = -1, int? TribeId = null)
{
    /// <summary>
    /// The settler's profession name for the animation tables (table B, animation-models.md §3.9); by default the part of
    /// a settler type after the tribe (<c>Woodcutter</c> of <c>Bavarian_Woodcutter</c>).
    /// </summary>
    public string? Profession { get; init; } = Family == CharacterFamily.Settler && Type.IndexOf('_') is int i and > 0 ? Type[(i + 1)..] : null;

    /// <summary>
    /// Whether the character's height follows the ground each frame (the original snaps settlers and animals to the
    /// terrain after interpolating, rendering.md §3.10); ships keep the height of their samples.
    /// </summary>
    public bool FollowGround { get; init; } = Family != CharacterFamily.Ship;
}

/// <summary>
/// A motion sample (docs/remake/sim-boundary.md §6.2, after the presentation turned the logic values into world values):
/// the position in Godot's world and the heading, the original's yaw (a Direct3D <c>RotationY</c> angle in radians, which is
/// a Godot turn by its negative about +y).
/// </summary>
public readonly record struct CharacterPose(Vector3 Position, float Heading)
{
    /// <summary>
    /// The heading that faces from one point toward another (the original turns its figures toward the direction of their
    /// step): the Direct3D yaw whose forward (+z, Godot's -z) points along the move.
    /// </summary>
    public static float HeadingTowards(Vector3 from, Vector3 to)
    {
        float dx = to.X - from.X, dz = -(to.Z - from.Z);       // Godot to Direct3D: z negated
        return MathF.Atan2(dx, dz);
    }

    /// <summary>
    /// The pose between two samples: the position on the straight line, the heading on the shorter arc.
    /// </summary>
    public static CharacterPose Lerp(CharacterPose a, CharacterPose b, float t) =>
        new(a.Position.Lerp(b.Position, t), a.Heading + Mathf.AngleDifference(a.Heading, b.Heading) * t);
}

/// <summary>
/// A clip to play (animation-models.md §3.9): its name in the character's animation set (<c>Walk</c>, <c>WalkWood</c>,
/// <c>WorkLoop0Forester</c>, an animal's <c>Stand1</c>, a ship's <c>idle</c>), the simulation time it starts at in ticks
/// (fractions allowed), whether it plays once and holds its last key (the original's <c>maxLoops = 1</c>; looping
/// otherwise), and the speed factor of its slot (1; the soldiers' adapted speed, settlers-jobs.md §2.3).
/// </summary>
public readonly record struct ClipRequest(string Clip, double StartTick, bool Once, float Speed = 1);

/// <summary>
/// The simulation's clock as the renderer reads it each frame (docs/remake/sim-boundary.md §4.1): the last executed tick,
/// the fraction <see cref="Alpha"/> toward it (<c>SimClock.Alpha</c>; the picture is one tick behind: between the samples
/// of <c>Tick - 1</c> and <c>Tick</c>) and the tick interval in simulation seconds.
/// </summary>
public readonly record struct CharacterClock(int Tick, float Alpha, double TickInterval)
{
    /// <summary>
    /// The simulation time the picture shows, in ticks.
    /// </summary>
    public double PictureTick => Tick - 1 + Alpha;
}

/// <summary>
/// The open registry of character families (renderer.md §1 item 13): a family name maps to a resolver that turns a type
/// of that family into a visual. core.game registers its four (<see cref="CharacterFamily"/>); a mod registers its own in its
/// <c>OnLoad</c> and disposes the registration in its <c>OnUnload</c>.
/// </summary>
public static class CharacterFamilies
{
    static readonly Dictionary<string, Func<CharacterLibrary, string, CharacterVisual?>> resolvers = new(StringComparer.Ordinal);

    sealed record Registration(string Family, Func<CharacterLibrary, string, CharacterVisual?> Resolve) : IDisposable
    {
        public void Dispose()
        {
            lock (resolvers)
                if (resolvers.TryGetValue(Family, out var r) && r == Resolve) resolvers.Remove(Family);
        }
    }

    /// <summary>
    /// Registers (or replaces) the resolver of a family.
    /// </summary>
    public static IDisposable Register(string family, Func<CharacterLibrary, string, CharacterVisual?> resolve)
    {
        lock (resolvers) resolvers[family] = resolve;
        return new Registration(family, resolve);
    }

    internal static Func<CharacterLibrary, string, CharacterVisual?>? Find(string family)
    {
        lock (resolvers) return resolvers.GetValueOrDefault(family);
    }

    /// <summary>
    /// The registered family names.
    /// </summary>
    public static IReadOnlyList<string> Names
    {
        get
        {
            lock (resolvers) return resolvers.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        }
    }
}
