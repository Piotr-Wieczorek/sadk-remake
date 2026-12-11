using Godot;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The free camera's input actions (Godot's <c>InputMap</c>), so the controls can be rebound like any other action. The
/// engine declares them once when the game starts through <see cref="InputActions"/>: the player's bindings
/// from <c>settings.xml &lt;Input&gt;</c> where it has them, else these defaults. The default bindings are the remake's own
/// for its free orbit camera (<see cref="OrbitCamera"/>); the match camera's controls follow the original's
/// (camera-input-cutscenes.md).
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
    /// Turns the camera back to its start orientation, keeping the zoom and the focus: the free camera (<see cref="OrbitCamera"/>)
    /// and core.game's original match camera. Bound to R by default: a key neither the original (its keys,
    /// camera-input-cutscenes.md §3.9: the arrows, Insert, Delete, Shift, H, P, X and the layouts' hotkeys; <c>r</c> only toggles
    /// a developer's AI view while its debug button is held, <c>GameAiDebugToggle::HandleDebugKey</c> S 0061a9c0) nor the remake
    /// otherwise uses.
    /// </summary>
    public const string ResetOrientation = "engine.camera.reset_orientation";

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
        // Q and E, and the original's Insert and Delete (its match camera's turn keys, HandleKeyDown S 00787790)
        (TurnLeft, new InputEvent[] { Key(Godot.Key.Q), Key(Godot.Key.Insert) }),
        (TurnRight, new InputEvent[] { Key(Godot.Key.E), Key(Godot.Key.Delete) }),
        (ZoomIn, new InputEvent[] { Mouse(MouseButton.WheelUp), Key(Godot.Key.Plus), Key(Godot.Key.KpAdd) }),
        (ZoomOut, new InputEvent[] { Mouse(MouseButton.WheelDown), Key(Godot.Key.Minus), Key(Godot.Key.KpSubtract) }),
        (Drag, new InputEvent[] { Mouse(MouseButton.Left) }),
        (Orbit, new InputEvent[] { Mouse(MouseButton.Right) }),
        (ResetOrientation, new InputEvent[] { Key(Godot.Key.R) }),
    };

    /// <summary>
    /// Declares the actions that do not exist yet (once, when the game starts, after the settings are read).
    /// </summary>
    public static void Declare()
    {
        foreach (var (action, events) in Defaults)
            if (InputActions.Declare(action, events)) declared.Add(action);
    }

    /// <summary>
    /// Takes away the actions <see cref="Declare"/> added.
    /// </summary>
    public static void Remove()
    {
        foreach (var action in declared) InputActions.Remove(action);
        declared.Clear();
    }

    static InputEventKey Key(Key k) => new() { PhysicalKeycode = k };
    static InputEventMouseButton Mouse(MouseButton b) => new() { ButtonIndex = b };
}
