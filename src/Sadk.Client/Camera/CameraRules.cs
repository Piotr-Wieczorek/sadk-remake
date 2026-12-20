using Godot;

namespace Core.Game.Rendering.Camera;

/// <summary>
/// The ground the original's match camera stands on, in the original's left-handed world (Y up, the map's z not negated):
/// <c>ai::map::TerrainGrid</c> as <c>nGame::Camera</c> uses it.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface ICameraTerrain
{
    /// <summary>
    /// The map's vertex columns and rows (<c>g_MapVertexWidth</c>, <c>g_MapVertexHeight</c>).
    /// </summary>
    int VertexWidth { get; }

    int VertexHeight { get; }

    /// <summary>
    /// <c>TerrainGrid::FindNearestVertex</c> S 00687570: the vertex nearest to the point in three dimensions among the 3 × 3 around
    /// the row and column the point falls in.
    /// </summary>
    (int X, int Y) NearestVertex(Vector3 p);

    /// <summary>
    /// The ground's height under a point (<c>TerrainGrid::SampleHeightAndNormal</c> S 00687e60; the remake's drawn surface).
    /// </summary>
    float GroundHeight(float x, float z);

    /// <summary>
    /// The water level in world units (<c>TerrainGrid::GetSeaLevelHeight</c> S 00687050: sea level × height scale).
    /// </summary>
    float SeaLevelHeight { get; }
}

/// <summary>
/// The input the camera reads in a frame (camera-input-cutscenes.md §2.7, §3.9): the mouse in pixels and its movement since
/// the previous frame in fractions of the window (<see cref="MouseDelta"/> from the drag's anchor, which the standard and the
/// look-around mode put the pointer back to; <see cref="MouseMove"/> from the previous frame's position, for the free flight,
/// which leaves the pointer where it is), the window's size and focus, the held arrow keys and Shift, the middle and right
/// buttons held on the game screen, the frame's seconds and the user profile's options.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public struct CameraInput
{
    public float Dt;
    public Vector2 Mouse;
    public Vector2 MouseDelta;
    public Vector2 MouseMove;
    public bool Shift;
    public Vector2 Screen;
    public bool Foreground;
    public bool MouseKnown;
    public bool Up, Down, Left, Right;
    public bool Middle, RightButton;
    public float ScrollSpeed;
    public bool BorderScrolling, InvertScrolling, InvertLook;

    /// <summary>
    /// The cursor's smallest move in <see cref="Mouse"/>'s units (<see cref="Sadk.Presentation.Ui.UiScale.CursorStep"/>): 1 on
    /// a screen the game draws at its own pixels, 2 on a Retina screen at an interface size of 100 %; 0 counts as 1.
    /// </summary>
    public float CursorStep;
}

/// <summary>
/// What the camera asks of the mouse cursor in a frame: hidden or shown, and put back to where it was (the middle-button drag
/// and the look-around keep the pointer still, <c>Cursor::RestorePreviousPositionClamped</c> S 00492880).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct CursorRequest(bool? Show, bool Restore);

