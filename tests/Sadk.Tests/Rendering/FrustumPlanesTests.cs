using Godot;
using Sadk.Presentation.Rendering;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The kept frustum planes of the per-frame visibility tests (<see cref="FrustumPlanes"/>): a camera gives six, and the kept
/// array follows any count, larger or smaller, without limiting it.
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
}
