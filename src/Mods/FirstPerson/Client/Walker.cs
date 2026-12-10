using System.Text.RegularExpressions;
using System.Xml.Linq;
using Core.Game.Rendering;
using Godot;
using Sadk.Engine.Simulation;

namespace FirstPersonMod;

/// <summary>
/// What the walker asks of the world it walks in (<see cref="Walker.Step"/>), in Godot's world units: a map cell is 6 units
/// across (<c>graphics.xml</c> <c>scaling="1.5 0.001 1.2990375"</c>, four vertex steps of 1.5).
/// </summary>
public interface IWalkWorld
{
    /// <summary>
    /// The ground's height at a point (the drawn terrain, <see cref="MapGeometry.HeightAt"/>).
    /// </summary>
    float GroundAt(float x, float z);

    /// <summary>
    /// What the feet stand on at a point: the ground, or the top of something to stand on there (a stone, an ice floe) that
    /// is no higher than <see cref="Walker.StepUp"/> above <paramref name="feetY"/>.
    /// </summary>
    float SupportAt(float x, float z, float feetY);

    /// <summary>
    /// The water plane's height (<see cref="MapGeometry.WaterY"/>).
    /// </summary>
    float WaterY { get; }

    /// <summary>
    /// Whether the walker may stand at a point: inside the map, on a cell the fog of war shows.
    /// </summary>
    bool MayEnter(float x, float z);

    /// <summary>
    /// Whether a body of <paramref name="radius"/> standing at <paramref name="feet"/> and <paramref name="height"/> tall
    /// overlaps an obstacle (a building, a tree, a stone).
    /// </summary>
    bool Blocked(Vector3 feet, float radius, float height);
}

/// <summary>
/// One frame's wishes of the player (<see cref="Walker.Step"/>).
/// </summary>
/// <param name="Move">the walking direction on the ground in the view's frame: x to the right, y forward, each −1..1</param>
/// <param name="Yaw">the view's turn about the up axis in radians (0 looks along Godot's −z)</param>
/// <param name="Jump">jump on the ground, rise in the water and in flight</param>
/// <param name="Sprint">run (fly faster)</param>
/// <param name="Dive">sink in the water and in flight</param>
public readonly record struct WalkInput(Vector2 Move, float Yaw, bool Jump = false, bool Sprint = false, bool Dive = false);

/// <summary>
/// The first person's body and its movement rules (the mod's own; the original has no first person): it walks on the
/// terrain's heights and up slopes no steeper than <see cref="MaxSlope"/>, jumps and falls, sprints, swims at the water
/// level where the water is deeper than its body and dives below it, flies (<see cref="Flying"/>: no gravity, the jump key
/// rises and the dive key sinks, over slopes of any steepness, landing where it sinks onto the ground or the water), and
/// keeps out of obstacles, the map's edge and every cell the fog of war hides (<see cref="IWalkWorld"/>). A move that is
/// refused is tried along each axis alone, so the body slides along a wall.
/// </summary>
public sealed class Walker
{
    /// <summary>
    /// The eye above the feet (a settler's height is about a quarter of a cell).
    /// </summary>
    public const float EyeHeight = 1.6f;

    /// <summary>
    /// The body's height and radius for the obstacles.
    /// </summary>
    public const float BodyHeight = 1.8f, Radius = 0.35f;

    /// <summary>
    /// Units per second: walking, sprinting, swimming, diving and rising.
    /// </summary>
    public const float WalkSpeed = 4.5f, SprintSpeed = 10f, SwimSpeed = 2.5f, DiveSpeed = 2f;

    /// <summary>
    /// The jump's start speed and the fall's acceleration (units per second, per second squared).
    /// </summary>
    public const float JumpSpeed = 5f, Gravity = 14f;

    /// <summary>
    /// Units per second in flight: across, sprinting across, and up or down (sprinting twice that).
    /// </summary>
    public const float FlySpeed = 9f, FlySprintSpeed = 28f, FlyClimbSpeed = 7f;

