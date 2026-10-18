using Core.Game.Rendering.LivingMap;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A felled tree (<see cref="TreeFall"/>): <c>TreeInstance::StartFalling</c> S 006dd050, <c>SetFallAxis</c> S 006dcfd0,
/// <c>UpdateFalling</c> S 006dcd40 and <c>UpdateAnimation</c> S 006dcb10 with <c>Matrix44::RotationAxis</c> S 006e8fa0.
/// </summary>
public sealed class TreeFallTests
{
    // graphics.xml <Animations globalSpeed="1.8">, g_AnimTimeScale S 00884a6c
    const float GlobalSpeed = 1.8f;

    [Fact]
    public void TheOriginalsAxisTurnIsGodotsRightHandedTurnForAUnitAxis()
    {
        foreach (var axis in new[] { Vector3.Right, Vector3.Back, new Vector3(0.6f, 0, -0.8f), new Vector3(1, 2, 3).Normalized() })
            foreach (float angle in new[] { 0.3f, 1.2f, -2f })
                Assert.True(TreeFall.Turn(axis, angle).IsEqualApprox(new Basis(axis, angle)), $"{axis} {angle}");
        // about the original's +x (Godot +x) by π/2 its row vector (0, 1, 0) becomes row 1 of the matrix, (0, 0, -1), Godot's +z
        var up = TreeFall.Turn(Vector3.Right, MathF.PI / 2) * Vector3.Up;
        Assert.True(up.IsEqualApprox(new Vector3(0, 0, 1)), up.ToString());
    }

    [Fact]
    public void TheFallSpeedsUpByTwelveTenthsAndEndsPastAQuarterTurn()
    {
        var fall = TreeFall.Start(Transform3D.Identity, Vector3.Right, GlobalSpeed)!.Value;
        // (π/2) / (1.8 · 20)
        Assert.Equal(1.5707964f / 36f, fall.Speed);
        float speed = fall.Speed, angle = 0;
        int ticks = 0;
        var angles = new List<float>();
        while (!fall.Fallen)
        {
            Assert.True(fall.Tick(10f));
            ticks++;
            float before = angle;
            angle += speed / 10f;
            speed *= 1.2f;
            Assert.Equal(angle, fall.Angle);
            Assert.Equal(before, fall.Previous);
            angles.Add(fall.Drawn);
            Assert.True(ticks < 100);
        }
        // 24 ticks (2.4 s at the shipped speed); it lies at the angle of the 23rd, about 81.6°
        Assert.Equal(24, ticks);
        Assert.True(fall.Angle >= MathF.PI / 2 && fall.Previous < MathF.PI / 2);
        Assert.Equal(fall.Previous, fall.Drawn);
        Assert.Equal(1.4235f, fall.Drawn, 3);
        Assert.False(fall.Tick(10f));
    }

    [Fact]
    public void TheTreeFallsAcrossTheLineFromTheWorkerAboutItsOwnFoot()
    {
        // a tree turned by its placement yaw, the worker west of it: the direction handed is +x (away from him)
        var placed = new Transform3D(new Basis(Vector3.Up, 0.7f), new Vector3(5, 2, -3));
        var fall = TreeFall.Start(placed, new Vector3(2, 0, 0), GlobalSpeed)!.Value;
        // the axis in the model space, the direction turned back by the placement
        Assert.True((placed.Basis * fall.Axis).IsEqualApprox(Vector3.Right));
        while (!fall.Fallen) fall.Tick(10f);
        var t = fall.Transform;
        Assert.Equal(placed.Origin, t.Origin);
        // the top leans to Godot's +z, across the line along x, never along it
        var top = t.Basis * Vector3.Up;
        Assert.Equal(0f, top.X, 5);
        Assert.True(top.Z > 0.98f, top.ToString());
        Assert.Equal(MathF.Cos(fall.Drawn), top.Y, 5);
    }

    [Fact]
    public void AScaledTreesAxisIsNotNormalisedAgain()
    {
        // SetFallAxis turns the unit direction by the inverse base matrix only: a model scaled 1.25 gets an axis 0.8 long
        var placed = new Transform3D(Basis.FromScale(new Vector3(1.25f, 1.25f, 1.25f)), Vector3.Zero);
        var fall = TreeFall.Start(placed, Vector3.Back, GlobalSpeed)!.Value;
        Assert.Equal(0.8f, fall.Axis.Length(), 5);
        Assert.Null(TreeFall.Start(placed, Vector3.Zero, GlobalSpeed));
    }
}
