using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The map camera's input actions (Godot's <c>InputMap</c>), so the controls can be rebound like any other action:
/// core.game declares them with their default keys and buttons when it loads, unless an action of that name already
/// exists (a player's own binding wins), and takes the ones it declared away when it unloads. The default bindings are
/// the remake's own for its free map camera; the match camera's controls follow the original's (camera-input-cutscenes.md).
/// </summary>
public static class CameraActions
{
    public const string Forward = "core.game.camera.forward";
    public const string Back = "core.game.camera.back";
    public const string Left = "core.game.camera.left";
    public const string Right = "core.game.camera.right";
    public const string TurnLeft = "core.game.camera.turn_left";
    public const string TurnRight = "core.game.camera.turn_right";
    public const string ZoomIn = "core.game.camera.zoom_in";
    public const string ZoomOut = "core.game.camera.zoom_out";

    /// <summary>
    /// Held while dragging moves the focus.
    /// </summary>
    public const string Drag = "core.game.camera.drag";

    /// <summary>
    /// Held while dragging turns and tilts.
    /// </summary>
    public const string Orbit = "core.game.camera.orbit";

    static readonly List<string> declared = new();

    /// <summary>
    /// The actions with their default events.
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
    /// Declares the actions that do not exist yet (core.game's <c>OnLoad</c>).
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
    /// Takes away the actions <see cref="Declare"/> added (core.game's <c>OnUnload</c>).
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