    /// <summary>
    /// The highest the feet fly above the ground or the water.
    /// </summary>
    public const float FlyCeiling = 120f;

    /// <summary>
    /// The steepest slope walked up (rise over run): steeper ground is a wall unless the body is above it.
    /// </summary>
    public const float MaxSlope = 1.2f;

    /// <summary>
    /// How far the feet follow the ground down without leaving it (walking down a slope is not a fall).
    /// </summary>
    public const float StepDown = 0.6f;

    /// <summary>
    /// The highest thing to stand on (a stone, an ice floe, a chest) the body steps onto without a jump.
    /// </summary>
    public const float StepUp = 0.5f;

    /// <summary>
    /// The head above the water while swimming on its surface.
    /// </summary>
    public const float HeadAboveWater = 0.35f;

    /// <summary>
    /// The feet's position.
    /// </summary>
    public Vector3 Feet { get; private set; }

    /// <summary>
    /// The body's vertical speed (falling or jumping; 0 on the ground and in the water).
    /// </summary>
    public float VerticalSpeed { get; private set; }

    /// <summary>
    /// The feet stand on the ground (or the sea bed while not swimming).
    /// </summary>
    public bool OnGround { get; private set; }

    /// <summary>
    /// The body swims: the water is deeper than the body's float level.
    /// </summary>
    public bool Swimming { get; private set; }

    /// <summary>
    /// The body flies. Set it to take off (from the ground or the water) or to drop; it ends by itself where the body sinks
    /// onto the ground or the water.
    /// </summary>
    public bool Flying
    {
        get => flying;
        set
        {
            flying = value;
            VerticalSpeed = 0;
            if (value) OnGround = Swimming = false;
        }
    }

    bool flying;

    /// <summary>
    /// The eye's position.
    /// </summary>
    public Vector3 Eye => Feet + new Vector3(0, EyeHeight, 0);

    /// <param name="feet">where the body starts; it stands on the ground there (or floats on the water)</param>
    /// <param name="world">the world it starts in</param>
    public Walker(Vector3 feet, IWalkWorld world)
    {
        float ground = world.SupportAt(feet.X, feet.Z, feet.Y);
        float floating = FloatLevel(world);
        Feet = new Vector3(feet.X, MathF.Max(ground, MathF.Min(feet.Y, floating)), feet.Z);
        if (ground < floating) Feet = Feet with { Y = floating };
        Swimming = ground < floating;
        OnGround = !Swimming;
    }

    /// <summary>
    /// The free place nearest to <paramref name="at"/> where the body may stand (inside the map, shown by the fog of war,
    /// clear of obstacles), searched on rings 1 unit apart out to <paramref name="farthest"/>; null when there is none (the
    /// place in view may be a building's).
    /// </summary>
    public static Vector3? FreePlaceNear(IWalkWorld world, Vector3 at, float farthest = 24f)
    {
        for (float r = 0; r <= farthest; r += 1f)
        {
            int steps = r == 0 ? 1 : (int)MathF.Ceiling(2 * MathF.PI * r);
            for (int i = 0; i < steps; i++)
            {
                float a = 2 * MathF.PI * i / steps;
                float x = at.X + r * MathF.Cos(a), z = at.Z + r * MathF.Sin(a);
                if (!world.MayEnter(x, z)) continue;
                var p = new Vector3(x, world.GroundAt(x, z), z);
                if (!world.Blocked(p, Radius, BodyHeight)) return p;
            }
        }
        return null;
    }

    /// <summary>
    /// The feet's height while the body floats on the water: the head <see cref="HeadAboveWater"/> above it.
    /// </summary>
    public static float FloatLevel(IWalkWorld world) => world.WaterY + HeadAboveWater - EyeHeight;

