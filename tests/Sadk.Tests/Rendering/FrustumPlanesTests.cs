using Godot;
using Sadk.Presentation.Rendering;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The kept frustum planes of the per-frame visibility tests (<see cref="FrustumPlanes"/>): a camera gives six, and the kept
/// array follows any count, larger or smaller, without limiting it. The planes computed from a camera's projection and
/// transform (<see cref="FrustumPlanes.ProjectionPlanes"/>, Godot's <c>Projection::get_projection_planes</c>) face out and
/// move with the camera.
/// </summary>
public sealed class FrustumPlanesTests
{
    [Fact]
    public void TheKeptPlanesFollowAnyCount()
    {
        var frustum = new FrustumPlanes();
        Assert.Equal(0, frustum.Planes.Length);
        var six = frustum.Reserve(6);
        for (int i = 0; i < six.Length; i++) six[i] = new Plane(Vector3.Up, i);
        Assert.Equal(6, frustum.Planes.Length);
        // more than a camera's six: the array grows, no plane is dropped
        var many = frustum.Reserve(40);
        for (int i = 0; i < many.Length; i++) many[i] = new Plane(Vector3.Right, i);
        Assert.Equal(40, frustum.Planes.Length);
        Assert.Equal(39f, frustum.Planes[39].D);
        // fewer again: the count follows
        Assert.Equal(2, frustum.Reserve(2).Length);
        Assert.Equal(2, frustum.Planes.Length);
    }

    [Fact]
    public void ABoxOutsideOnePlaneIsOutOfView()
    {
        // a frustum of one plane x <= 0 (Godot planes point outward), read as a span
        var frustum = new FrustumPlanes();
        frustum.Reserve(1)[0] = new Plane(Vector3.Right, 0f);
        Assert.True(MirrorRequests.InFrustum(frustum.Planes, new Aabb(new Vector3(-2, 0, 0), Vector3.One)));
        Assert.True(MirrorRequests.InFrustum(frustum.Planes, new Aabb(new Vector3(-0.5f, 0, 0), Vector3.One)));
        Assert.False(MirrorRequests.InFrustum(frustum.Planes, new Aabb(new Vector3(0.5f, 0, 0), Vector3.One)));
    }

    // a perspective camera's planes, near 0.5 and far 100 (Godot's order: near, far, left, top, right, bottom)
    static Plane[] PlanesOf(Transform3D transform)
    {
        var planes = new Plane[6];
        FrustumPlanes.ProjectionPlanes(Projection.CreatePerspective(60, 16f / 9f, 0.5f, 100f, flipFov: false), transform, planes);
        return planes;
    }

    [Fact]
    public void AProjectionsPlanesFaceOutAsGodotsDo()
    {
        var planes = PlanesOf(Transform3D.Identity);
        // the camera looks down -Z: the near plane faces back (+Z) at z = -0.5, the far plane ahead (-Z) at z = -100
        Assert.True(planes[0].Normal.IsEqualApprox(Vector3.Back));
        Assert.Equal(-0.5, planes[0].D, 1e-4);
        Assert.True(planes[1].Normal.IsEqualApprox(Vector3.Forward));
        Assert.Equal(100, planes[1].D, 1e-2);
        // the side planes pass through the eye, left faces -X, top +Y, right +X, bottom -Y
        Assert.True(planes[2].Normal.X < 0 && planes[3].Normal.Y > 0 && planes[4].Normal.X > 0 && planes[5].Normal.Y < 0);
        for (int i = 2; i < 6; i++) Assert.Equal(0, planes[i].D, 1e-5);
        // a point ahead is inside every plane, one behind the eye or beyond the far plane is not
        Assert.All(planes, p => Assert.True(p.DistanceTo(new Vector3(0, 0, -10)) < 0));
        Assert.Contains(planes, p => p.DistanceTo(new Vector3(0, 0, 1)) > 0);
        Assert.Contains(planes, p => p.DistanceTo(new Vector3(0, 0, -101)) > 0);
        Assert.Contains(planes, p => p.DistanceTo(new Vector3(-50, 0, -10)) > 0);
    }

    [Fact]
    public void AProjectionsPlanesMoveWithTheCamera()
    {
        var camera = new Transform3D(new Basis(Vector3.Up, 0.7f) * new Basis(Vector3.Right, -0.4f), new Vector3(12, 30, -5));
        var moved = PlanesOf(camera);
        var still = PlanesOf(Transform3D.Identity);
        // a point's distance to each plane is the same seen from the moved camera as from the still one
        foreach (var local in new[] { new Vector3(0, 0, -10), new Vector3(3, -2, -40), new Vector3(-60, 5, -20), new Vector3(0, 0, 4) })
            for (int i = 0; i < 6; i++)
                Assert.Equal(still[i].DistanceTo(local), moved[i].DistanceTo(camera * local), 1e-3);
    }
}
