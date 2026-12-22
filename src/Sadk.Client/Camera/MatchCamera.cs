using Godot;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Camera;

/// <summary>
/// A map's ground for the original's camera (<see cref="ICameraTerrain"/>) from the remake's map geometry: the original's world
/// is the Godot world with z negated (<see cref="MapGeometry"/>).
/// </summary>
public sealed class MapCameraTerrain : ICameraTerrain
{
    readonly MapGeometry g;

    public MapCameraTerrain(MapGeometry geometry) => g = geometry;

    /// <summary>
    /// <c>g_MapVertexWidth</c> (S 00880fa8), <c>g_MapVertexHeight</c> (S 00880fac): the elevation grid's columns and rows, the
    /// map's vertices (four per cell and row), not its cells.
    /// </summary>
    public int VertexWidth => g.Map.VertexWidth;
    public int VertexHeight => g.Map.VertexHeight;
    public float SeaLevelHeight => g.WaterY;

    public float GroundHeight(float x, float z) => g.HeightAt(x, -z);

    /// <summary>
    /// <c>TerrainGrid::FindNearestVertex</c> S 00687570: the row <c>round(2 · ((z − originZ) / stepZ + 0.5) − 0.5) &gt;&gt; 1</c> and
    /// the column likewise from x (less half a step on odd rows), both rounded as the FPU's default (to the nearest, ties to even),
    /// then the nearest of the 3 × 3 vertices around them by the squared distance in three dimensions, within the elevation grid
    /// (<see cref="VertexWidth"/> × <see cref="VertexHeight"/>).
    /// </summary>
    public (int X, int Y) NearestVertex(Vector3 p) => Nearest(p, g.StepX, g.StepZ, g.OriginX, g.OriginZ, VertexWidth, VertexHeight,
        (vx, vy) => g.Map.HeightAt(vx, vy) * g.HeightScale);

    /// <summary>
    /// <see cref="NearestVertex"/> on a grid given by its steps, origin, size and vertex heights.
    /// </summary>
    public static (int X, int Y) Nearest(Vector3 p, float stepX, float stepZ, float originX, float originZ, int width, int height,
                                         Func<int, int, float> vertexHeight)
    {
        float a = (p.Z - originZ) * (1f / stepZ) + 0.5f;
        int row = (int)MathF.Round(a + a - 0.5f, MidpointRounding.ToEven) >> 1;
        float bx = p.X - originX;
        float b = (row & 1) == 0 ? bx * (1f / stepX) + 0.5f : (1f / stepX) * (bx - stepX * 0.5f) + 0.5f;
        b += b;
        int col = (int)MathF.Round(b - 0.5f, MidpointRounding.ToEven) >> 1;
        float best = float.MaxValue;
        (int, int) found = (-1, -1);
        for (int dy = -1; dy < 2; dy++)
            for (int dx = -1; dx < 2; dx++)
            {
                int x = col + dx, y = row + dy;
                if (x < 0 || y < 0 || x >= width || y >= height) continue;
                float wx = x * stepX + originX;
                if ((y & 1) != 0) wx = stepX * 0.5f + wx;
                float hy = vertexHeight(x, y) - p.Y;
                float hz = y * stepZ + originZ - p.Z;
                float d = hz * hz + hy * hy + (wx - p.X) * (wx - p.X);
                if (d < best)
                {
                    best = d;
                    found = (x, y);
                }
            }
        return found;
    }
}

