using System.Numerics;
using Sadk.Formats.Lobby;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The lobby village's coordinate mapping between the original's world and Godot's (lobby-world-client.md §3.1, §9), apart
/// from Godot's nodes so it can be tested.
/// <para>
/// The original's engine axes are left-handed with y up; a scene file's <c>pos</c> becomes the engine position
/// (−pos[2], pos[1], pos[0]) (S 00501b90; <see cref="LobbySceneObject.Position"/>), which is how the readers hand it out. The
/// converted models are in Godot's axes already: <c>KexToModel</c>'s import transform is the original's
/// (<c>KFile::ApplyImportTransform</c> S 0072a9a0, whose target system S 0087c550 is the engine's axes) followed by the
/// change from the engine's left-handed axes to Godot's, which negates z. A placement uses the same change, so a model
/// and its place agree: <b>Godot = (engine x, engine y, −engine z)</b>.
/// </para>
/// <para>
/// A rotation follows with the reflection M = diag(1, 1, −1): the engine's quaternion acts on coordinates as the Hamilton
/// product (a rotation q about the axis a by the angle θ turns v into q v q⁻¹; <c>FromAxisAngle</c> and the rows of
/// <c>CLobbyCamera::UpdatePresetModeKeys</c> S 004ff420 use it that way) [inferred from the row-vector matrix convention
/// the readers share], and the rotation in Godot's axes is M R M, which is the quaternion (−x, −y, z, w).
/// </para>
/// </summary>
public static class LobbyAxes
{
    /// <summary>
    /// An engine position or direction in Godot's axes.
    /// </summary>
    public static Vector3 ToWorld(Vector3 engine) => new(engine.X, engine.Y, -engine.Z);

    /// <summary>
    /// An engine position (what <see cref="LobbySceneObject.Position"/> holds) in Godot's axes.
    /// </summary>
    public static Vector3 ToWorld(LobbyVector3 engine) => new(engine.X, engine.Y, -engine.Z);

    /// <summary>
    /// An engine rotation (what <see cref="LobbySceneObject.Rotation"/> holds) as the rotation in Godot's axes: M R M, the
    /// quaternion (−x, −y, z, w).
    /// </summary>
    public static Quaternion ToWorld(LobbyQuaternion engine) => new(-engine.X, -engine.Y, engine.Z, engine.W);

    /// <summary>
    /// Where a scene object stands and how it is turned in Godot's axes.
    /// </summary>
    public static (Vector3 Position, Quaternion Rotation) Placement(LobbySceneObject o) => (ToWorld(o.Position), ToWorld(o.Rotation));

    /// <summary>
    /// A vector turned by an engine rotation, in engine axes (the Hamilton product q v q⁻¹).
    /// </summary>
    public static Vector3 RotateEngine(LobbyQuaternion q, Vector3 v) => Vector3.Transform(v, new Quaternion(q.X, q.Y, q.Z, q.W));
}
