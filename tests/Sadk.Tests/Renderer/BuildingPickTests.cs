using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A building's own ray test after its box (<c>Pick_MapObjectAtScreenPos</c> S 0068c920 → vtable slot 9,
/// <c>S2CG::Building::Render</c> S 006aae60 → <c>PickMesh::IntersectRay</c> S 0076ff90): a ray through the box beside the
/// model does not pick the building, so a flag or a building space next to it keeps the click (sadk-resurrected
/// docs/sim/ingame-ui.md §3.5).
/// </summary>
public sealed class BuildingPickTests
{
    // a 2 × 6 × 2 column on the origin (12 triangles), the shape of a tower whose box a turn widens
    static BuildingPickMesh Column()
    {
        var p = new[]
        {
            new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1),
            new Vector3(-1, 6, -1), new Vector3(1, 6, -1), new Vector3(1, 6, 1), new Vector3(-1, 6, 1),
        };
        int[] i =
        {
            0, 1, 2, 0, 2, 3, // bottom
            4, 6, 5, 4, 7, 6, // top
            0, 4, 5, 0, 5, 1, // z = −1
            1, 5, 6, 1, 6, 2, // x = 1
            2, 6, 7, 2, 7, 3, // z = 1
            3, 7, 4, 3, 4, 0, // x = −1
        };
        return new BuildingPickMesh { Positions = p, Indices = i };
    }

    static readonly Vector3 Down = new Vector3(0, -1, 0);

    [Fact]
    public void The_nearest_hit_is_the_distance_to_the_wall_in_front_within_the_reach()
    {
        // the column turned and moved: a level ray from 3 units west of its centre meets its west wall 2 units on
        var m = Column();
        var world = new Transform3D(Basis.Identity, new Vector3(100, 5, -40));
        var from = new Vector3(97, 7, -40);
        Assert.Equal(2f, m.NearestHit(from, Vector3.Right, world, null, -1, 10f)!.Value, 4);
        Assert.Null(m.NearestHit(from, Vector3.Right, world, null, -1, 1.5f));        // beyond the reach
        Assert.Null(m.NearestHit(from, Vector3.Left, world, null, -1, 10f));          // behind the ray
        Assert.Null(m.NearestHit(from + new Vector3(0, 10, 0), Vector3.Right, world, null, -1, 10f)); // above it
        // turned by 45 degrees the wall in front is the corner at √2 from the centre
        var turned = new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 4), new Vector3(100, 5, -40));
        Assert.Equal(3f - MathF.Sqrt(2), m.NearestHit(from, Vector3.Right, turned, null, -1, 10f)!.Value, 3);
    }

    [Fact]
    public void The_model_encloses_a_point_inside_it_and_not_one_beside_or_under_it()
    {
        var m = Column();
        var world = new Transform3D(new Basis(Vector3.Up, 0.4f), new Vector3(100, 5, -40));
        Assert.True(m.Encloses(new Vector3(100.3f, 8, -39.8f), world, null, -1, 20f));
        Assert.False(m.Encloses(new Vector3(102.5f, 8, -40), world, null, -1, 20f));    // beside it: a way out
        Assert.False(m.Encloses(new Vector3(100, 2, -40), world, null, -1, 20f));       // under it: below its bottom
        Assert.False(m.Encloses(new Vector3(100.3f, 8, -39.8f), world, null, -1, 0.5f)); // the walls beyond the reach
    }

    [Fact]
    public void A_ray_through_the_model_hits_and_one_beside_it_misses()
    {
        var m = Column();
        var world = new Transform3D(new Basis(Vector3.Up, -Mathf.DegToRad(-30)), new Vector3(100, 5, -40));
        Assert.True(m.IntersectRay(new Vector3(100, 50, -40), Down, world, null, -1));
        // inside the turned box's enclosing box, outside the column
        Assert.False(m.IntersectRay(new Vector3(101.3f, 50, -38.7f), Down, world, null, -1));
        var box = world * new Aabb(new Vector3(-1, 0, -1), new Vector3(2, 6, 2));
        Assert.True(WorldPicks.RayHitsBox(new Vector3(101.3f, 50, -38.7f), Down, box));
    }

    [Fact]
    public void Only_the_first_triangles_count_when_a_count_is_given()
    {
        var m = Column();
        // a horizontal ray through the side x = 1 only (triangles 6 and 7)
        var origin = new Vector3(5, 3, 0);
        var left = new Vector3(-1, 0, 0);
        Assert.True(m.IntersectRay(origin, left, Transform3D.Identity, null, -1));
        // the first four triangles (bottom and top) are not crossed by it: Ray::IntersectTriangle does not test the distance,
        // so the side x = −1 (triangles 10, 11) would count too, but it lies beyond triangle 6
        Assert.False(m.IntersectRay(origin, left, Transform3D.Identity, null, 4));
        Assert.True(m.IntersectRay(origin, left, Transform3D.Identity, null, 8));
    }

    [Fact]
    public void The_construction_plane_keeps_what_reaches_below_it_with_the_ground_height_added()
    {
        var m = Column();
        // at progress 0.45 the cut stands at (6 − 0.1) · 0.45 / 0.9 = 2.95 above the base; the original adds the building's ground
        // height (here 5) and tests the model-space vertices: the whole column reaches below 7.95, so every side counts
        var plane = BuildingPickMesh.ConstructionPlane(5, 6, 0.45f);
        Assert.Equal(7.95f, plane.D, 4);
        var sideRay = (new Vector3(5, 105, -40), new Vector3(-1, 0, 0));
        var world = new Transform3D(Basis.Identity, new Vector3(100, 100, -40));
        Assert.True(m.IntersectRay(sideRay.Item1, sideRay.Item2, world, plane, -1));
        // on flat ground at height 0 the plane is at 2.95: the top (both vertices rows at 6) is behind it and skipped, the sides
        // still reach below it
        var low = BuildingPickMesh.ConstructionPlane(0, 6, 0.45f);
        Assert.True(BuildingPickMesh.Behind(low, new Vector3(-1, 6, -1), new Vector3(1, 6, 1), new Vector3(1, 6, -1)));
        Assert.False(BuildingPickMesh.Behind(low, new Vector3(-1, 0, -1), new Vector3(-1, 6, -1), new Vector3(1, 6, -1)));
        // a triangle on the plane counts as behind it (ClassifyTriangle returns 2 when no vertex is in front)
        Assert.True(BuildingPickMesh.Behind(new PickPlane(new Vector3(0, -1, 0), 6), new Vector3(-1, 6, -1), new Vector3(1, 6, 1), new Vector3(1, 6, -1)));
        // a ray straight down onto the top of the column at ground 0, progress 0.45: the top is skipped, the bottom (y = 0) is
        // crossed, as the line is not limited by the distance
        Assert.True(m.IntersectRay(new Vector3(0, 50, 0), Down, Transform3D.Identity, low, -1));
    }

    [Fact]
    public void An_object_whose_box_is_hit_but_whose_own_test_fails_lets_the_walk_go_on()
    {
        var list = new MapObjectPickList();
        list.Apply(new BuildingAdded(new EntityId(1), null, 0, new MapPos(1, 1), default, AddReason.Placed, null, new MapPos(2, 1), 0, 0));
        list.Apply(new BuildingAdded(new EntityId(2), null, 0, new MapPos(2, 2), default, AddReason.Placed, null, new MapPos(3, 2), 0, 0));
        var box = new Aabb(new Vector3(-1, -1, -1), new Vector3(2, 2, 2));
        var hit = WorldPicks.MapObject(list, _ => box, e => e.Id.Value == 2, new Vector3(0, 10, 0), Down);
        Assert.Equal(2, hit?.Id.Value);
        Assert.Null(WorldPicks.MapObject(list, _ => box, _ => false, new Vector3(0, 10, 0), Down));
    }
}
