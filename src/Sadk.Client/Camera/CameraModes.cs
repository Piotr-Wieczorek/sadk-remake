using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering.Camera;

/// <summary>
/// A mode of the original's match camera by name (<see cref="CameraModes.Registry"/>): what a frame of the mode does to the
/// camera's state (<see cref="CameraRules"/>: the focus, the eye, the view direction, the zoom) and what it asks of the cursor,
/// and what the wheel does in it. core.game registers the original's modes under their names (<see cref="CameraModes.Standard"/>
/// and the others, <see cref="CoreGameCameraMode"/>); a mod wraps or replaces one of them by its name, or registers a mode of
/// its own and enters it (<see cref="IMatchCamera.EnterMode"/>). Presentation only: nothing of it reaches the simulation.
/// <code><![CDATA[
/// // a slow turn around the focus, the wheel moving the eye nearer and farther
/// public sealed class Orbit : CameraModeKind
/// {
///     public override CursorRequest Update(CameraRules camera, in CameraInput input)
///     {
///         camera.YawTarget += input.Dt * 0.2f;
///         camera.UpdateStandardView(false, 0.3f);
///         return new CursorRequest(true, false);
///     }
///
///     public override void Wheel(CameraRules camera, bool nearer, float dt, bool shift) =>
///         camera.ZoomTarget = Math.Clamp(camera.ZoomTarget + (nearer ? -1f : 1f), 0f, camera.ZoomMax);
/// }
///
/// ctx.Register<CameraModeKind>(CameraModes.Registry, "mymod.orbit", new Orbit());
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public abstract class CameraModeKind
{
    /// <summary>
    /// A frame of the mode, after the zoom's easing (<c>Camera::Update</c> S 00787530): the camera's state moved and what the
    /// cursor should do. A mode may switch the camera to another one (<see cref="CameraRules.Enter"/>,
    /// <see cref="CameraRules.ResetToStandardMode"/>).
    /// </summary>
    public abstract CursorRequest Update(CameraRules camera, in CameraInput input);

    /// <summary>
    /// A notch of the wheel in the mode (<c>OnWheelUp</c> S 00786960, <c>OnWheelDown</c> S 00786a10): towards the ground when
    /// <paramref name="nearer"/>; <paramref name="dt"/> the frame's seconds when the wheel turned, <paramref name="shift"/> held.
    /// Nothing by default.
    /// </summary>
    public virtual void Wheel(CameraRules camera, bool nearer, float dt, bool shift) { }

    /// <summary>
    /// The mode was entered by its name (<see cref="CameraRules.Enter"/>); nothing by default.
    /// </summary>
    public virtual void Entered(CameraRules camera) { }
}

/// <summary>
/// The match camera's modes by name (docs/remake/mods.md §14.5): the original's under the names below, a mod's under its id.
/// The camera asks the registry of the current scope for its mode's entry every frame; without one (a tool or a test without
/// core.game's client) it runs the original's step of its mode (<see cref="CameraRules.OriginalStep"/>), and a mod's mode whose
/// entry is gone falls back to the standard mode.
/// </summary>
[ModApi(Since = "0.4")]
public static class CameraModes
{
    /// <summary>
    /// The registry, in the order the names were first registered.
    /// </summary>
    public static readonly RegistryKey<CameraModeKind> Registry = new("core.game.cameraModes", RegistryTie.Registration);

    /// <summary>
    /// The original's modes (<see cref="CameraRules.CameraMode"/>): standard (0), look-around (1), free flight (2) and the
    /// scripted cutscene (5).
    /// </summary>
    public const string Standard = "core.game.camera.standard", LookAround = "core.game.camera.lookAround",
        FreeFlight = "core.game.camera.freeFlight", Cutscene = "core.game.camera.cutscene";

    /// <summary>
    /// The name of one of the original's modes; null for <see cref="CameraRules.CameraMode.Named"/>.
    /// </summary>
    public static string? NameOf(CameraRules.CameraMode mode) => mode switch
    {
        CameraRules.CameraMode.Standard => Standard,
        CameraRules.CameraMode.LookAround => LookAround,
        CameraRules.CameraMode.FreeFlight => FreeFlight,
        CameraRules.CameraMode.Cutscene => Cutscene,
        _ => null,
    };

    /// <summary>
    /// Registers the original's four modes for <paramref name="to"/> (core.game's client entry point; a test or a tool for an
    /// owner of its choice).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register<CameraModeKind>(Registry, Standard, new CoreGameCameraMode(CameraRules.CameraMode.Standard));
        to.Register<CameraModeKind>(Registry, LookAround, new CoreGameCameraMode(CameraRules.CameraMode.LookAround));
        to.Register<CameraModeKind>(Registry, FreeFlight, new CoreGameCameraMode(CameraRules.CameraMode.FreeFlight));
        to.Register<CameraModeKind>(Registry, Cutscene, new CoreGameCameraMode(CameraRules.CameraMode.Cutscene));
    }
}

/// <summary>
/// One of the original's modes (<c>Camera::Update</c> S 00787530 and the wheel, S 00786960, S 00786a10): the ported step of
/// <see cref="Mode"/> (<see cref="CameraRules.OriginalStep"/>, <see cref="CameraRules.OriginalWheel"/>). A mod that wraps one
/// of the original's names gets this as the value below.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class CoreGameCameraMode : CameraModeKind
{
    /// <param name="mode">the original's mode it steps</param>
    public CoreGameCameraMode(CameraRules.CameraMode mode) => Mode = mode;

    /// <summary>
    /// The original's mode it steps.
    /// </summary>
    public CameraRules.CameraMode Mode { get; }

    /// <inheritdoc/>
    public override CursorRequest Update(CameraRules camera, in CameraInput input) => camera.OriginalStep(Mode, input);

    /// <inheritdoc/>
    public override void Wheel(CameraRules camera, bool nearer, float dt, bool shift) => camera.OriginalWheel(Mode, nearer, dt, shift);
}