/// <summary>
/// The original's match camera <c>nGame::Camera</c> (camera-input-cutscenes.md §2.1, §3.1 to §3.5), its state and per-frame
/// rules without Godot, in the original's world (left-handed, Y up). The modes the shipped game enters: standard (0) and
/// look-around (1), free flight (2), which only the typed cheat <c>ThatsANiceView</c> enters (<see cref="ToggleFreeFlight"/>), and
/// the scripted cutscene (5, <see cref="EnterCutscene"/>), which a cinematic's camera path drives from outside
/// (<c>ai::camera::CutsceneCamera::Tick</c> S 0078a8a0; <see cref="Cinematics.CutscenePath"/>). The screensaver (3,
/// <c>UpdateCinematicMode</c> S 00786140) and frozen (4) are not built [TODO] S 00786140: no code of the shipped game is known
/// to enter them.
/// <para>
/// The modes go by name (<see cref="CameraModes"/>, <c>core.game.cameraModes</c>): a frame and a notch of the wheel run the
/// entry of the mode's name in the current scope, core.game's the original's step (<see cref="CoreGameCameraMode"/>), so a mod
/// wraps or replaces one of the original's modes by its name; a mod's own mode is <see cref="CameraMode.Named"/> while the
/// camera is in it (<see cref="Enter"/>, <see cref="ModeName"/>).
/// </para>
/// <para>
/// The zoom is unlocked by default (<see cref="Unlocked"/>, the maintainer's choice of 2026-10-19; core.game's user setting
/// <c>core.game.camera.zoom</c>): the wheel moves the zoom in small steps over a range from the original's nearest view to the
/// free camera's farthest, and the tilt follows the original's tilt by zoom continuously (<see cref="TiltOf"/>). Locked, it is
/// the original's five steps and its tilt by step, unchanged. Everything else is the original's in both.
/// </para>
/// <para>
/// The smoothing factors are per frame, as the original's (0.245 for the turn, 0.4 / 0.9 for the view direction, 0.3 for the
/// eye's z), so the camera settles faster at higher frame rates, as the original's does. Presentation only.
/// </para>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class CameraRules
{
    /// <summary>
    /// The original's modes by its numbers (camera +0x14), and <see cref="Named"/>: a mode a mod registers by name
    /// (<see cref="CameraModes.Registry"/>, the name <see cref="ModeName"/>), the remake's.
    /// </summary>
    public enum CameraMode { Named = -1, Standard = 0, LookAround = 1, FreeFlight = 2, Cutscene = 5 }

    readonly ICameraTerrain terrain;

    public CameraRules(ICameraTerrain terrain)
    {
        this.terrain = terrain;
        // the constructor S 007876e0 and Activate S 007868f0
        ResetView();
    }

    CameraMode mode;
    string? named;

    /// <summary>
    /// The mode the camera is in (camera +0x14); <see cref="CameraMode.Named"/> in a mod's mode (<see cref="ModeName"/>).
    /// </summary>
    public CameraMode Mode
    {
        get => mode;
        private set
        {
            mode = value;
            named = null;
        }
    }

    /// <summary>
    /// The name of the mode the camera is in (<see cref="CameraModes"/>): one of the original's names, or the name a mod's mode
    /// was entered by.
    /// </summary>
    public string ModeName => named ?? CameraModes.NameOf(mode) ?? CameraModes.Standard;

    /// <summary>
    /// Enters the mode of <paramref name="name"/> (<see cref="CameraModes.Registry"/>): one of the original's names puts the
    /// camera in that mode as it stands (the focus, the eye and the zoom kept; the original's own entries are
    /// <see cref="ResetView"/>, the look-around's right button and <see cref="EnterCutscene"/>), any other name the camera in
    /// <see cref="CameraMode.Named"/> under it, and the entry hears of it (<see cref="CameraModeKind.Entered"/>). False, and
    /// nothing changes, when the current scope has no entry of the name.
    /// </summary>
    public bool Enter(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!CameraModes.Registry.Current.TryGet(name, out var kind)) return false;
        Mode = name switch
        {
            CameraModes.Standard => CameraMode.Standard,
            CameraModes.LookAround => CameraMode.LookAround,
            CameraModes.FreeFlight => CameraMode.FreeFlight,
            CameraModes.Cutscene => CameraMode.Cutscene,
            _ => CameraMode.Named,
        };
        if (mode == CameraMode.Named) named = name;
        kind.Entered(this);
        return true;
    }

    // the entry of the mode's name in the current scope, or null: the original's step then (a scope without core.game's
    // client), or for a mod's mode whose entry is gone the standard mode's
    CameraModeKind? Kind()
    {
        if (CameraModes.Registry.Current.TryGet(ModeName, out var kind)) return kind;
        if (mode == CameraMode.Named) ResetToStandardMode();
        return null;
    }

    /// <summary>
    /// <c>+0x18</c>: the zoom step asked for, 0 .. <see cref="ZoomMax"/>, whole numbers (unlocked, any value up to
    /// <see cref="UnlockedZoomMax"/>).
    /// </summary>
    public float ZoomTarget { get; set; }

    /// <summary>
    /// <c>+0x20</c>: the zoom eased towards the target.
    /// </summary>
    public float ZoomCurrent { get; set; }

    /// <summary>
    /// <c>+0x1c</c>: 4.0 (constructor S 007876e0, constant S 007d6980).
    /// </summary>
    public float ZoomMax { get; set; } = 4f;

    /// <summary>
    /// The zoom is unlocked (the remake's, <see cref="SetZoomMode"/>): continuous between 0 and <see cref="UnlockedZoomMax"/>;
    /// off, the original's whole steps 0 to <see cref="ZoomMax"/>.
    /// </summary>
    public bool Unlocked { get; private set; }

    /// <summary>
    /// The farthest unlocked zoom: the free camera's farthest eye distance (<see cref="Sadk.Presentation.Rendering.OrbitCamera.DefaultMaxDistance"/>)
    /// over the eye distance per zoom unit (0.3 · <see cref="DistanceScale"/> = 21), about 143 [the remake's own].
    /// </summary>
    public float UnlockedZoomMax => Sadk.Presentation.Rendering.OrbitCamera.DefaultMaxDistance / (0.3f * DistanceScale);

    /// <summary>
    /// The unlocked wheel's smallest step: a quarter of the original's step [the remake's own].
    /// </summary>
    public const float UnlockedStep = 0.25f;

    /// <summary>
    /// The unlocked wheel's factor farther out (the free camera's, <see cref="Sadk.Presentation.Rendering.OrbitCamera"/>: 1.12 out,
    /// 0.88 in): a notch moves the zoom by its step or by this factor, whichever is more [the remake's own].
    /// </summary>
    public const float UnlockedFactorOut = 1.12f, UnlockedFactorIn = 0.88f;

    /// <summary>
    /// <c>+0x24</c>, <c>+0x28</c>: the turn's target (−1.5, 0, +1.5 radians) and current value.
    /// </summary>
    public float YawTarget { get; set; }

    public float YawCurrent { get; set; }

    /// <summary>
    /// <c>+0x2c</c>: 70; the eye distance per zoom unit is 0.3 of it.
    /// </summary>
    public float DistanceScale { get; set; } = 70f;

    /// <summary>
    /// <c>+0x30</c>: the focus height last taken, −1 for none.
    /// </summary>
    public float CachedFocusHeight { get; private set; } = -1f;

    public Vector3 Focus;
    public Vector3 MoveDir;
    public Vector3 LookDirTarget;
    public Vector3 Eye;
    public Vector3 LookDir;
    public Vector3 SavedLookDir;

    /// <summary>
    /// <c>+0xac</c>: the slower direction smoothing (0.4 instead of 0.9).
    /// </summary>
    public bool SlowLookSmoothing { get; private set; }

    /// <summary>
    /// <c>ResetView(mode)</c> S 007867c0 without its <c>FocusOnLocalPlayerBuilding</c> (the caller focuses afterwards) and the
    /// cursor shown at its end (<see cref="CursorRequest"/> of the next frame); the same for every mode. The focus height cache
    /// stays.
    /// </summary>
    public void ResetView(CameraMode mode = CameraMode.Standard)
    {
        Mode = mode;
        LookDirTarget = MoveDir = LookDir = new Vector3(0, -1, 1);
        Focus = Eye = new Vector3(0, 10, -10);
        ZoomTarget = ZoomCurrent = 3f;
        YawTarget = YawCurrent = 0f;
    }

    static Vector3 Normalized(Vector3 v)
    {
        float l = MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return l > 0 ? new Vector3(v.X / l, v.Y / l, v.Z / l) : v;
    }

    /// <summary>
    /// <c>Camera_SampleTerrainHeight</c> S 007852b0: the ground's height under the point, 0 when its nearest vertex is on the map's
    /// outermost rows or columns or outside.
    /// </summary>
    public float SampleTerrainHeight(Vector3 p)
    {
        var (vx, vy) = terrain.NearestVertex(p);
        if (vx > 0 && vy > 0 && vx < terrain.VertexWidth - 1 && vy < terrain.VertexHeight - 1) return terrain.GroundHeight(p.X, p.Z);
        return 0f;
    }

    /// <summary>
    /// <c>SetFocusPointClamped</c> S 007851c0: inside the map's interior the point is taken; else x where the column is inside,
    /// z where the row is, y when either is.
    /// </summary>
    public void SetFocusClamped(Vector3 p)
    {
        var (vx, vy) = terrain.NearestVertex(p);
        int w = terrain.VertexWidth, h = terrain.VertexHeight;
        if (vx > 0 && vy > 0 && vx < w - 1 && vy < h - 1)
        {
            Focus = p;
            return;
        }
        bool xIn = vx > 0 && vx < w - 1;
        if (xIn) Focus.X = p.X;
        if (vy > 0 && vy < h - 1)
        {
            Focus.Z = p.Z;
            Focus.Y = p.Y;
            return;
        }
        if (xIn) Focus.Y = p.Y;
    }

    /// <summary>
    /// <c>MoveForward</c> S 00785460: along the move direction (y dropped when <paramref name="flatten"/>), twice the distance, from
    /// the focus or the eye.
    /// </summary>
    public void MoveForward(float d, bool flatten, bool fromEye)
    {
        var dir = MoveDir;
        if (flatten) dir.Y = 0;
        dir = Normalized(dir);
        float twice = d + d;
        var b = fromEye ? Eye : Focus;
        SetFocusClamped(new Vector3(twice * dir.X + b.X, twice * dir.Y + b.Y, twice * dir.Z + b.Z));
        if (fromEye) Eye = Focus;
    }

    /// <summary>
    /// <c>Strafe</c> S 00785530: sideways to the flat move direction, twice the distance; positive is right for a view along +z.
    /// </summary>
    public void Strafe(float d, bool fromEye)
    {
        var f = Normalized(new Vector3(MoveDir.X, 0, MoveDir.Z));
        float k = (d + d) * -1f;
        float ox = k * f.Z * -1f, oy = k * f.Y, oz = k * f.X;
        var b = fromEye ? Eye : Focus;
        SetFocusClamped(new Vector3(b.X + ox, b.Y + oy, b.Z + oz));
        if (fromEye) Eye = Focus;
    }

    /// <summary>
    /// <c>RotateLook</c> S 00785350: the view direction turned by <c>−10 · yaw</c> radians about y and tilted by <c>6 · pitch</c>
    /// (its y limited to ±0.9), normalised.
    /// </summary>
    public void RotateLook(float yaw, float pitch)
    {
        float a = yaw * 10f * -1f;
        float c = MathF.Cos(a), s = MathF.Sin(a);
        var t = LookDirTarget;
        float z = s * t.X + c * t.Z;
        float x = t.X * c - s * t.Z;
        float y = pitch * 10f * 0.6f + t.Y;
        if (y > 0.9f) y = 0.9f;
        else if (y < -0.9f) y = -0.9f;
        LookDirTarget = Normalized(new Vector3(x, y, z));
    }

    /// <summary>
    /// <c>FocusOnCell</c> S 00785fe0 / <c>FocusOnVertex</c> S 00786060 for the cell's or vertex's world position: the focus 18 before
    /// it in z, no turn, the move direction straight, then one view solve.
    /// </summary>
    public void FocusOn(Vector3 world)
    {
        Focus = new Vector3(world.X, world.Y, world.Z - 18f);
        YawCurrent = YawTarget = 0f;
        MoveDir = Normalized(new Vector3(0, -1, 1));
        UpdateStandardView(false, 0.3f);
    }

    /// <summary>
    /// The ground point the view looks at [the remake's own, for the handover between the cameras]: where the ray from the eye
    /// along the view direction meets the level of the ground under the focus (the focus height less the 5 above it,
    /// <see cref="UpdateStandardView"/>); the focus itself when the view does not look down.
    /// </summary>
    public Vector3 LookedAt()
    {
        float level = Focus.Y - 5f;
        if (!(LookDir.Y < -1e-4f)) return Focus;
        float t = (level - Eye.Y) / LookDir.Y;
        return new Vector3(Eye.X + LookDir.X * t, level, Eye.Z + LookDir.Z * t);
    }

    /// <summary>
    /// The remake's handover to this camera from the free one (the camera setting changed during a match): the view at rest, not
    /// turned, looking at the ground point the free camera looked at (<see cref="LookedAt"/>): the focus put there, the view
    /// solved as <see cref="FocusOn"/> solves it (no turn, the move direction straight) until it rests, then moved by the way
    /// from its looked-at point to the wanted one and solved again. <see cref="FocusOn"/>'s 18 units before a point (a cell the
    /// view should show) would move the view at every change of the setting.
    /// </summary>
    public void TakeOver(Vector3 lookedAt)
    {
        Focus = lookedAt;
        YawCurrent = YawTarget = 0f;
        MoveDir = Normalized(new Vector3(0, -1, 1));
        Settle();
        var at = LookedAt();
        Focus = new Vector3(Focus.X + lookedAt.X - at.X, Focus.Y, Focus.Z + lookedAt.Z - at.Z);
        Settle();
    }

    // the view solve repeated without the eye's blend until the view direction's smoothing has converged
    void Settle()
    {
        for (int i = 0; i < 32; i++) UpdateStandardView(false, 0f);
    }

    /// <summary>
    /// <c>Unk_SetMode5_HideCursor</c> S 00784e90 (<c>CutsceneCamera::Start</c> S 0078a840): the scripted cutscene's mode, which
    /// has no step of its own in <see cref="Update"/> (<c>Camera::Update</c> S 00787530 returns for it); the path sets the eye and
    /// the view direction (<see cref="SetCutscenePose"/>) and the focus stays where it was, so
    /// <see cref="ResetToStandardMode"/> at the path's end brings the view back to it. The cursor is hidden by the cinematic
    /// screen that plays the path.
    /// </summary>
    public void EnterCutscene() => Mode = CameraMode.Cutscene;

    /// <summary>
    /// <c>CutsceneCamera::Tick</c> S 0078a8a0: the path's eye position (camera +0x64) and its normalised view direction (+0x70),
    /// without the ground, water or border rules of the other modes.
    /// </summary>
    public void SetCutscenePose(Vector3 eye, Vector3 look)
    {
        Eye = eye;
        LookDir = Normalized(look);
    }

    /// <summary>
    /// The ground point a cutscene's view looks at [the remake's own, for the renderer's terrain window and fog]: where the view
    /// ray meets the level of the ground (at least the water's) under the eye, at most <paramref name="far"/> along the ray; the
    /// point <paramref name="far"/> ahead when the view does not look down.
    /// </summary>
    public Vector3 CutsceneViewPoint(float far = 300f)
    {
        float level = MathF.Max(SampleTerrainHeight(Eye), terrain.SeaLevelHeight);
        float t = LookDir.Y < -1e-4f ? MathF.Min((level - Eye.Y) / LookDir.Y, far) : far;
        if (t < 0f) t = 0f;
        return new Vector3(Eye.X + LookDir.X * t, Eye.Y + LookDir.Y * t, Eye.Z + LookDir.Z * t);
    }

    /// <summary>
    /// <c>ResetToStandardMode</c> S 00784eb0.
    /// </summary>
    public void ResetToStandardMode()
    {
        LookDirTarget = new Vector3(0, -1, 1);
        Mode = CameraMode.Standard;
        CachedFocusHeight = -1f;
    }

    /// <summary>
    /// Locks or unlocks the zoom (<see cref="Unlocked"/>). Locking puts a zoom between or beyond the steps on the nearest step
    /// (at most <see cref="ZoomMax"/>), to which the eye then eases.
    /// </summary>
    public void SetZoomMode(bool unlocked)
    {
        if (unlocked == Unlocked) return;
        Unlocked = unlocked;
        if (!unlocked) ZoomTarget = Math.Clamp(MathF.Round(ZoomTarget, MidpointRounding.AwayFromZero), 0f, ZoomMax);
    }

    /// <summary>
    /// A notch of the wheel towards the ground: the mode's entry (<see cref="CameraModeKind.Wheel"/>), core.game's
    /// <see cref="OriginalWheel"/>.
    /// </summary>
    public void WheelUp(float dt = 0f, bool shift = false)
    {
        if (Kind() is { } kind) kind.Wheel(this, true, dt, shift);
        else OriginalWheel(mode, true, dt, shift);
    }

    /// <summary>
    /// A notch of the wheel away from the ground: the mode's entry (<see cref="CameraModeKind.Wheel"/>), core.game's
    /// <see cref="OriginalWheel"/>.
    /// </summary>
    public void WheelDown(float dt = 0f, bool shift = false)
    {
        if (Kind() is { } kind) kind.Wheel(this, false, dt, shift);
        else OriginalWheel(mode, false, dt, shift);
    }

    /// <summary>
    /// The original's wheel in <paramref name="inMode"/>: towards the ground <see cref="OriginalWheelUp"/>, away from it
    /// <see cref="OriginalWheelDown"/>; in a mode of the original's with no wheel, and in <see cref="CameraMode.Named"/>, nothing.
    /// </summary>
    public void OriginalWheel(CameraMode inMode, bool nearer, float dt, bool shift)
    {
        if (inMode != CameraMode.Standard && inMode != CameraMode.FreeFlight) return;
        if (nearer) OriginalWheelUp(inMode, dt, shift);
        else OriginalWheelDown(inMode, dt, shift);
    }

    /// <summary>
    /// <c>OnWheelUp</c> S 00786960: in the standard mode a step nearer; unlocked, by <see cref="UnlockedStep"/> or the factor
    /// <see cref="UnlockedFactorIn"/>, whichever is more, down to 0. In free flight down by <c>MoveVertical(−10 dt)</c>, five
    /// times that with Shift (<paramref name="dt"/>: the frame's seconds when the wheel turned).
    /// [TODO] S 00786960: mode 3 (the screensaver) goes back to the standard mode; the remake has no screensaver.
    /// </summary>
    void OriginalWheelUp(CameraMode inMode, float dt, bool shift)
    {
        if (inMode == CameraMode.FreeFlight)
        {
            float step = dt * 10f;
            if (shift) step *= 5f;
            MoveVertical(-step);
            return;
        }
        if (inMode == CameraMode.Standard && ZoomTarget > 0f)
        {
            SlowLookSmoothing = false;
            ZoomTarget = Unlocked ? MathF.Max(0f, MathF.Min(ZoomTarget - UnlockedStep, ZoomTarget * UnlockedFactorIn)) : ZoomTarget - 1f;
        }
    }

    /// <summary>
    /// <c>OnWheelDown</c> S 00786a10: in the standard mode a step farther, up to <see cref="ZoomMax"/>; unlocked, by
    /// <see cref="UnlockedStep"/> or the factor <see cref="UnlockedFactorOut"/>, whichever is more, up to
    /// <see cref="UnlockedZoomMax"/>. In free flight up by twice <c>10 dt</c> (five times that with Shift), the focus's height
    /// alone (<c>MoveVertical</c>'s rule, written out in the original).
    /// [TODO] S 00786a10: mode 3 (the screensaver) goes back to the standard mode; the remake has no screensaver.
    /// </summary>
    void OriginalWheelDown(CameraMode inMode, float dt, bool shift)
    {
        if (inMode == CameraMode.FreeFlight)
        {
            float step = dt * 10f;
            if (shift) step *= 5f;
            MoveVertical(step);
            return;
        }
        float max = Unlocked ? UnlockedZoomMax : ZoomMax;
        if (inMode == CameraMode.Standard && ZoomTarget < max)
        {
            SlowLookSmoothing = false;
            ZoomTarget = Unlocked ? MathF.Min(max, MathF.Max(ZoomTarget + UnlockedStep, ZoomTarget * UnlockedFactorOut)) : ZoomTarget + 1f;
        }
    }

    /// <summary>
    /// The view direction's height by the zoom step, the original's (<c>UpdateStandardView</c> S 00785c10): −0.5 at step 0,
    /// −0.6 at step 1, −0.8 from step 2.
    /// </summary>
    public static float StepTilt(int zoom) => zoom == 0 ? -0.5f : zoom == 1 ? -0.6f : -0.8f;

    /// <summary>
    /// The unlocked zoom's tilt [the remake's own]: the original's tilt by step (<see cref="StepTilt"/>) made continuous, linear
    /// between the steps' values (−0.5 at 0, −0.6 at 1, −0.8 at 2) and −0.8 from 2 on, as the original keeps it to its farthest
    /// step 4; so at every whole zoom from 0 to 4 it is the original's tilt.
    /// </summary>
    public static float TiltOf(float zoom)
    {
        if (zoom <= 0f) return -0.5f;
        if (zoom < 1f) return -0.5f + (-0.6f - -0.5f) * zoom;
        if (zoom < 2f) return -0.6f + (-0.8f - -0.6f) * (zoom - 1f);
        return -0.8f;
    }

    /// <summary>
    /// The angle above the ground of the unlocked zoom's view at an eye distance (the map editor's camera, which flattens as it
    /// comes near as a match's does): the zoom the distance over the eye distance per zoom unit (0.3 · <paramref name="distanceScale"/>),
    /// its tilt (<see cref="TiltOf"/>) the height of a view direction of length 1, whose height <c>ComputeEyeFromFocus</c>
    /// S 00785040 takes 1.4 times: about 39° at the nearest, 46° at zoom 1 and 62° from zoom 2 on.
    /// </summary>
    public static float PitchAt(float eyeDistance, float distanceScale = 70f)
    {
        float y = TiltOf(eyeDistance / (0.3f * distanceScale));
        return MathF.Atan2(-1.4f * y, MathF.Sqrt(1f - y * y));
    }

    /// <summary>
    /// The tilt the view takes now: the step's (<see cref="StepTilt"/> of the zoom asked for, as the original) or, unlocked,
    /// <see cref="TiltOf"/> the eased zoom, so that it moves with the eye's distance.
    /// </summary>
    public float CurrentTilt => Unlocked ? TiltOf(ZoomCurrent) : StepTilt((int)ZoomTarget);

    /// <summary>
    /// Turns the view back to its start orientation without changing the zoom or the focus (the remake's action
    /// <c>engine.camera.reset_orientation</c>, standard mode only): the turn's target 0 (the view eases back as from Insert or
    /// Delete) and the direction straight along +z at the tilt of the current zoom. The original has no such key; its nearest is
    /// <c>ResetView</c> S 007867c0 (the camera's activation), which also puts the zoom back to 3 and the focus on the home
    /// building.
    /// </summary>
    public void ResetOrientation()
    {
        if (Mode != CameraMode.Standard) return;
        YawTarget = 0f;
        float y = CurrentTilt;
        LookDirTarget = new Vector3(0f, y, MathF.Sqrt(1f - y * y));
    }

    /// <summary>
    /// Delete (<c>HandleKeyDown</c> S 00787790, key 0x2e): the turn to +1.5, or back to 0 from −1.5.
    /// </summary>
    public void TurnDelete() => YawTarget = YawTarget == -1.5f ? 0f : 1.5f;

    /// <summary>
    /// Insert (key 0x2d): the turn to −1.5, or back to 0 from +1.5.
    /// </summary>
    public void TurnInsert() => YawTarget = YawTarget == 1.5f ? 0f : -1.5f;

    /// <summary>
    /// <c>Camera::Update</c> S 00787530: the zoom eased (<c>(target − current) · dt · 3</c>, never past the target), then the mode's
    /// handler: the entry of its name (<see cref="CameraModeKind.Update"/>; core.game's <see cref="OriginalStep"/>). Returns what
    /// the cursor should do.
    /// </summary>
    public CursorRequest Update(in CameraInput input)
    {
        if (ZoomCurrent != ZoomTarget)
        {
            float diff = ZoomTarget - ZoomCurrent;
            float step = diff * input.Dt * 3f;
            if (MathF.Abs(diff) < MathF.Abs(step)) step = diff;
            ZoomCurrent += step;
        }
        return Kind() is { } kind ? kind.Update(this, input) : OriginalStep(mode, input);
    }

    /// <summary>
    /// The original's step of <paramref name="inMode"/> (<c>Camera::Update</c> S 00787530 after the zoom): the standard mode
    /// <c>UpdateStandardMode</c> S 00786e70, the look-around <c>UpdateLookAroundMode</c> S 00787310, the cutscene nothing (its
    /// path poses the camera from outside), free flight and any other <c>UpdateFreeFlyMode</c> S 00786ae0 (the original's
    /// default branch); <see cref="CameraMode.Named"/> the standard mode's.
    /// </summary>
    public CursorRequest OriginalStep(CameraMode inMode, in CameraInput input)
    {
        return inMode switch
        {
            CameraMode.Standard or CameraMode.Named => UpdateStandardMode(input),
            CameraMode.LookAround => UpdateLookAroundMode(input),
            CameraMode.Cutscene => default,
            _ => UpdateFreeFlightMode(input),
        };
    }

    /// <summary>
    /// The typed cheat <c>ThatsANiceView</c> (<c>nMenu::Game::OnKeyDown</c> S 005ec340): in the standard mode
    /// <c>ResetView(2)</c>, in free flight <c>ResetView(0)</c>, in any other mode nothing. Returns whether the view was reset
    /// (the caller then focuses on the local player's building, <c>FocusOnLocalPlayerBuilding</c> S 007860e0).
    /// </summary>
    public bool ToggleFreeFlight()
    {
        if (Mode == CameraMode.Standard) ResetView(CameraMode.FreeFlight);
        else if (Mode == CameraMode.FreeFlight) ResetView(CameraMode.Standard);
        else return false;
        return true;
    }

    /// <summary>
    /// <c>UpdateFreeFlyMode</c> S 00786ae0: with <c>v = 15 dt</c> and the factor 0.2 (1 while Shift is held), Left and Right
    /// strafe by ∓ <c>v f</c> from the focus, Up and Down move the focus along the whole move direction (its height kept) by
    /// ± <c>2 v f</c> (<c>SetFocusPointClamped</c>), and while the middle button is held the cursor's movement turns the view
    /// (<c>RotateLook(2 f dx, 2 f dy)</c>, no inversion option); then the eye is the focus and the look and move directions are
    /// the target direction. No ground or water clearance, no edge scrolling, no drag; the cursor is left alone (shown, not
    /// put back). [TODO] S 00786ae0: the look's second condition (<c>nMenu::System.uiSuppressed</c> and a query of the game
    /// system) is not built: the remake never suppresses the interface.
    /// </summary>
    CursorRequest UpdateFreeFlightMode(in CameraInput i)
    {
        float v = i.Dt * 15f;
        float f = i.Shift ? 1f : 0.2f;
        if (i.Left) Strafe(-(v * f), false);
        if (i.Right) Strafe(v * f, false);
        if (i.Up || i.Down)
        {
            var d = Normalized(MoveDir);
            if (i.Up)
            {
                float s = f * v + f * v;
                SetFocusClamped(new Vector3(Focus.X + s * d.X, Focus.Y + s * d.Y, Focus.Z + s * d.Z));
            }
            if (i.Down)
            {
                float s = -(v * f) + -(v * f);
                SetFocusClamped(new Vector3(Focus.X + s * d.X, Focus.Y + s * d.Y, Focus.Z + s * d.Z));
            }
        }
        if (i.Middle) RotateLook(2f * f * i.MouseMove.X, 2f * f * i.MouseMove.Y);
        Eye = Focus;
        LookDir = MoveDir = LookDirTarget;
        return new CursorRequest(null, false);
    }

    /// <summary>
    /// <c>MoveVertical</c> S 00785b90: the focus moved up by twice <paramref name="d"/> (<c>SetFocusPointClamped</c>).
    /// </summary>
    public void MoveVertical(float d) => SetFocusClamped(new Vector3(Focus.X, Focus.Y + 2f * d, Focus.Z));

    /// <summary>
    /// The scroll step of a frame: <c>s · 5 · s · 5 · min(25 dt, 1)</c> (S 00786e70).
    /// </summary>
    public static float ScrollStep(float scrollSpeed, float dt)
    {
        float f = dt * 25f;
        if (1f < f) f = 1f;
        return (float)((double)scrollSpeed * 5.0 * scrollSpeed * 5.0 * f);
    }

    /// <summary>
    /// <c>UpdateStandardMode</c> S 00786e70: the screen's edges (with border scrolling, while the window has the focus), the arrow
    /// keys, the middle-button drag, the right button entering the look-around mode, else the view solve.
    /// </summary>
    CursorRequest UpdateStandardMode(in CameraInput i)
    {
        SlowLookSmoothing = true;
        float v = ScrollStep(i.ScrollSpeed, i.Dt);
        if (i.BorderScrolling && i.Foreground && i.MouseKnown)
        {
            // the original's "within a pixel of the window's edge" in the cursor's steps: on a screen whose cursor moves by two of
            // the window's pixels (Retina) its last position at the right and the bottom edge is two short of the window's size,
            // so a band of one pixel never scrolls there
            float edge = Math.Max(1f, i.CursorStep);
            if (i.Mouse.X <= edge) Strafe(-v, false);
            if (i.Screen.X - edge <= i.Mouse.X) Strafe(v, false);
            if (i.Mouse.Y <= edge) MoveForward(v, true, false);
            if (i.Screen.Y - edge <= i.Mouse.Y) MoveForward(-v, true, false);
        }
        if (i.Up) MoveForward(v, true, false);
        if (i.Down) MoveForward(-v, true, false);
        if (i.Left) Strafe(-v, false);
        if (i.Right) Strafe(v, false);
        var cursor = new CursorRequest(true, false);
        if (i.Middle)
        {
            float k = (float)((double)i.ScrollSpeed * 10.0 * i.ScrollSpeed * 10.0);
            float dx = k * i.MouseDelta.X, dy = k * i.MouseDelta.Y;
            if (dx != 0f || dy != 0f)
            {
                if (!i.InvertScrolling)
                {
                    MoveForward(-dy * 40f, true, false);
                    Strafe(dx * 40f, false);
                }
                else
                {
                    MoveForward(dy * 40f, true, false);
                    Strafe(-dx * 40f, false);
                }
            }
            cursor = new CursorRequest(false, true);
        }
        if (i.RightButton)
        {
            Mode = CameraMode.LookAround;
            SavedLookDir = LookDirTarget;
            LookDirTarget = MoveDir;
            return cursor;
        }
        UpdateStandardView(false, 0.3f);
        return cursor;
    }

    /// <summary>
    /// <c>UpdateLookAroundMode</c> S 00787310: back to the standard mode when the right button is up; else (only for a frame of at
    /// most 0.25 s) the arrow keys move the eye over the ground, the mouse turns the view (its y inverted with the option), the
    /// view direction follows without smoothing and the eye stays above the ground and the water.
    /// </summary>
    CursorRequest UpdateLookAroundMode(in CameraInput i)
    {
        if (!i.RightButton)
        {
            Mode = CameraMode.Standard;
            LookDirTarget = SavedLookDir;
            return new CursorRequest(true, false);
        }
        if (!(i.Dt * 25f <= 6.25f)) return new CursorRequest(null, false);
        float v = (float)((double)i.ScrollSpeed * 5.0 * i.ScrollSpeed * 5.0 * i.Dt * 25.0);
        if (i.Up) MoveForward(v, true, true);
        if (i.Down) MoveForward(-v, true, true);
        if (i.Left) Strafe(-v, true);
        if (i.Right) Strafe(v, true);
        float dy = i.InvertLook ? -i.MouseDelta.Y : i.MouseDelta.Y;
        RotateLook(i.MouseDelta.X, dy);
        LookDir = MoveDir = LookDirTarget;
        float min = SampleTerrainHeight(Eye);
        float water = terrain.SeaLevelHeight;
        if (min < water + 5f) min = water + 5f;
        if (Eye.Y < min) Eye.Y = min;
        return new CursorRequest(false, true);
    }

    /// <summary>
    /// <c>UpdateStandardView</c> S 00785c10: the focus height (five samples ±10 averaged, at least the water + 5, plus 5, taken
    /// only when 10 or more from the last), the tilt by the zoom step (−0.5, −0.6, −0.8; unlocked, <see cref="TiltOf"/>), the turn eased by 0.245, the view
    /// direction smoothed by 0.4 or 0.9, the eye behind the focus along the direction with its y × 1.4 at
    /// <c>zoom · 0.3 · 70</c>, only its z blended with the last frame's by <paramref name="eyeLerp"/>, and lifted to the ground + 10
    /// (at least the water + 5).
    /// </summary>
    public void UpdateStandardView(bool keepOrientation, float eyeLerp)
    {
        var f = Focus;
        float h0 = SampleTerrainHeight(f);
        float h1 = SampleTerrainHeight(new Vector3(f.X + 10f, f.Y, f.Z));
        float h2 = SampleTerrainHeight(new Vector3(f.X - 10f, f.Y, f.Z));
        float h3 = SampleTerrainHeight(new Vector3(f.X, f.Y, f.Z + 10f));
        float h4 = SampleTerrainHeight(new Vector3(f.X, f.Y, f.Z - 10f));
        float height = (h1 + h0 + h2 + h3 + h4) / 5f;
        float water = terrain.SeaLevelHeight;
        if (height < water + 5f) height = water + 5f;
        float wanted = height + 5f;
        if (CachedFocusHeight < 0f || 10f <= MathF.Abs(CachedFocusHeight - wanted)) CachedFocusHeight = wanted;
        else wanted = CachedFocusHeight;
        Focus.Y = wanted;
        Vector3 dir;
        if (keepOrientation) dir = MoveDir;
        else
        {
            LookDirTarget.Y = CurrentTilt;
            LookDirTarget = Normalized(LookDirTarget);
            YawCurrent = (YawTarget - YawCurrent) * 0.245f + YawCurrent;
            float c = MathF.Cos(YawCurrent), s = MathF.Sin(YawCurrent);
            MoveDir = Normalized(new Vector3(c * LookDirTarget.X - s * LookDirTarget.Z, LookDirTarget.Y, c * LookDirTarget.Z + LookDirTarget.X * s));
            float k = SlowLookSmoothing ? 0.4f : 0.9f;
            LookDir = Normalized(new Vector3(LookDir.X + (MoveDir.X - LookDir.X) * k, LookDir.Y + (MoveDir.Y - LookDir.Y) * k,
                LookDir.Z + k * (MoveDir.Z - LookDir.Z)));
            dir = LookDir;
        }
        var d = Normalized(new Vector3(dir.X, dir.Y * 1.4f, dir.Z));
        float oldZ = Eye.Z;
        // ComputeEyeFromFocus S 00785040
        float dist = ZoomCurrent * 0.3f, neg = -DistanceScale;
        Eye = new Vector3(neg * dist * d.X + Focus.X, Focus.Y + d.Y * dist * neg, Focus.Z + neg * dist * d.Z);
        Eye.Z = (oldZ - Eye.Z) * eyeLerp + Eye.Z;
        float min = SampleTerrainHeight(Eye) + 10f;
        if (min < water + 5f) min = water + 5f;
        if (Eye.Y < min) Eye.Y = min;
    }
}