    /// <summary>
    /// One step of <paramref name="dt"/> seconds (a long frame is cut into steps of at most 1/30 s).
    /// </summary>
    public void Step(IWalkWorld world, WalkInput input, float dt)
    {
        const float most = 1f / 30;
        while (dt > 1e-6f)
        {
            float t = MathF.Min(dt, most);
            StepOnce(world, input, t);
            dt -= t;
        }
    }

    void StepOnce(IWalkWorld world, WalkInput input, float dt)
    {
        if (flying)
        {
            Fly(world, input, dt);
            return;
        }
        float floating = FloatLevel(world);
        float groundHere = world.SupportAt(Feet.X, Feet.Z, Feet.Y);
        Swimming = groundHere < floating && Feet.Y <= floating + 0.05f;
        // the horizontal wish, turned by the view's yaw (Godot: forward is −z, right is +x at yaw 0)
        var move = input.Move.LengthSquared() > 1 ? input.Move.Normalized() : input.Move;
        float speed = Swimming ? SwimSpeed : input.Sprint ? SprintSpeed : WalkSpeed;
        float sin = MathF.Sin(input.Yaw), cos = MathF.Cos(input.Yaw);
        var forward = new Vector2(-sin, -cos);
        var right = new Vector2(cos, -sin);
        var wish = (right * move.X + forward * move.Y) * speed * dt;
        if (wish.LengthSquared() > 0) MoveAcross(world, wish);
        float ground = world.SupportAt(Feet.X, Feet.Z, Feet.Y);
        float y = Feet.Y;
        if (Swimming)
        {
            // in the water: no gravity; the dive key sinks, the jump key or nothing rises back to the surface
            VerticalSpeed = 0;
            if (input.Dive) y -= DiveSpeed * dt;
            else y = MathF.Min(floating, y + (input.Jump ? SwimSpeed : DiveSpeed) * dt);
            // a jump at the surface where the bed is near (at a bank) leaves the water
            if (input.Jump && Feet.Y >= floating - 1e-3f && ground > floating - 0.5f)
            {
                VerticalSpeed = JumpSpeed;
                y = Feet.Y + JumpSpeed * dt;
                Swimming = false;
            }
            OnGround = y <= ground;
        }
        else
        {
            if (OnGround && input.Jump) { VerticalSpeed = JumpSpeed; OnGround = false; }
            if (OnGround && y - ground <= StepDown) y = ground;
            else
            {
                VerticalSpeed -= Gravity * dt;
                y += VerticalSpeed * dt;
                OnGround = false;
            }
            // falling into deep water: the body floats up at its surface
            if (ground < floating && y < floating && VerticalSpeed <= 0)
            {
                VerticalSpeed = 0;
                Swimming = true;
            }
        }
        if (y <= ground)
        {
            y = ground;
            VerticalSpeed = MathF.Max(0, VerticalSpeed);
            OnGround = true;
        }
        Feet = Feet with { Y = y };
    }

    void Fly(IWalkWorld world, WalkInput input, float dt)
    {
        var move = input.Move.LengthSquared() > 1 ? input.Move.Normalized() : input.Move;
        float speed = input.Sprint ? FlySprintSpeed : FlySpeed;
        float sin = MathF.Sin(input.Yaw), cos = MathF.Cos(input.Yaw);
        var wish = (new Vector2(cos, -sin) * move.X + new Vector2(-sin, -cos) * move.Y) * speed * dt;
        if (wish.LengthSquared() > 0) MoveAcross(world, wish);
        float ground = world.SupportAt(Feet.X, Feet.Z, Feet.Y), floating = FloatLevel(world);
        float bottom = MathF.Max(ground, floating);
        float climb = FlyClimbSpeed * (input.Sprint ? 2 : 1) * dt;
        float y = Feet.Y + (input.Jump ? climb : 0) - (input.Dive ? climb : 0);
        y = MathF.Min(y, bottom + FlyCeiling);
        if (y <= bottom)
        {
            // sunk onto the ground or the water: the flight ends there (flown over rising ground, the body stays above it)
            y = bottom;
            if (input.Dive)
            {
                flying = false;
                Swimming = ground < floating;
                OnGround = !Swimming;
            }
        }
        Feet = Feet with { Y = y };
    }

