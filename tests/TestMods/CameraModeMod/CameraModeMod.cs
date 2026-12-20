using Core.Game.Rendering;
using Core.Game.Rendering.Camera;
using Sadk.Engine.Mods;

namespace CameraModeMod;

/// <summary>
/// A client mod over the match camera's modes by name (docs/remake/mods.md §14.5, <see cref="CameraModes"/>): a mode of its own
/// (<see cref="Orbit"/>, entered by <see cref="IMatchCamera"/>'s <c>EnterMode</c> or <see cref="CameraRules.Enter"/>) and a
/// wrap of the original's standard mode (<see cref="CountingStandard"/>) that counts the wheel's notches and hands everything
/// to the mode below. The mod keeps no handle: its mode and its wrap go with it.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    /// <summary>
    /// The mod's mode.
    /// </summary>
    public const string OrbitMode = "cameramodemod.orbit";

    public void OnLoad(ModContext ctx)
    {
        ctx.Register<CameraModeKind>(CameraModes.Registry, OrbitMode, new Orbit());
        ctx.Wrap<CameraModeKind>(CameraModes.Registry, CameraModes.Standard, below => new CountingStandard(below));
    }

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// A slow turn around the focus (0.2 radians a second) at the original's standard view; the wheel moves the zoom by whole
/// steps; the right button goes back to the standard mode.
/// </summary>
public sealed class Orbit : CameraModeKind
{
    /// <summary>
    /// The turn's target when the mode was entered.
    /// </summary>
    public float StartYaw { get; private set; }

    public override void Entered(CameraRules camera) => StartYaw = camera.YawTarget;

    public override CursorRequest Update(CameraRules camera, in CameraInput input)
    {
        if (input.RightButton)
        {
            camera.ResetToStandardMode();
            return new CursorRequest(true, false);
        }
        camera.YawTarget += input.Dt * 0.2f;
        camera.UpdateStandardView(false, 0.3f);
        return new CursorRequest(true, false);
    }

    public override void Wheel(CameraRules camera, bool nearer, float dt, bool shift) =>
        camera.ZoomTarget = Math.Clamp(camera.ZoomTarget + (nearer ? -1f : 1f), 0f, camera.ZoomMax);
}

/// <summary>
/// The original's standard mode (the entry below) with the wheel's notches counted.
/// </summary>
public sealed class CountingStandard(CameraModeKind below) : CameraModeKind
{
    /// <summary>
    /// The notches the wrap saw.
    /// </summary>
    public int Notches { get; private set; }

    public override CursorRequest Update(CameraRules camera, in CameraInput input) => below.Update(camera, input);

    public override void Wheel(CameraRules camera, bool nearer, float dt, bool shift)
    {
        Notches++;
        below.Wheel(camera, nearer, dt, shift);
    }
}
