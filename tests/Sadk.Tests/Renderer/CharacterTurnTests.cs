using Core.Game.Rendering.Characters;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The turning of the figures (<see cref="CharacterTurn"/>): <c>CharacterMovement::UpdateFacing</c> S 006c48c0 with
/// <c>WrapYaw</c> S 006c4a40 (= <c>Animal::StepHeading</c> S 006cde40 / <c>NormalizeTargetHeading</c> S 006cdee0,
/// <c>Ship::StepYawTowardTarget</c> S 006a4eb0 / <c>NormalizeYawAngles</c> S 006a4f50), the hex direction yaws of
/// <c>Map_GetHexDirectionYawDegrees</c> S 00687000 and <c>Math_YawFromDirection</c> S 006eece0 as
/// <c>FaceTowards</c> S 006c4b50 uses it.
/// </summary>
public sealed class CharacterTurnTests
{
    static CharacterTurn Run(CharacterTurn t, int ticks, List<float>? yaws = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            t.Wrap();
            t.Update();
            yaws?.Add(t.Current);
        }
        return t;
    }

    [Fact]
    public void TheYawTurnsAtMostTheOriginalsStepPerTickAndStopsOnTheTarget()
    {
        var t = CharacterTurn.At(0f);
        t.Target = 1f;
        var yaws = new List<float>();
        t = Run(t, 4, yaws);
        // 0.43982297, 0.87964594, then the target (0.43982297 × 3 would pass it)
        Assert.Equal(new[] { 0.43982297f, 0.43982297f + 0.43982297f, 1f, 1f }, yaws);
        Assert.Equal(1f, t.Previous);
        Assert.True(t.Holds);
        // the interpolated pair of a turning tick spans one step
        var u = CharacterTurn.At(0f);
        u.Target = -2f;
        u.Wrap();
        Assert.True(u.Update());
        Assert.Equal(0f, u.Previous);
        Assert.Equal(-CharacterTurn.Step, u.Current);
    }

    [Fact]
    public void TheWrapTakesTheShorterWayAcrossPi()
    {
        // from 3.0 to -3.0: the target becomes -3 + 2π (0.28 rad ahead), not 6 rad back
        var t = CharacterTurn.At(3f);
        t.Target = -3f;
        t.Wrap();
        Assert.Equal(-3f + 6.2831855f, t.Target);
        t = Run(t, 1);
        Assert.Equal(-3f + 6.2831855f, t.Current);
        // both above π: all four values a full turn back
        t.Wrap();
        Assert.Equal(-3f + 6.2831855f - 6.2831855f, t.Yaw);
        Assert.Equal(t.Yaw, t.Target);
        Assert.Equal(t.Yaw, t.Current);
        // exactly π apart: no wrap, the sign of the difference decides (from 0 to -π turns negative)
        var h = CharacterTurn.At(0f);
        h.Target = -3.1415927f;
        h.Wrap();
        Assert.Equal(-3.1415927f, h.Target);
        h.Update();
        Assert.Equal(-CharacterTurn.Step, h.Current);
    }

    [Fact]
    public void ASnapTakesTheTargetAtOnceWithoutTurningOverTheTick()
    {
        var t = CharacterTurn.At(0f);
        t.Target = 2.5f;
        t.Snap = true;
        Assert.True(t.Update());
        Assert.Equal(2.5f, t.Previous);
        Assert.Equal(2.5f, t.Current);
        Assert.False(t.Snap);
        Assert.True(t.Holds);
    }

    [Fact]
    public void ATargetThatIsNotANumberTurnsTheYawDownEveryTickAsInTheOriginal()
    {
        var t = CharacterTurn.At(0f);
        t.Target = float.NaN;
        t.Update();
        t.Update();
        Assert.Equal(-2 * CharacterTurn.Step, t.Current, 6);
    }

    [Fact]
    public void TheHexDirectionsYawsAreTheOriginalsTable()
    {
        float[] degrees = { 90, 150, -150, -90, -30, 30 };
        for (int d = 0; d < 6; d++) Assert.Equal((float)(degrees[d] * (double)0.017453292f), CharacterTurn.HexYaw(d));
        Assert.Equal(0f, CharacterTurn.HexYaw(8));
        // direction 0 is +x (east); direction 1 (to the row above, the original's −z) faces Godot's +z: (sin 150°, 0, −cos 150°)
        Assert.True(CharacterPose.Forward(CharacterTurn.HexYaw(0)).IsEqualApprox(new Vector3(1, 0, 0)));
        var f1 = CharacterPose.Forward(CharacterTurn.HexYaw(1));
        Assert.Equal(0.5f, f1.X, 5);
        Assert.Equal(MathF.Sqrt(3) / 2, f1.Z, 5);
    }

    [Fact]
    public void FaceTowardsUsesTheOriginalsYawFromDirection()
    {
        // within acos 0.99 (8.1°) of +z (Godot −z) the yaw is 0, of −z it is −π
        Assert.Equal(0f, CharacterTurn.Towards(Vector3.Zero, new Vector3(0.1f, 0, -1f)));
        Assert.Equal(-3.1415927f, CharacterTurn.Towards(Vector3.Zero, new Vector3(-0.1f, 0, 1f)));
        // east: +π/2; west: −π/2
        Assert.Equal(MathF.PI / 2, CharacterTurn.Towards(Vector3.Zero, new Vector3(1, 0, 0))!.Value, 5);
        Assert.Equal(-MathF.PI / 2, CharacterTurn.Towards(Vector3.Zero, new Vector3(-1, 0, 0))!.Value, 5);
        // the 3D direction: a point up the slope turns the yaw away from the axis (acos of the z part of the unit vector)
        float flat = CharacterTurn.Towards(Vector3.Zero, new Vector3(1, 0, -1))!.Value;
        float up = CharacterTurn.Towards(Vector3.Zero, new Vector3(1, 1, -1))!.Value;
        Assert.Equal(MathF.PI / 4, flat, 5);
        Assert.Equal(MathF.Acos(1 / MathF.Sqrt(3)), up, 5);
        // the point itself: no target
        Assert.Null(CharacterTurn.Towards(Vector3.One, Vector3.One));
    }

    [Fact]
    public void ANewFigureSnapsToARandomHexDirection()
    {
        for (int i = 0; i < 12; i++)
        {
            var t = CharacterEvasion.InitialTurn(0f);
            Assert.Equal(0f, t.Current);
            Assert.True(t.Snap);
            Assert.Contains(t.Target, Enumerable.Range(0, 6).Select(CharacterTurn.HexYaw));
            t.Update();
            Assert.True(t.Holds);
        }
    }
}
