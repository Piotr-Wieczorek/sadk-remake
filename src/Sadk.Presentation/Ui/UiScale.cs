using Godot;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Ui;

/// <summary>
/// The interface's size: the game window's content scale (Godot's <c>Window.ContentScaleFactor</c>), which draws every screen,
/// layout and text that many times larger while the 3D view keeps the window's full resolution. The original draws its
/// layouts at their real pixels (it has no virtual resolution), so on a screen with many pixels per inch, a Retina screen
/// most of all, its interface comes out small; <see cref="InterfaceSettings.Size"/> sets the scale, and its default, Auto,
/// takes the screen's own (<see cref="Auto"/>). The remake's: the original has no such setting.
/// </summary>
public static class UiScale
{
    /// <summary>
    /// The window's content scale now: 2 draws the interface twice as large.
    /// </summary>
    public static float Factor { get; private set; } = 1;

    /// <summary>
    /// The screen's backing scale: how many of the window's pixels one of the system's points has (2 on a Retina screen;
    /// 1 on Windows and X11, where a point is a pixel).
    /// </summary>
    public static float ScreenScale { get; private set; } = 1;

    /// <summary>
    /// The cursor's smallest move in the viewport's units, <see cref="ScreenScale"/> ÷ <see cref="Factor"/>: the system moves
    /// it by whole points, which the content scale divides (the match camera's edge scrolling, <c>CameraInput.CursorStep</c>).
    /// </summary>
    public static float CursorStep => ScreenScale / Factor;

    /// <summary>
    /// How large the hardware cursor's pictures are drawn, <see cref="Factor"/> ÷ <see cref="ScreenScale"/>: macOS already
    /// draws a cursor picture's pixels as points, the other systems at the screen's pixels (<see cref="UiCursor"/>).
    /// </summary>
    public static float CursorScale => Factor / ScreenScale;

    /// <summary>
    /// After a change of <see cref="Factor"/> or <see cref="ScreenScale"/>.
    /// </summary>
    public static event Action? Changed;

    /// <summary>
    /// Scales <paramref name="window"/> (the game's root window) as the settings say, and again whenever the setting, the
    /// window's screen or its DPI change.
    /// </summary>
    public static void Attach(Window window)
    {
        Apply(window);
        InterfaceSettings.Current.Changed += () => Apply(window);
        // a window moved to a screen of another scale: macOS and Wayland say so, Windows resizes the window
        window.DpiChanged += () => Apply(window);
        window.SizeChanged += () => Apply(window);
    }

    /// <summary>
    /// The interface size Auto picks on a screen: its backing scale where the system has one (macOS, Wayland: 2 on a Retina
    /// screen), on Windows its display scaling (the screen's DPI over 96, to a quarter); 1 elsewhere and without a screen.
    /// </summary>
    public static float Auto(int screen)
    {
        if (DisplayServer.GetName() == "headless") return 1;
        float scale = DisplayServer.ScreenGetScale(screen);
        if (scale > 1) return scale;
        if (OS.GetName() == "Windows") return Math.Max(1, MathF.Round(DisplayServer.ScreenGetDpi(screen) / 96f * 4) / 4);
        return 1;
    }

    static void Apply(Window window)
    {
        bool headless = DisplayServer.GetName() == "headless";
        int screen = headless ? 0 : DisplayServer.WindowGetCurrentScreen();
        float screenScale = headless ? 1 : Math.Max(1, DisplayServer.ScreenGetScale(screen));
        int size = InterfaceSettings.Current.Size;
        float factor = size > 0 ? size / 100f : Auto(screen);
        if (factor == Factor && screenScale == ScreenScale && Mathf.IsEqualApprox(window.ContentScaleFactor, factor)) return;
        Factor = factor;
        ScreenScale = screenScale;
        window.ContentScaleFactor = factor;
        Changed?.Invoke();
    }
}