    void MoveAcross(IWalkWorld world, Vector2 wish)
    {
        if (TryMove(world, wish)) return;
        // slide along what refused the move: each axis alone
        if (MathF.Abs(wish.X) > 0 && TryMove(world, new Vector2(wish.X, 0))) return;
        if (MathF.Abs(wish.Y) > 0) TryMove(world, new Vector2(0, wish.Y));
    }

    bool TryMove(IWalkWorld world, Vector2 d)
    {
        float x = Feet.X + d.X, z = Feet.Z + d.Y;
        if (!world.MayEnter(x, z)) return false;
        float from = world.GroundAt(Feet.X, Feet.Z), to = world.GroundAt(x, z);
        float run = d.Length();
        // up a slope of the terrain steeper than the body climbs: refused, unless the feet are above the new ground or swim
        // over it (something to stand on is stepped onto: Blocked lets it pass up to StepUp, the next step stands on it)
        bool floatingOver = to < FloatLevel(world) || flying;
        if (!floatingOver && to > Feet.Y + 1e-3f && run > 0 && (to - MathF.Max(from, Feet.Y)) / run > MaxSlope) return false;
        if (world.Blocked(new Vector3(x, MathF.Max(Feet.Y, to), z), Radius, BodyHeight)) return false;
        Feet = new Vector3(x, Feet.Y, z);
        return true;
    }
}

/// <summary>
/// How a solid map object stops the body (<see cref="SolidRules"/>).
/// </summary>
public enum SolidShape
{
    /// <summary>
    /// A trunk at the object's origin as high as the object (trees, dead trees, cacti): walked under the crown up to it.
    /// </summary>
    Trunk,

    /// <summary>
    /// The object's footprint as high as the object, to stand on (stones, rocks, ice, chests, buoys, signs, wrecks).
    /// </summary>
    Block,
}

/// <summary>
/// An upright obstacle: a circle on the ground from <see cref="Bottom"/> up to <see cref="Top"/> (a trunk, a stone);
/// <see cref="Standable"/> when the body may stand on its top.
/// </summary>
public readonly record struct Post(float X, float Z, float Radius, float Bottom, float Top, bool Standable = false)
{
    /// <summary>
    /// A trunk as a share of the object's narrower width, and its least and greatest radius (the mod's choice).
    /// </summary>
    public const float TrunkShare = 0.08f, LeastTrunk = 0.25f, GreatestTrunk = 0.7f;

    /// <summary>
    /// A block's footprint radius as a share of its narrower width (its mesh tapers), and its least radius.
    /// </summary>
    public const float BlockShare = 0.4f, LeastBlock = 0.3f;

    /// <summary>
    /// The post of a solid map object placed by <paramref name="transform"/> with its mesh's <paramref name="bounds"/>;
    /// null for an object without a size.
    /// </summary>
    public static Post? Of(SolidShape shape, Transform3D transform, Aabb bounds)
    {
        var box = transform * bounds;
        float narrow = MathF.Min(box.Size.X, box.Size.Z);
        if (!(narrow > 0) || !float.IsFinite(box.End.Y)) return null;
        bool trunk = shape == SolidShape.Trunk;
        var at = trunk ? transform.Origin : box.GetCenter();
        float radius = trunk ? Math.Clamp(TrunkShare * narrow, LeastTrunk, GreatestTrunk) : MathF.Max(LeastBlock, BlockShare * narrow);
        return new Post(at.X, at.Z, radius, MathF.Min(box.Position.Y, transform.Origin.Y), box.End.Y, !trunk);
    }
}

