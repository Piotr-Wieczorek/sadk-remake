using Core.Game.Rendering;
using FirstPersonMod;
using Godot;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The first-person test mod's movement rules (<see cref="Walker"/>) on a map's geometry (<see cref="MapWalkWorld"/>), and the
/// mouse pointer's owner (<see cref="CursorRequests"/>) the mod and the HUD toggle share.
/// </summary>
public sealed class FirstPersonTests
{
    // 16 × 16 cells, the original's scaling (a cell 6 units across, heights in thousandths); the ground at h(vx, vy)
    static MapGeometry Map(Func<int, int, int>? height = null)
    {
        const int w = 16, h = 16, vw = 4 * w + 1, vh = 4 * h + 1;
        var m = new Sadk.Formats.Map.S2mMap { Width = w, Height = h, VertexWidth = vw, VertexHeight = vh, Heights = new int[vw * vh] };
        for (int y = 0; y < vh; y++)
            for (int x = 0; x < vw; x++) m.Heights[y * vw + x] = height?.Invoke(x, y) ?? 0;
        return new MapGeometry(m, (1.5f, 0.001f, 1.2990375f));
    }

    static MapWalkWorld World(MapGeometry g, Func<int, int, bool>? shows = null, Func<int, int, uint>? grid = null,
                              params Aabb[] boxes) =>
        new(g, shows ?? ((_, _) => true), grid ?? ((_, _) => 0u), (_, _) => boxes);

    // the yaw that walks along +x (forward at yaw 0 is −z; a quarter turn to the right is −π/2)
    const float East = -MathF.PI / 2;

    static Walker Walk(Walker walker, IWalkWorld world, float seconds, WalkInput input)
    {
        for (int i = 0, n = (int)MathF.Round(seconds * 60); i < n; i++) walker.Step(world, input, 1f / 60);
        return walker;
    }

    [Fact]
    public void TheWalkerFollowsTheTerrainsHeightsUpAGentleSlope()
    {
        // a slope of 0.25 along x: 375 height units (0.375 units) per vertex step of 1.5 units
        var g = Map((vx, _) => vx * 375);
        var world = World(g);
        var start = g.CellCenter(new MapPos(4, 8));
        var walker = new Walker(start, world);
        Assert.Equal(g.HeightAt(start.X, start.Z), walker.Feet.Y, 3);
        Walk(walker, world, 2f, new WalkInput(new Vector2(0, 1), East));
        Assert.True(walker.Feet.X > start.X + 7, $"walked {walker.Feet.X - start.X} units");
        Assert.True(walker.OnGround);
        Assert.Equal(g.HeightAt(walker.Feet.X, walker.Feet.Z), walker.Feet.Y, 2);
    }