/// <summary>
/// The original's match camera in a match (<c>nGame::Camera</c>, camera-input-cutscenes.md §3.1 to §3.5; the rules are
/// <see cref="CameraRules"/>), the user setting <see cref="CoreGameSettings.CameraStyle"/> <c>Original</c>: it drives the world
/// renderer's camera every frame in real time (<c>nGame::System::Update</c> S 00780d20 runs it whatever the game speed, also while
/// paused). Its input as the game screen gets it (<c>nMenu::Game</c>'s handlers, §3.9): only what the interface leaves
/// (<c>_UnhandledInput</c>): the arrow keys held (the key map), Insert and Delete turn, the wheel zooms, H goes home, the middle
/// button drags, the right button looks around; the mouse position for the window's edges once the mouse has moved over the
/// window [inferred: the original's cursor starts away from the edges]. Its keys are input actions (<see cref="Actions"/>),
/// rebindable; the engine's <see cref="CameraActions.ResetOrientation"/> (R) turns it back to its start orientation. The scroll
/// speed, border scrolling, invert scrolling, invert mouse and the zoom (unlocked or the original's steps,
/// <see cref="CoreGameSettings.ZoomName"/>) are core.game's user settings (<see cref="CoreGameSettings"/>).
/// </summary>
public sealed partial class MatchCamera : Node
{
    public const string Up = "core.game.camera.up", Down = "core.game.camera.down", Left = "core.game.camera.left", Right = "core.game.camera.right";
    public const string TurnRight = "core.game.camera.turnright", TurnLeft = "core.game.camera.turnleft";
    public const string ZoomIn = "core.game.camera.zoomin", ZoomOut = "core.game.camera.zoomout";
    public const string Home = "core.game.camera.home", Drag = "core.game.camera.drag", Look = "core.game.camera.look";

