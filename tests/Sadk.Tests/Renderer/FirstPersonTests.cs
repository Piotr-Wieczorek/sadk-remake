using Core.Game.Rendering;
using FirstPersonMod;
using Godot;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The movement rules of the first-person mod (<c>src/Mods/FirstPerson</c>, <see cref="Walker"/>) on a map's geometry (<see cref="MapWalkWorld"/>), and the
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

    static MapWalkWorld World(MapGeometry g, Func<int, int, bool>? shows = null, Post[]? posts = null, params Aabb[] boxes)
    {
        var index = new PostIndex();
        index.Fill(posts ?? Array.Empty<Post>());
        return new(g, shows ?? ((_, _) => true), (p, d) => index.Near(p, d), MapWalkWorld.Boxes(boxes));
    }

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
    public void ABuildingsBoxAndATreesTrunkStopTheWalker()
    {
        var g = Map();
        var start = g.CellCenter(new MapPos(4, 8));
        // a house 4 units east of the start, 3 units wide and 5 tall
        var house = new Aabb(new Vector3(start.X + 4, 0, start.Z - 1.5f), new Vector3(3, 5, 3));
        var world = World(g, boxes: house);
        var walker = Walk(new Walker(start, world), world, 3f, new WalkInput(new Vector2(0, 1), East));
        Assert.InRange(walker.Feet.X, start.X + 3, house.Position.X - Walker.Radius + 0.01f);
        // a tree 5 units east of the start, its crown 5 units wide and 8 tall: the body stops before its trunk
        var crown = new Aabb(new Vector3(-2.5f, 0, -2.5f), new Vector3(5, 8, 5));
        var tree = Post.Of(SolidShape.Trunk, new Transform3D(Basis.Identity, start + new Vector3(5, 0, 0)), crown)!.Value;
        Assert.Equal(Post.TrunkShare * 5, tree.Radius, 3);
        Assert.Equal(8f, tree.Top, 3);
        var trees = World(g, posts: new[] { tree });
        var w2 = Walk(new Walker(start, trees), trees, 3f, new WalkInput(new Vector2(0, 1), East));
        Assert.True(tree.X - w2.Feet.X >= Walker.Radius + tree.Radius - 0.01f, $"stood {tree.X - w2.Feet.X} before the trunk");
        Assert.True(tree.X - w2.Feet.X < 1.5f, "walked under the crown up to the trunk");
        // a block takes its footprint and is stood on; a trunk is not
        var stone = Post.Of(SolidShape.Block, Transform3D.Identity, new Aabb(new Vector3(-1, 0, -1), new Vector3(2, 1, 2)))!.Value;
        Assert.Equal(Post.BlockShare * 2, stone.Radius, 3);
        Assert.True(stone.Standable);
        Assert.False(tree.Standable);
    }

    [Fact]
    public void TheSolidsDataNamesKindsAndElementsAndTheFirstMatchDecides()
    {
        var rules = SolidRules.Parse(System.Xml.Linq.XDocument.Parse(
            "<Solids><Trunk kind='mapobject.tree'/><Trunk element='DeadTree*'/><Block element='ice_*'/><Block element='Chest'/>"
            + "<Block kind='mapobject.tree' element='never'/><Wall element='x'/><Block/></Solids>"));
        Assert.Equal(5, rules.Count);
        Assert.Equal(SolidShape.Trunk, rules.ShapeOf("mapobject.tree", "tree_18"));
        Assert.Equal(SolidShape.Trunk, rules.ShapeOf("mapobject.plain", "deadtree02"));
        Assert.Equal(SolidShape.Block, rules.ShapeOf("mapobject.plain", "ice_01static"));
        Assert.Equal(SolidShape.Block, rules.ShapeOf("mapobject.plain", "Chest"));
        Assert.Null(rules.ShapeOf("mapobject.plain", "OpenChest"));
        Assert.Null(rules.ShapeOf("mapobject.plain", "Fern01"));
        Assert.Equal(0, SolidRules.Parse(null).Count);
    }

    [Fact]
    public void TheWalkerStepsOntoALowBlockAndJumpsOntoAHighOne()
    {
        var g = Map();
        var start = g.CellCenter(new MapPos(4, 8));
        // a chest 0.4 high 3 units east, a rock 1.0 high 3 units west
        var chest = new Post(start.X + 3, start.Z, 1f, 0, 0.4f, true);
        var rock = new Post(start.X - 3, start.Z, 1f, 0, 1.0f, true);
        var world = World(g, posts: new[] { chest, rock });
        var walker = Walk(new Walker(start, world), world, 0.6f, new WalkInput(new Vector2(0, 1), East));
        Assert.Equal(0.4f, walker.Feet.Y, 3);
        Assert.True(walker.OnGround);
        // off its far side and down again
        Walk(walker, world, 1f, new WalkInput(new Vector2(0, 1), East));
        Assert.Equal(0f, walker.Feet.Y, 3);
        // the rock stops a walk, a jump lands on it
        const float West = MathF.PI / 2;
        var climber = Walk(new Walker(start, world), world, 1f, new WalkInput(new Vector2(0, 1), West));
        Assert.True(climber.Feet.X >= rock.X + rock.Radius + Walker.Radius - 0.01f, "walked into the rock");
        Assert.Equal(0f, climber.Feet.Y, 3);
        climber.Step(world, new WalkInput(Vector2.Zero, West, Jump: true), 1f / 60);
        Walk(climber, world, 0.5f, new WalkInput(new Vector2(0, 1), West));
        Walk(climber, world, 0.5f, new WalkInput(Vector2.Zero, West));
        Assert.Equal(1.0f, climber.Feet.Y, 3);
        Assert.True(climber.OnGround);
    }

    [Fact]
    public void AnIceFloeIsStoodOnOverDeepWater()
    {
        // a sea 5 units deep, an ice floe whose top is 0.2 above the water
        var g = Map((_, _) => -5000);
        var at = g.CellCenter(new MapPos(8, 8));
        var floe = new Post(at.X, at.Z, 3f, g.WaterY - 0.5f, g.WaterY + 0.2f, true);
        var world = World(g, posts: new[] { floe });
        var walker = new Walker(at + new Vector3(0, 5, 0), world);
        Walk(walker, world, 1f, new WalkInput(Vector2.Zero, 0));
        Assert.False(walker.Swimming);
        Assert.True(walker.OnGround);
        Assert.Equal(g.WaterY + 0.2f, walker.Feet.Y, 3);
    }

    [Fact]
    public void TheWalkerFliesOverATreeAndLandsWhereItSinks()
    {
        var g = Map();
        var start = g.CellCenter(new MapPos(4, 8));
        var crown = new Aabb(new Vector3(-2.5f, 0, -2.5f), new Vector3(5, 8, 5));
        var tree = Post.Of(SolidShape.Trunk, new Transform3D(Basis.Identity, start + new Vector3(5, 0, 0)), crown)!.Value;
        var world = World(g, posts: new[] { tree });
        var walker = new Walker(start, world) { Flying = true };
        Assert.False(walker.OnGround);
        // up for 2 seconds: no gravity pulls it back
        Walk(walker, world, 2f, new WalkInput(Vector2.Zero, 0, Jump: true));
        Assert.Equal(2 * Walker.FlyClimbSpeed, walker.Feet.Y, 1);
        Walk(walker, world, 1f, new WalkInput(Vector2.Zero, 0));
        Assert.Equal(2 * Walker.FlyClimbSpeed, walker.Feet.Y, 1);
        // across, above the tree's top: past it, at the flying speed
        Walk(walker, world, 1f, new WalkInput(new Vector2(0, 1), East));
        Assert.Equal(start.X + Walker.FlySpeed, walker.Feet.X, 1);
        // down: it lands on the ground and walks again
        Walk(walker, world, 3f, new WalkInput(Vector2.Zero, 0, Dive: true));
        Assert.False(walker.Flying);
        Assert.True(walker.OnGround);
        Assert.Equal(0, walker.Feet.Y, 3);
        // flying low it meets the trunk as a walker does
        var low = new Walker(start, world) { Flying = true };
        Walk(low, world, 2f, new WalkInput(new Vector2(0, 1), East));
        Assert.True(tree.X - low.Feet.X >= Walker.Radius + tree.Radius - 0.01f, "flew through the trunk");
        // over deep water a sinking flight ends swimming, and it never flies above its ceiling
        var sea = World(Map((_, _) => -5000));
        var swimmer = new Walker(g.CellCenter(new MapPos(8, 8)), sea) { Flying = true };
        Walk(swimmer, sea, 1f, new WalkInput(Vector2.Zero, 0, Dive: true));
        Assert.True(swimmer.Swimming);
        var high = new Walker(start, world) { Flying = true };
        Walk(high, world, 20f, new WalkInput(Vector2.Zero, 0, Jump: true, Sprint: true));
        Assert.Equal(Walker.FlyCeiling, high.Feet.Y, 2);
    }

    [Fact]
    public void ThePostIndexFindsThePostsNearAPoint()
    {
        var index = new PostIndex();
        index.Fill(new[] { new Post(0, 0, 0.3f, 0, 5), new Post(5, 0, 0.3f, 0, 5), new Post(-13, 7, 0.3f, 0, 5) });
        Assert.Equal(3, index.Count);
        Assert.Single(index.Near(new Vector3(0.5f, 0, 0), 2));
        Assert.Equal(2, index.Near(new Vector3(2.5f, 0, 0), 3).Count);
        Assert.Single(index.Near(new Vector3(-12, 0, 6), 2));
        index.Fill(Array.Empty<Post>());
        Assert.Empty(index.Near(Vector3.Zero, 100));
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