    [Fact]
    public void OnTheSmoothSurfaceTheWalkerStaysFinite()
    {
        // the refined look's surface (the terrain detail's HeightMode), rolling hills
        var g = Map((vx, vy) => 3000 + (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)));
        g.HeightMode = Core.Game.Rendering.Terrain.SurfaceMode.Smooth;
        var world = World(g);
        var walker = new Walker(g.CellCenter(new MapPos(4, 8)), world);
        Walk(walker, world, 2f, new WalkInput(new Vector2(0.3f, 1), East + 0.2f, Sprint: true));
        Assert.True(float.IsFinite(walker.Eye.X) && float.IsFinite(walker.Eye.Y) && float.IsFinite(walker.Eye.Z), $"eye {walker.Eye}");
        Assert.Equal(g.HeightAt(walker.Feet.X, walker.Feet.Z), walker.Feet.Y, 2);
    }

    [Fact]
    public void ACliffSteeperThanTheBodyClimbsIsAWall()
    {
        // flat up to vertex column 32, then a wall of 20 units
        var g = Map((vx, _) => vx > 32 ? 20000 : 0);
        var world = World(g);
        var start = g.CellCenter(new MapPos(6, 8));
        var walker = Walk(new Walker(start, world), world, 3f, new WalkInput(new Vector2(0, 1), East));
        Assert.True(walker.Feet.Y < 1f, $"climbed to {walker.Feet.Y}");
        Assert.True(walker.Feet.X > start.X + 3, "walked up to the wall");
    }

    [Fact]
    public void TheFogOfWarKeepsTheWalkerOutOfUnexploredCells()
    {
        var g = Map();
        // explored: the cells x < 8
        var world = World(g, shows: (x, _) => x < 8);
        var start = g.CellCenter(new MapPos(5, 8));
        var walker = Walk(new Walker(start, world), world, 5f, new WalkInput(new Vector2(0, 1), East));
        Assert.True(walker.Feet.X > start.X + 6, "walked to the fog's edge");
        Assert.True(g.CellAt(walker.Feet.X, walker.Feet.Z) is { X: < 8 }, $"entered cell {g.CellAt(walker.Feet.X, walker.Feet.Z)}");
        Assert.False(world.MayEnter(g.CellCenter(new MapPos(9, 8)).X, g.CellCenter(new MapPos(9, 8)).Z));
    }

    [Fact]
    public void AJumpRisesAndLandsOnTheGround()
    {
        var g = Map();
        var world = World(g);
        var walker = new Walker(g.CellCenter(new MapPos(8, 8)), world);
        walker.Step(world, new WalkInput(Vector2.Zero, 0, Jump: true), 1f / 60);
        Assert.False(walker.OnGround);
        float top = 0;
        for (int i = 0; i < 30; i++)
        {
            walker.Step(world, new WalkInput(Vector2.Zero, 0), 1f / 60);
            top = MathF.Max(top, walker.Feet.Y);
        }
        Assert.InRange(top, 0.6f, 1.2f);
        Walk(walker, world, 1f, new WalkInput(Vector2.Zero, 0));
        Assert.True(walker.OnGround);
        Assert.Equal(0, walker.Feet.Y, 3);
    }

    [Fact]
    public void SprintingIsFasterThanWalking()
    {
        var g = Map();
        var world = World(g);
        var start = g.CellCenter(new MapPos(3, 8));
        float walked = Walk(new Walker(start, world), world, 1f, new WalkInput(new Vector2(0, 1), East)).Feet.X - start.X;
        float sprinted = Walk(new Walker(start, world), world, 1f, new WalkInput(new Vector2(0, 1), East, Sprint: true)).Feet.X - start.X;
        Assert.Equal(Walker.WalkSpeed, walked, 1);
        Assert.Equal(Walker.SprintSpeed, sprinted, 1);
    }

    [Fact]
    public void InDeepWaterTheWalkerSwimsAtTheSurfaceAndDivesBelowIt()
    {
        // a sea 5 units deep (the water plane is at −0.1)
        var g = Map((_, _) => -5000);
        var world = World(g);
        var walker = new Walker(g.CellCenter(new MapPos(8, 8)), world);
        Assert.True(walker.Swimming);
        Assert.Equal(Walker.FloatLevel(world), walker.Feet.Y, 3);
        Assert.True(walker.Eye.Y > g.WaterY, "the head is above the water");
        Walk(walker, world, 1f, new WalkInput(Vector2.Zero, 0, Dive: true));
        Assert.True(walker.Eye.Y < g.WaterY - 1, $"dived to eye {walker.Eye.Y}");
        Walk(walker, world, 10f, new WalkInput(Vector2.Zero, 0, Dive: true));
        Assert.Equal(-5f, walker.Feet.Y, 2);
        // let go: the body rises back to the surface
        Walk(walker, world, 5f, new WalkInput(Vector2.Zero, 0));
        Assert.Equal(Walker.FloatLevel(world), walker.Feet.Y, 3);
        Assert.True(walker.Swimming);
    }

    [Fact]
    public void ShallowWaterIsWadedNotSwum()
    {
        // half a unit of water: the body walks on the bed
        var g = Map((_, _) => -600);
        var world = World(g);
        var walker = Walk(new Walker(g.CellCenter(new MapPos(8, 8)), world), world, 0.5f, new WalkInput(new Vector2(0, 1), East));
        Assert.False(walker.Swimming);
        Assert.True(walker.OnGround);
        Assert.Equal(-0.6f, walker.Feet.Y, 2);
    }

    [Fact]
    public void ABuildingsBoxAndABlockedCellsPostStopTheWalker()
    {
        var g = Map();
        var start = g.CellCenter(new MapPos(4, 8));
        // a house 4 units east of the start, 3 units wide and 5 tall
        var house = new Aabb(new Vector3(start.X + 4, 0, start.Z - 1.5f), new Vector3(3, 5, 3));
        var world = World(g, boxes: house);
        var walker = Walk(new Walker(start, world), world, 3f, new WalkInput(new Vector2(0, 1), East));
        Assert.InRange(walker.Feet.X, start.X + 3, house.Position.X - Walker.Radius + 0.01f);
        // a tree on the cell east of the start: the body stops before its post
        var tree = new MapPos(5, 8);
        var trees = World(g, grid: (x, y) => x == tree.X && y == tree.Y ? GridBits.Blocked : 0u);
        var post = g.CellCenter(tree);
        var w2 = Walk(new Walker(start, trees), trees, 3f, new WalkInput(new Vector2(0, 1), East));
        Assert.True(post.X - w2.Feet.X >= Walker.Radius + MapWalkWorld.PostRadius - 0.01f, $"stood {post.X - w2.Feet.X} before the post");
        // a blocked water cell is no post (swimming over it)
        var sea = World(g, grid: (_, _) => GridBits.Blocked | GridBits.Water);
        Assert.False(sea.Blocked(post, Walker.Radius, Walker.BodyHeight));
    }

    [Fact]
    public void TheFirstPersonEntersBesideTheBuildingInView()
    {
        var g = Map();
        var at = g.CellCenter(new MapPos(8, 8));
        var house = new Aabb(at - new Vector3(3, 0, 3), new Vector3(6, 5, 6));
        var world = World(g, boxes: house);
        var free = Walker.FreePlaceNear(world, at);
        Assert.NotNull(free);
        Assert.False(world.Blocked(free.Value, Walker.Radius, Walker.BodyHeight));
        Assert.InRange(new Vector2(free.Value.X - at.X, free.Value.Z - at.Z).Length(), 3, 5);
        // nothing explored: no place
        Assert.Null(Walker.FreePlaceNear(World(g, shows: (_, _) => false), at));
    }

    [Fact]
    public void TheWalkerKeepsInsideTheMap()
    {
        var g = Map();
        var world = World(g);
        var walker = Walk(new Walker(g.CellCenter(new MapPos(14, 8)), world), world, 10f, new WalkInput(new Vector2(0, 1), East));
        Assert.True(walker.Feet.X <= g.Extent.X1 - MapWalkWorld.EdgeMargin);
    }

    [Fact]
    public void TheStrongestCursorRequestWinsAndTheLastGoneGivesThePointerBack()
    {
        var applied = new List<CursorState>();
        var cursor = new CursorRequests(applied.Add);
        var hud = cursor.Ask("core.game.hud.toggle", CursorState.Hidden);
        var look = cursor.Ask("core.game.camera.look", CursorState.Hidden);
        var mod = cursor.Ask("firstperson", CursorState.Captured);
        Assert.Equal(CursorState.Captured, cursor.Current);
        // the camera's look-around ends while the HUD is hidden: the pointer stays as the others ask
        look.Dispose();
        mod.Dispose();
        Assert.Equal(CursorState.Hidden, cursor.Current);
        hud.Dispose();
        hud.Dispose();
        Assert.Equal(CursorState.Visible, cursor.Current);
        Assert.Equal(new[] { CursorState.Hidden, CursorState.Captured, CursorState.Hidden, CursorState.Visible }, applied);
        Assert.Empty(cursor.Standing);
    }
}