    /// <summary>
    /// The camera's keys with the original's (camera-input-cutscenes.md §3.9): the four arrows (virtual keys 0x25..0x28), Delete
    /// (0x2e) and Insert (0x2d), the wheel, <c>h</c>, the middle and the right button.
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (Up, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Up } }),
        (Down, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Down } }),
        (Left, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Left } }),
        (Right, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Right } }),
        (TurnRight, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Delete } }),
        (TurnLeft, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Insert } }),
        (ZoomIn, new InputEvent[] { new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp } }),
        (ZoomOut, new InputEvent[] { new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown } }),
        (Home, new InputEvent[] { new InputEventKey { Keycode = Key.H } }),
        (Drag, new InputEvent[] { new InputEventMouseButton { ButtonIndex = MouseButton.Middle } }),
        (Look, new InputEvent[] { new InputEventMouseButton { ButtonIndex = MouseButton.Right } }),
    };

    static readonly string[] HoldActions = { Up, Down, Left, Right, Drag, Look };

    readonly WorldRenderer renderer = null!;
    readonly Action<Action<Vector3?>> home = null!;
    readonly HashSet<string> held = new();
    Vector2 anchor, lastMouse;
    bool anchored, mouseKnown, shift, lastMouseKnown;
    // the drag's and the look-around's captured pointer, asked of the pointer's owner (CursorMode) while it stands
    IDisposable? cursorHidden;
    // the pointer's motion while it is captured, summed over the frame's events, and whether the capture's first frame is still to
    // come (the system may move the pointer when the capture begins: that frame's motion is dropped)
    Vector2 capturedMotion;
    bool captureStarting;
    float lastDt;

    /// <summary>
    /// The camera's state and rules.
    /// </summary>
    public CameraRules Rules { get; } = null!;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MatchCamera() { }

    /// <param name="renderer">the renderer whose camera this drives</param>
    /// <param name="terrain">the map's ground</param>
    /// <param name="home">asks for the Godot position of the local player's first finished storage building and hands it, or
    /// null, to the continuation (<c>FocusOnLocalPlayerBuilding</c> S 007860e0)</param>
    public MatchCamera(WorldRenderer renderer, ICameraTerrain terrain, Action<Action<Vector3?>> home)
    {
        this.renderer = renderer;
        this.home = home;
        Name = "MatchCamera";
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = WorldRenderer.CameraProcessPriority;
        Rules = new CameraRules(terrain);
    }

    static Vector3 FromGodot(Vector3 v) => new(v.X, v.Y, -v.Z);
    static Vector3 ToGodot(Vector3 v) => new(v.X, v.Y, -v.Z);

    /// <summary>
    /// The ground point the view is built around, in Godot's world.
    /// </summary>
    public Vector3 Focus => ToGodot(Rules.Focus);

    /// <summary>
    /// <c>Activate</c> S 007868f0 with <c>ResetView(0)</c> S 007867c0: the start view, on the local player's storage building.
    /// </summary>
    public void Activate()
    {
        Rules.ResetView();
        GoHome();
        Apply();
    }

    /// <summary>
    /// The start view (<see cref="Activate"/>) looking at a Godot ground point the free camera looked at
    /// (<see cref="CameraRules.TakeOver"/>).
    /// </summary>
    public void TakeOver(Vector3 godotLookedAt)
    {
        Rules.ResetView();
        Rules.TakeOver(FromGodot(godotLookedAt));
        Apply();
    }

    /// <summary>
    /// The ground point the view looks at, in Godot's world (<see cref="CameraRules.LookedAt"/>).
    /// </summary>
    public Vector3 LookedAt => ToGodot(Rules.LookedAt());

    /// <summary>
    /// The typed cheat <c>ThatsANiceView</c> (S 005ec340, <see cref="CameraRules.ToggleFreeFlight"/>): free flight from the
    /// standard mode, the standard mode from free flight, each through <c>ResetView</c> with its
    /// <c>FocusOnLocalPlayerBuilding</c>; nothing in another mode.
    /// </summary>
    public void ToggleFreeFlight()
    {
        if (!Rules.ToggleFreeFlight()) return;
        GoHome();
        Apply();
    }

    /// <summary>
    /// <c>ResetToStandardMode</c> S 00784eb0 when the camera is in another mode (<c>Messages::Update</c> S 005f86a0 before a
    /// message's jump).
    /// </summary>
    public void ToStandardMode()
    {
        if (Rules.Mode != CameraRules.CameraMode.Standard) Rules.ResetToStandardMode();
    }

    /// <summary>
    /// The name of the camera's mode (<see cref="CameraRules.ModeName"/>, <see cref="CameraModes"/>).
    /// </summary>
    public string ModeName => Rules.ModeName;

    /// <summary>
    /// Enters the mode of <paramref name="name"/> (<see cref="CameraRules.Enter"/>): the holds of the mode before end
    /// (<see cref="Park"/>). False, and nothing changes, when the current scope has no mode of the name. The cutscene's name
    /// enters it without a path (<see cref="PlayCutscene"/> plays one).
    /// </summary>
    public bool EnterMode(string name)
    {
        if (!CameraModes.Registry.Current.Contains(name)) return false;
        Park();
        return Rules.Enter(name);
    }

    Cinematics.CutscenePath? cutscene;

    /// <summary>
    /// The camera path that drives the view in the scripted cutscene mode (5), or null.
    /// </summary>
    public Cinematics.CutscenePath? Cutscene => cutscene;

    /// <summary>
    /// <c>CutsceneCamera::Start</c> S 0078a840: the path plays from its start (<see cref="Cinematics.CutscenePath.Start"/>), the
    /// camera in the cutscene mode (<see cref="CameraRules.EnterCutscene"/>) with the path's first pose, a jump of the view. The
    /// holds of the other modes end.
    /// </summary>
    public void PlayCutscene(Cinematics.CutscenePath path)
    {
        Park();
        cutscene = path;
        path.Start();
        Rules.EnterCutscene();
        PoseFromCutscene();
        renderer.JumpView();
        Apply();
    }

    /// <summary>
    /// <c>Unk_StopActiveSubAndNotify</c> S 0078a730: a playing path stops and the camera goes back to the standard mode
    /// (<c>ResetToStandardMode</c> S 00784eb0), its view on the focus it had before the path.
    /// </summary>
    public void StopCutscene()
    {
        if (cutscene is not { Playing: true } path) return;
        path.Stop();
        cutscene = null;
        Rules.ResetToStandardMode();
        renderer.JumpView();
    }

    // CutsceneCamera::Tick S 0078a8a0: the path's pose to the camera
    void PoseFromCutscene()
    {
        if (cutscene is { Position: { } eye, LookDirection: { } look }) Rules.SetCutscenePose(eye, look);
    }

    // asked of the match (a question to the simulation's thread, answered at once at the match's set-up, else with the next
    // frame): the view jumps when the answer names a building
    void GoHome() => home(at =>
    {
        if (at is not { } point || !IsInstanceValid(this)) return;
        Rules.FocusOn(FromGodot(point));
        renderer.JumpView();
        Apply();
    });

    /// <summary>
    /// <c>FocusOnCell</c> S 00785fe0 / <c>FocusOnVertex</c> S 00786060 for a cell's or vertex's Godot position: a jump of the
    /// view (<see cref="WorldRenderer.JumpView"/>).
    /// </summary>
    public void FocusOn(Vector3 godot)
    {
        renderer.JumpView();
        MoveFocus(godot);
    }

    /// <summary>
    /// <see cref="FocusOn"/> without a jump of the view: the same focus as <c>FocusOnVertex</c> S 00786060, for a camera that
    /// follows the cursor from frame to frame (a left drag over the minimap), whose terrain catches up as it does for a scroll.
    /// </summary>
    public void MoveFocus(Vector3 godot)
    {
        Rules.FocusOn(FromGodot(godot));
        Apply();
    }

    /// <summary>
    /// The camera to a ground point (a position given to an unattended run): the vertex nearest to it, focused as
    /// <c>FocusOnVertex</c> S 00786060.
    /// </summary>
    public void FocusOnPoint(Vector3 godot, MapGeometry g)
    {
        var p = FromGodot(godot);
        p.Y = g.HeightAt(godot.X, godot.Z);
        var (vx, vy) = new MapCameraTerrain(g).NearestVertex(p);
        if (vx < 0) return;
        FocusOn(g.Vertex(vx, vy));
    }

    void Apply()
    {
        var eye = ToGodot(Rules.Eye);
        var look = ToGodot(Rules.LookDir);
        if (look.LengthSquared() < 1e-12f) return;
        var up = Mathf.Abs(look.Normalized().Dot(Vector3.Up)) > 0.999f ? Vector3.Forward : Vector3.Up;
        renderer.Camera.LookAtFromPosition(eye, eye + look, up);
        if (Rules.Mode == CameraRules.CameraMode.Cutscene)
        {
            // the focus stays the standard mode's; the terrain and the fog follow the ground point the path looks at
            var at = ToGodot(Rules.CutsceneViewPoint());
            float d = eye.DistanceTo(at);
            renderer.SetView(at, d > 1e-3f ? d : renderer.ReferenceEyeDistance);
            return;
        }
        // in free flight the eye is the focus: the fog and the shadows' range take the reference distance (the remake's own)
        float distance = eye.DistanceTo(Focus);
        renderer.SetView(Focus, distance > 1e-3f ? distance : renderer.ReferenceEyeDistance);
    }

    /// <summary>
    /// Whether a press of a hold action starts the hold. The second press of a right double click does not start the look-around:
    /// Windows sends <c>WM_RBUTTONDBLCLK</c>, which reaches the game screen's third right-button slot (S 0072db80, returns 0)
    /// and not <c>OnMouseButton1Down</c> S 005eab40, so the "right held" byte that <c>UpdateStandardMode</c> S 00786e70 reads
    /// is never set [known]. The other buttons are not known to differ.
    /// </summary>
    /// <param name="action">the hold action</param>
    /// <param name="doubleClick">the press is the second of a double click</param>
    public static bool StartsHold(string action, bool doubleClick) => !(action == Look && doubleClick);

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventMouseMotion m) return;
        mouseKnown = true;
        if (Captured) capturedMotion += m.Relative;
    }

    // the pointer is held by this camera's request: its motion comes as the events' relative moves, its position stays
    bool Captured => cursorHidden is not null && !Headless && Input.MouseMode == Input.MouseModeEnum.Captured;

    public override void _UnhandledInput(InputEvent e)
    {
        // Shift as a key of the camera's key set (HandleKeyDown S 00787790 records VK 0x10 unless a text field has the focus)
        if (e is InputEventKey { Keycode: Key.Shift } k) shift = k.Pressed && GetViewport().GuiGetFocusOwner() is null;
        foreach (var a in HoldActions)
        {
            if (e.IsActionPressed(ActionName(a)))
            {
                if (StartsHold(a, e is InputEventMouseButton { DoubleClick: true })) held.Add(a);
            }
            else if (e.IsActionReleased(ActionName(a))) held.Remove(a);
        }
        if (e.IsActionPressed(ActionName(ZoomIn))) Rules.WheelUp(lastDt, shift);
        else if (e.IsActionPressed(ActionName(ZoomOut))) Rules.WheelDown(lastDt, shift);
        else if (e.IsActionPressed(ActionName(TurnRight))) Rules.TurnDelete();
        else if (e.IsActionPressed(ActionName(TurnLeft))) Rules.TurnInsert();
        // 'h' (nMenu::Game::OnChar S 005eb180): home, in the standard mode
        else if (e.IsActionPressed(ActionName(Home)) && Rules.Mode == CameraRules.CameraMode.Standard) GoHome();
        // the remake's: the start orientation again, the zoom and the focus kept (the engine's action, as the free camera's)
        else if (e.IsActionPressed(ActionName(CameraActions.ResetOrientation))) Rules.ResetOrientation();
    }

    /// <summary>
    /// The launch option <c>--no-border-scroll</c> (after Godot's <c>--</c>): the cursor at the window's edge does not scroll
    /// the view, whatever the setting says. For unattended runs: a scripted click makes the mouse known to the camera
    /// (<c>MouseKnown</c>), which then reads the machine's real cursor, and one resting at a screen edge scrolls the view off
    /// the map before the run's screenshot.
    /// </summary>
    public static bool NoBorderScrolling { get; } = OS.GetCmdlineUserArgs().Contains("--no-border-scroll");

    // the display server's name, which cannot change while the game runs, asked once: a string from Godot is made anew per call
    static bool? headless;
    static bool Headless => headless ??= DisplayServer.GetName() == "headless";

    // an action's name as Godot's StringName, kept by the actions' registry: a string passed where Godot takes a StringName
    // makes a new one per call, a tracked object with a finalizer, and the camera's actions are tested per event and frame
    static StringName ActionName(string action) => InputActions.Name(action);

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // a release the interface took ends the hold as well
        held.RemoveWhere(static a => !Input.IsActionPressed(ActionName(a)));
        if (!Input.IsKeyPressed(Key.Shift)) shift = false;
        var viewport = GetViewport();
        var screen = viewport.GetVisibleRect().Size;
        var mouse = viewport.GetMousePosition();
        bool dragging = held.Contains(Drag) || held.Contains(Look);
        if (dragging && !anchored)
        {
            anchor = mouse;
            anchored = true;
        }
        // GetMoveDelta S 004925c0: the cursor's move since the previous frame in fractions of the screen. The original puts the
        // cursor back where the drag began every frame (RestorePreviousPositionClamped S 00492880) and reads its move from there;
        // the remake captures the pointer instead (Godot's captured mouse: its motion comes as relative moves and it stays put),
        // so the move is the frame's motion even where a program cannot move the pointer or the move back lands late (a view that
        // turned on and on while the button was held); the pointer is at the drag's start for the rules meanwhile
        bool captured = Captured && anchored;
        Vector2 motion = captureStarting ? Vector2.Zero : capturedMotion;
        capturedMotion = Vector2.Zero;
        if (captured) captureStarting = false;
        if (captured) mouse = anchor;
        var deltaMouse = !dragging || screen.X <= 0 || screen.Y <= 0 ? Vector2.Zero
            : captured ? new Vector2(motion.X / screen.X, motion.Y / screen.Y)
            : new Vector2((mouse.X - anchor.X) / screen.X, (mouse.Y - anchor.Y) / screen.Y);
        var moved = screen.X <= 0 || screen.Y <= 0 ? Vector2.Zero
            : captured ? new Vector2(motion.X / screen.X, motion.Y / screen.Y)
            : lastMouseKnown ? new Vector2((mouse.X - lastMouse.X) / screen.X, (mouse.Y - lastMouse.Y) / screen.Y) : Vector2.Zero;
        lastDt = (float)renderer.Clock.RealDelta;
        var input = new CameraInput
        {
            Dt = lastDt,
            Mouse = mouse, MouseDelta = deltaMouse, MouseMove = moved, Shift = shift, Screen = screen,
            Foreground = !Headless && DisplayServer.WindowIsFocused(), MouseKnown = mouseKnown,
            Up = held.Contains(Up), Down = held.Contains(Down), Left = held.Contains(Left), Right = held.Contains(Right),
            Middle = held.Contains(Drag), RightButton = held.Contains(Look),
            ScrollSpeed = CoreGameSettings.ScrollSpeed, BorderScrolling = CoreGameSettings.BorderScrolling && !NoBorderScrolling,
            InvertScrolling = CoreGameSettings.InvertScrolling, InvertLook = CoreGameSettings.InvertLook,
            CursorStep = UiScale.CursorStep,
        };
        Rules.SetZoomMode(CoreGameSettings.Zoom == MatchCameraZoom.Unlocked);
        var cursor = Rules.Update(input);
        // CutsceneCamera::Tick S 0078a8a0 after Camera::Update (nGame::System::Update S 00780d20), with the real frame time; at
        // the path's end (IsFinished S 0078d190) CameraSpline::Stop and ResetToStandardMode S 00784eb0
        if (cutscene is { } path && Rules.Mode == CameraRules.CameraMode.Cutscene)
        {
            path.Update(lastDt);
            PoseFromCutscene();
            if (path.Finished) StopCutscene();
        }
        else if (cutscene is not null && Rules.Mode != CameraRules.CameraMode.Cutscene) cutscene = null;
        if (cursor.Restore && anchored && !captured)
        {
            // RestorePreviousPositionClamped S 00492880: back to where it was, within 1 % .. 99 % of the window
            var to = new Vector2(Math.Clamp(anchor.X, 0.01f * screen.X, 0.99f * screen.X), Math.Clamp(anchor.Y, 0.01f * screen.Y, 0.99f * screen.Y));
            anchor = to;
            if (!Headless) viewport.WarpMouse(to);
        }
        if (cursor.Show is { } show)
        {
            if (!show && cursorHidden is null)
            {
                cursorHidden = CursorMode.Request(Look, CursorState.Captured);
                captureStarting = true;
                capturedMotion = Vector2.Zero;
            }
            else if (show) ReleaseCursor();
        }
        if (!dragging) anchored = false;
        lastMouse = Captured ? anchor : viewport.GetMousePosition();
        lastMouseKnown = true;
        Apply();
    }

    // the pointer given back, where the drag began (the original's stays there: it is put back every frame)
    void ReleaseCursor()
    {
        if (cursorHidden is null) return;
        bool wasCaptured = Captured;
        cursorHidden.Dispose();
        cursorHidden = null;
        captureStarting = false;
        capturedMotion = Vector2.Zero;
        if (wasCaptured && IsInsideTree() && DisplayServer.GetName() != "Wayland") GetViewport().WarpMouse(anchor);
    }

    /// <summary>
    /// The camera steps aside (<see cref="MatchView.TakeCamera"/>): the held keys and buttons end and the drag's and look-around's captured
    /// pointer is given back, so nothing of a hold outlives it.
    /// </summary>
    public void Park()
    {
        held.Clear();
        anchored = false;
        lastMouseKnown = false;
        ReleaseCursor();
    }

    public override void _ExitTree() => ReleaseCursor();
}
