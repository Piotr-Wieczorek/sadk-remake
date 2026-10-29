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
/// <param name="Jump">jump on the ground, rise in the water</param>
/// <param name="Sprint">run</param>
/// <param name="Dive">sink in the water</param>
public readonly record struct WalkInput(Vector2 Move, float Yaw, bool Jump = false, bool Sprint = false, bool Dive = false);

/// <summary>
/// The first person's body and its movement rules (the mod's own; the original has no first person): it walks on the
/// terrain's heights and up slopes no steeper than <see cref="MaxSlope"/>, jumps and falls, sprints, swims at the water
/// level where the water is deeper than its body and dives below it, and keeps out of obstacles, the map's edge and every
/// cell the fog of war hides (<see cref="IWalkWorld"/>). A move that is refused is tried along each axis alone, so the body
/// slides along a wall.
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
    /// The steepest slope walked up (rise over run): steeper ground is a wall unless the body is above it.
    /// </summary>
    public const float MaxSlope = 1.2f;

    /// <summary>
    /// How far the feet follow the ground down without leaving it (walking down a slope is not a fall).
    /// </summary>
    public const float StepDown = 0.6f;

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
    /// The eye's position.
    /// </summary>
    public Vector3 Eye => Feet + new Vector3(0, EyeHeight, 0);

    /// <param name="feet">where the body starts; it stands on the ground there (or floats on the water)</param>
    /// <param name="world">the world it starts in</param>
    public Walker(Vector3 feet, IWalkWorld world)
    {
        float ground = world.GroundAt(feet.X, feet.Z);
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
        float floating = FloatLevel(world);
        float groundHere = world.GroundAt(Feet.X, Feet.Z);
        Swimming = groundHere < floating && Feet.Y <= floating + 0.05f;
        // the horizontal wish, turned by the view's yaw (Godot: forward is −z, right is +x at yaw 0)
        var move = input.Move.LengthSquared() > 1 ? input.Move.Normalized() : input.Move;
        float speed = Swimming ? SwimSpeed : input.Sprint ? SprintSpeed : WalkSpeed;
        float sin = MathF.Sin(input.Yaw), cos = MathF.Cos(input.Yaw);
        var forward = new Vector2(-sin, -cos);
        var right = new Vector2(cos, -sin);
        var wish = (right * move.X + forward * move.Y) * speed * dt;
        if (wish.LengthSquared() > 0) MoveAcross(world, wish);
        float ground = world.GroundAt(Feet.X, Feet.Z);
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
        // up a slope steeper than the body climbs: refused, unless the feet are above the new ground or swim over it
        bool floatingOver = to < FloatLevel(world);
        if (!floatingOver && to > Feet.Y + 1e-3f && run > 0 && (to - MathF.Max(from, Feet.Y)) / run > MaxSlope) return false;
        if (world.Blocked(new Vector3(x, MathF.Max(Feet.Y, to), z), Radius, BodyHeight)) return false;
        Feet = new Vector3(x, Feet.Y, z);
        return true;
    }
}

/// <summary>
/// The walker's world in a match (<see cref="IWalkWorld"/>) from what any client mod reads: the map's geometry
/// (<see cref="MapGeometry.HeightAt"/>, <see cref="MapGeometry.WaterY"/>, <see cref="MapGeometry.CellAt"/>,
/// <see cref="MapGeometry.Extent"/>), whether the fog of war shows a cell, the cells' grid states (a blocked land cell holds
/// a tree, a stone or a building's anchor: a post of <see cref="PostRadius"/> at its centre) and the buildings' boxes near
/// the body.
/// </summary>
public sealed class MapWalkWorld : IWalkWorld
{
    /// <summary>
    /// The radius of a blocked cell's post (the mod's choice: about a tree's trunk and crown near the ground).
    /// </summary>
    public const float PostRadius = 0.8f;

    /// <summary>
    /// How far the body keeps inside the map's extent.
    /// </summary>
    public const float EdgeMargin = 3f;

    readonly MapGeometry g;
    readonly Func<int, int, bool> shows;
    readonly Func<int, int, uint> gridState;
    readonly Func<Vector3, float, IEnumerable<Aabb>> boxesNear;

    /// <param name="geometry">the map's geometry</param>
    /// <param name="shows">whether the fog of war shows a cell (x, y)</param>
    /// <param name="gridState">a cell's grid state bits (<see cref="GridBits"/>)</param>
    /// <param name="boxesNear">the obstacles' boxes within a distance of a point (the buildings')</param>
    public MapWalkWorld(MapGeometry geometry, Func<int, int, bool> shows, Func<int, int, uint> gridState,
                        Func<Vector3, float, IEnumerable<Aabb>> boxesNear)
    {
        g = geometry;
        this.shows = shows;
        this.gridState = gridState;
        this.boxesNear = boxesNear;
    }

    public float GroundAt(float x, float z) => g.HeightAt(x, z);

    public float WaterY => g.WaterY;

    public bool MayEnter(float x, float z)
    {
        var (x0, x1, z0, z1) = g.Extent;
        if (x < x0 + EdgeMargin || x > x1 - EdgeMargin || z < z0 + EdgeMargin || z > z1 - EdgeMargin) return false;
        return g.CellAt(x, z) is { } c && shows(c.X, c.Y);
    }

    public bool Blocked(Vector3 feet, float radius, float height)
    {
        // the posts of the blocked land cells around the body
        if (g.CellAt(feet.X, feet.Z) is { } at)
            for (int y = at.Y - 1; y <= at.Y + 1; y++)
                for (int x = at.X - 1; x <= at.X + 1; x++)
                {
                    if (x < 0 || y < 0 || x >= g.Map.Width || y >= g.Map.Height) continue;
                    uint bits = gridState(x, y);
                    if ((bits & GridBits.Blocked) == 0 || (bits & GridBits.Water) != 0) continue;
                    var p = g.CellCenter(new MapPos(x, y));
                    float dx = p.X - feet.X, dz = p.Z - feet.Z, r = radius + PostRadius;
                    if (dx * dx + dz * dz < r * r) return true;
                }
        // the buildings' boxes: the body's circle against the box's ground rectangle, where the body is not above the box
        foreach (var b in boxesNear(feet, 12f))
        {
            if (feet.Y >= b.End.Y || feet.Y + height <= b.Position.Y) continue;
            float cx = Math.Clamp(feet.X, b.Position.X, b.End.X), cz = Math.Clamp(feet.Z, b.Position.Z, b.End.Z);
            float dx = feet.X - cx, dz = feet.Z - cz;
            if (dx * dx + dz * dz < radius * radius) return true;
        }
        return false;
    }
}
