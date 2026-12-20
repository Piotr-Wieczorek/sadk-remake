using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The original's turning of a figure toward its yaw target, once per logic tick, in the presentation (the yaw is render
/// state; the simulation never sees it). The same rule is written three times in the original:
/// <list type="bullet">
/// <item><description>the settlers and the ox: <c>ai::render::CharacterMovement</c>, <c>UpdateFacing</c> S 006c48c0 with
/// <c>WrapYaw</c> S 006c4a40 (yaw <c>+0xe4</c>, target <c>+0xe8</c>, the interpolated pair <c>+0xf8</c>/<c>+0xfc</c>, the
/// snap flag <c>+0x108</c>);</description></item>
/// <item><description>the animals: <c>S2CG::Animal::StepHeading</c> S 006cde40 with <c>NormalizeTargetHeading</c>
/// S 006cdee0 (no snap);</description></item>
/// <item><description>the ships: <c>S2CG::Ship::StepYawTowardTarget</c> S 006a4eb0 with <c>NormalizeYawAngles</c>
/// S 006a4f50 (no snap).</description></item>
/// </list>
/// <see cref="Wrap"/> moves the target by a full turn so that the shorter way is taken (a difference of exactly π keeps
/// its sign) and re-centres all four values when the yaw and the target both left [−π, π]; <see cref="Update"/> moves the
/// yaw by at most <see cref="Step"/> toward the target, or onto it at once while <see cref="Snap"/> is set, and the frames
/// interpolate from <see cref="Previous"/> to <see cref="Current"/> over the tick (<c>CharacterMovement::Update</c>
/// S 006c57b0). All arithmetic is float32 as the original's.
/// </summary>
public struct CharacterTurn
{
    /// <summary>
    /// The most the yaw turns in one logic tick: the float 0.43982297 (25.2°) of S 006c48c0, S 006cde40 and S 006a4eb0.
    /// </summary>
    public const float Step = 0.43982297f;

    const float Pi = 3.1415927f, TwoPi = 6.2831855f;

    /// <summary>
    /// The yaw the figure has turned to (<c>+0xe4</c>), in radians, the original's Direct3D <c>RotationY</c>.
    /// </summary>
    public float Yaw;

    /// <summary>
    /// The yaw it turns toward (<c>+0xe8</c>).
    /// </summary>
    public float Target;

    /// <summary>
    /// The yaw of the tick before and of this tick, which the frames interpolate (<c>+0xf8</c>, <c>+0xfc</c>).
    /// </summary>
    public float Previous, Current;

    /// <summary>
    /// The next update takes the target at once (<c>+0x108</c>; <c>FaceTowards</c> S 006c4b50 with <c>bImmediate</c>,
    /// <c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0, <c>RandomizeInitialFacing</c> S 006c53f0).
    /// </summary>
    public bool Snap;

    /// <summary>
    /// A figure standing at a yaw (all four values equal, no snap).
    /// </summary>
    public static CharacterTurn At(float yaw) => new() { Yaw = yaw, Target = yaw, Previous = yaw, Current = yaw };

    /// <summary>
    /// <c>WrapYaw</c> S 006c4a40 (= S 006cdee0, S 006a4f50): the target a full turn closer when it lies more than π away
    /// from the yaw; then, when the target and the yaw are both below −π (or both above π), all four values a full turn
    /// back.
    /// </summary>
    public void Wrap()
    {
        float d = Target - Yaw;
        if (d < -Pi) Target += TwoPi;
        else if (d > Pi) Target -= TwoPi;
        if (Target < -Pi && Yaw < -Pi)
        {
            Yaw += TwoPi;
            Target += TwoPi;
            Current += TwoPi;
            Previous += TwoPi;
        }
        else if (Target > Pi && Yaw > Pi)
        {
            Yaw -= TwoPi;
            Target -= TwoPi;
            Current -= TwoPi;
            Previous -= TwoPi;
        }
    }