/// <summary>
/// Which map objects stop the body and how (the mod's own data, <c>game/firstperson/solids.xml</c>, which another mod may
/// patch; the original has no collision for map objects): <c>&lt;Trunk/&gt;</c> and <c>&lt;Block/&gt;</c> entries with a
/// <c>kind</c> (the shader kind of <c>shaders/fx-map.xml</c>, <c>mapobject.tree</c>) or an <c>element</c> (a landscape
/// element's name of <c>map_objects.xml</c>, <c>*</c> for any run of characters, without regard to case); the first entry
/// that matches an object decides. Any other object (grass, ferns, bushes, flowers, mushrooms) is walked through, and fades.
/// </summary>
public sealed class SolidRules
{
    /// <summary>
    /// The data's logical path.
    /// </summary>
    public const string File = "game/firstperson/solids.xml";

    readonly List<(SolidShape Shape, string? Kind, Regex? Element)> entries = new();

    /// <summary>
    /// The number of entries.
    /// </summary>
    public int Count => entries.Count;

    /// <summary>
    /// The rules of a solids document (none for null).
    /// </summary>
    public static SolidRules Parse(XDocument? doc)
    {
        var rules = new SolidRules();
        foreach (var e in doc?.Root?.Elements() ?? Enumerable.Empty<XElement>())
        {
            if (!Enum.TryParse<SolidShape>(e.Name.LocalName, out var shape)) continue;
            var kind = (string?)e.Attribute("kind");
            var element = (string?)e.Attribute("element") is { Length: > 0 } pattern
                ? new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                : null;
            if (kind is null && element is null) continue;
            rules.entries.Add((shape, kind, element));
        }
        return rules;
    }

    /// <summary>
    /// How an object of the shader kind <paramref name="kind"/> and landscape element <paramref name="element"/> stops the
    /// body; null when it does not.
    /// </summary>
    public SolidShape? ShapeOf(string kind, string element)
    {
        foreach (var (shape, k, e) in entries)
            if ((k is null || k == kind) && (e is null || e.IsMatch(element))) return shape;
        return null;
    }
}

/// <summary>
/// The posts by square buckets of <see cref="Bucket"/> units, for the ones near the body.
/// </summary>
public sealed class PostIndex
{
    /// <summary>
    /// A bucket's side: a map cell.
    /// </summary>
    public const float Bucket = 6f;

    readonly Dictionary<(int, int), List<Post>> buckets = new();
    readonly List<Post> near = new();

    /// <summary>
    /// The number of posts held.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Holds these posts in place of the ones before.
    /// </summary>
    public void Fill(IEnumerable<Post> posts)
    {
        foreach (var list in buckets.Values) list.Clear();
        Count = 0;
        foreach (var p in posts)
        {
            var key = Key(p.X, p.Z);
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<Post>();
            list.Add(p);
            Count++;
        }
    }

    /// <summary>
    /// The posts whose centre lies within <paramref name="distance"/> of <paramref name="at"/> across (a list reused by the
    /// next call).
    /// </summary>
    public IReadOnlyList<Post> Near(Vector3 at, float distance)
    {
        near.Clear();
        var (x0, z0) = Key(at.X - distance, at.Z - distance);
        var (x1, z1) = Key(at.X + distance, at.Z + distance);
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (buckets.TryGetValue((x, z), out var list))
                    foreach (var p in list)
                    {
                        float dx = p.X - at.X, dz = p.Z - at.Z;
                        if (dx * dx + dz * dz <= distance * distance) near.Add(p);
                    }
        return near;
    }

    static (int, int) Key(float x, float z) => ((int)MathF.Floor(x / Bucket), (int)MathF.Floor(z / Bucket));
}

/// <summary>
/// Whether a body of a radius standing at its feet and of a height overlaps a wall (the buildings').
/// </summary>
public delegate bool WallTest(Vector3 feet, float radius, float height);

