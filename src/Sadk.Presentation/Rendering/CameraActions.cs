using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The free camera's input actions (Godot's <c>InputMap</c>), so the controls can be rebound like any other action. The
/// engine declares them once when the game starts, with their default keys and buttons, unless an action of that name
/// already exists (a player's own binding wins). The default bindings are the remake's own for its free orbit camera
/// (<see cref="OrbitCamera"/>); the match camera's controls follow the original's (camera-input-cutscenes.md).
/// </summary>
public static class CameraActions
{
    public const string Forward = "engine.camera.forward";
    public const string Back = "engine.camera.back";
    public const string Left = "engine.camera.left";
    public const string Right = "engine.camera.right";
    public const string TurnLeft = "engine.camera.turn_left";
    public const string TurnRight = "engine.camera.turn_right";
    public const string ZoomIn = "engine.camera.zoom_in";
    public const string ZoomOut = "engine.camera.zoom_out";

    /// <summary>
    /// Held while dragging moves the focus.
    /// </summary>
    public const string Drag = "engine.camera.drag";

    /// <summary>
    /// Held while dragging turns and tilts.
    /// </summary>
    public const string Orbit = "engine.camera.orbit";

    static readonly List<string> declared = new();

    /// <summary>
    /// The actions with their default events (the remake's own).
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Defaults => new (string, InputEvent[])[]
    {
        (Forward, new InputEvent[] { Key(Godot.Key.W), Key(Godot.Key.Up) }),
        (Back, new InputEvent[] { Key(Godot.Key.S), Key(Godot.Key.Down) }),
        (Left, new InputEvent[] { Key(Godot.Key.A), Key(Godot.Key.Left) }),
        (Right, new InputEvent[] { Key(Godot.Key.D), Key(Godot.Key.Right) }),
        (TurnLeft, new InputEvent[] { Key(Godot.Key.Q) }),
        (TurnRight, new InputEvent[] { Key(Godot.Key.E) }),
        (ZoomIn, new InputEvent[] { Mouse(MouseButton.WheelUp), Key(Godot.Key.Plus), Key(Godot.Key.KpAdd) }),
        (ZoomOut, new InputEvent[] { Mouse(MouseButton.WheelDown), Key(Godot.Key.Minus), Key(Godot.Key.KpSubtract) }),
        (Drag, new InputEvent[] { Mouse(MouseButton.Left) }),
        (Orbit, new InputEvent[] { Mouse(MouseButton.Right) }),
    };

    /// <summary>
    /// Declares the actions that do not exist yet (once, when the game starts).
    /// </summary>
    public static void Declare()
    {
        foreach (var (action, events) in Defaults)
        {
            if (InputMap.HasAction(action)) continue;
            InputMap.AddAction(action);
            foreach (var e in events) InputMap.ActionAddEvent(action, e);
            declared.Add(action);
        }
    }

    /// <summary>
    /// Takes away the actions <see cref="Declare"/> added.
    /// </summary>
    public static void Remove()
    {
        foreach (var action in declared)
            if (InputMap.HasAction(action)) InputMap.EraseAction(action);
        declared.Clear();
    }

    static InputEventKey Key(Key k) => new() { PhysicalKeycode = k };
    static InputEventMouseButton Mouse(MouseButton b) => new() { ButtonIndex = b };
}