    /// <summary>
    /// <c>UpdateFacing</c> S 006c48c0 (the animals' and ships' step without the snap): with <see cref="Snap"/> the yaw
    /// becomes the target and the snap is cleared, the interpolated pair both the new yaw; otherwise the yaw moves by
    /// <see cref="Step"/> toward the target without passing it, the pair shifts (<c>Previous ← Current ← Yaw</c>). True when
    /// <see cref="Current"/> changed (the original then rebuilds the rotation matrix and the forward <c>+0xec</c>).
    /// <para>
    /// The comparisons are the original's: a target that is not a number (a direction of length 0) turns the yaw down by a
    /// step every tick; the callers here never set one (<see cref="YawFromDirection"/>).
    /// </para>
    /// </summary>
    public bool Update()
    {
        float old = Current;
        if (Snap)
        {
            // the snap branch shifts the pair once, then the common end shifts it again: both hold the new yaw
            Yaw = Target;
            Current = Yaw;
            Snap = false;
        }
        else if (!(Yaw <= Target))
        {
            float y = Yaw - Step;
            Yaw = y < Target ? Target : y;
        }
        else if (!(Target <= Yaw))
        {
            float y = Yaw + Step;
            Yaw = Target < y ? Target : y;
        }
        Previous = Current;
        Current = Yaw;
        return old != Current;
    }

    /// <summary>
    /// Whether the last <see cref="Update"/> snapped (the pair holds one yaw, so the frames do not turn).
    /// </summary>
    public readonly bool Holds => Previous == Current;

    /// <summary>
    /// Whether <see cref="Wrap"/> and <see cref="Update"/> change nothing: no snap pending, the yaw, its target and both yaws of
    /// the pair one value bit for bit, within ±π (where <see cref="Wrap"/> shifts nothing; false for a NaN).
    /// </summary>
    public readonly bool Rests =>
        !Snap && BitConverter.SingleToInt32Bits(Yaw) == BitConverter.SingleToInt32Bits(Target)
        && BitConverter.SingleToInt32Bits(Current) == BitConverter.SingleToInt32Bits(Target)
        && BitConverter.SingleToInt32Bits(Previous) == BitConverter.SingleToInt32Bits(Target) && Target >= -Pi && Target <= Pi;

    // Map_GetHexDirectionYawDegrees S 00687000: the table at S 007f9494 (program data), any other direction 0
    static readonly int[] HexYawDegrees = { 90, 150, -150, -90, -30, 30 };

    /// <summary>
    /// The yaw of a hex direction (0..5, <c>MapPos::GetHexDirectionTo</c>; the motion sample's <c>Heading</c>):
    /// <c>Map_GetHexDirectionYawDegrees</c> S 00687000 = {90, 150, −150, −90, −30, 30}° (0 for another value) times the
    /// float 0.017453292, as <c>StepTileToTile</c> S 006c4bf0, <c>Animal::UpdateLogic</c> S 006ce2c0 and <c>Ship::Update</c>
    /// S 006a54c0 set their targets.
    /// </summary>
    public static float HexYaw(int direction) =>
        (uint)direction < 6 ? (float)(HexYawDegrees[direction] * (double)0.017453292f) : 0f;

    /// <summary>
    /// <c>Math_YawFromDirection</c> S 006eece0 on a unit direction in the original's (Direct3D) axes: the cosine to +z; above
    /// 0.99 the yaw is 0, below −0.99 it is −π (−3.1415927); else <c>acos</c> of it, negative unless the x part is above 0.
    /// The direction is the 3D one, so a point above or below the figure turns it a little away from the z axis, as in the
    /// original.
    /// </summary>
    public static float YawFromDirection(float x, float y, float z)
    {
        // the dot product with the reference axis +z (S 00882870), the sign from the y part of the cross product
        float cos = z;
        if (cos > 0.99f) return 0f;
        if (cos < -0.99f) return -Pi;
        float a = (float)Math.Acos(cos);
        return x > 0f ? a : -a;
    }

    /// <summary>
    /// <c>CharacterMovement::FaceTowards</c> S 006c4b50: the yaw from a figure's logic position toward a world point, both in
    /// Godot's axes (z negated to the original's), through <c>Math_Vec3_Normalize</c> S 004d8bb0 (length in float32) and
    /// <see cref="YawFromDirection"/>. Null for the point itself: the original divides by a length of 0 and turns toward
    /// a target that is not a number (the figure spins); the remake keeps the yaw [deviation: no such case was found in the
    /// shipped game, see the callers].
    /// </summary>
    public static float? Towards(Vector3 from, Vector3 to)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y, dz = -(to.Z - from.Z);
        float length = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        if (length == 0f) return null;
        float inv = 1f / length;
        return YawFromDirection(dx * inv, dy * inv, dz * inv);
    }
}