/// <summary>
/// The walker's world in a match (<see cref="IWalkWorld"/>) from what any client mod reads: the map's geometry
/// (<see cref="MapGeometry.HeightAt"/>, <see cref="MapGeometry.WaterY"/>, <see cref="MapGeometry.CellAt"/>,
/// <see cref="MapGeometry.Extent"/>), whether the fog of war shows a cell, the posts of the solid map objects near the body
/// (<see cref="Post"/>, <see cref="SolidRules"/>) and the buildings' walls (<see cref="WallTest"/>).
/// </summary>
public sealed class MapWalkWorld : IWalkWorld
{
    /// <summary>
    /// How far the body keeps inside the map's extent.
    /// </summary>
    public const float EdgeMargin = 3f;

    /// <summary>
    /// How far from the body the posts are looked for (the widest block's radius included).
    /// </summary>
    public const float PostReach = 12f;

    readonly MapGeometry g;
    readonly Func<int, int, bool> shows;
    readonly Func<Vector3, float, IEnumerable<Post>> postsNear;
    readonly WallTest walls;

    /// <param name="geometry">the map's geometry</param>
    /// <param name="shows">whether the fog of war shows a cell (x, y)</param>
    /// <param name="postsNear">the posts whose centre lies within a distance of a point</param>
    /// <param name="walls">whether a body overlaps a building's walls</param>
    public MapWalkWorld(MapGeometry geometry, Func<int, int, bool> shows, Func<Vector3, float, IEnumerable<Post>> postsNear, WallTest walls)
    {
        g = geometry;
        this.shows = shows;
        this.postsNear = postsNear;
        this.walls = walls;
    }

    /// <summary>
    /// Walls of boxes on the ground (a body overlaps one where its circle meets the box's ground rectangle and it is neither
    /// above nor below the box), for worlds made by hand.
    /// </summary>
    public static WallTest Boxes(params Aabb[] boxes) => (feet, radius, height) =>
    {
        foreach (var b in boxes)
        {
            if (feet.Y >= b.End.Y || feet.Y + height <= b.Position.Y) continue;
            float cx = Math.Clamp(feet.X, b.Position.X, b.End.X), cz = Math.Clamp(feet.Z, b.Position.Z, b.End.Z);
            float dx = feet.X - cx, dz = feet.Z - cz;
            if (dx * dx + dz * dz < radius * radius) return true;
        }
        return false;
    };

    public float GroundAt(float x, float z) => g.HeightAt(x, z);

    public float SupportAt(float x, float z, float feetY)
    {
        float support = g.HeightAt(x, z);
        foreach (var p in postsNear(new Vector3(x, feetY, z), PostReach))
        {
            if (!p.Standable || p.Top <= support || p.Top > feetY + Walker.StepUp) continue;
            float dx = p.X - x, dz = p.Z - z;
            if (dx * dx + dz * dz < p.Radius * p.Radius) support = p.Top;
        }
        return support;
    }

    public float WaterY => g.WaterY;

    public bool MayEnter(float x, float z)
    {
        var (x0, x1, z0, z1) = g.Extent;
        if (x < x0 + EdgeMargin || x > x1 - EdgeMargin || z < z0 + EdgeMargin || z > z1 - EdgeMargin) return false;
        return g.CellAt(x, z) is { } c && shows(c.X, c.Y);
    }

    public bool Blocked(Vector3 feet, float radius, float height)
    {
        // the solid objects' posts around the body, where the body is not above or below them (one to stand on is stepped onto
        // up to StepUp)
        foreach (var p in postsNear(feet, radius + PostReach))
        {
            if (feet.Y >= p.Top - (p.Standable ? Walker.StepUp : 0f) || feet.Y + height <= p.Bottom) continue;
            float dx = p.X - feet.X, dz = p.Z - feet.Z, r = radius + p.Radius;
            if (dx * dx + dz * dz < r * r) return true;
        }
        return walls(feet, radius, height);
    }
}
