using Godot;
using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// How the game's window is shown.
/// </summary>
public enum WindowMode
{
    /// <summary>
    /// A window of <see cref="WindowSettings.Width"/> × <see cref="WindowSettings.Height"/> (the original's "Windowed").
    /// </summary>
    Windowed,

    /// <summary>
    /// A borderless window over the whole screen (Godot's fullscreen mode; switching to other windows is instant).
    /// </summary>
    Borderless,

    /// <summary>
    /// Exclusive fullscreen (the original's "Fullscreen"; on Windows it allows variable refresh rates and may run a little
    /// faster). Godot keeps the screen's resolution; <see cref="Rendering.RenderSettings.RenderScale"/> lowers the 3D view's.
    /// </summary>
    Fullscreen,
}

/// <summary>
/// Waiting for the screen's refresh (Godot's V-Sync modes).
/// </summary>
public enum VSync
{
    Off,

    /// <summary>
    /// The original's (<c>engine.xml vsync="true"</c>; the default).
    /// </summary>
    On,

    Adaptive,
    Mailbox,
}

/// <summary>
/// The game window's settings (<c>&lt;Window&gt;</c> of the game folder's <c>settings.xml</c>): the mode, the windowed size, the
/// screen, V-Sync and the frame limit. The game applies them at the start, before the first picture, and again on every
/// <see cref="SettingsSection.NotifyChanged"/>. The defaults are the project's window (1600 × 900, windowed) and Godot's
/// V-Sync on, as the original; the original has no frame limiter.
/// </summary>
[SettingsSection("Window", "!engine.window")]
public sealed class WindowSettings : SettingsSection
{
    /// <summary>
    /// The run's window settings, the one object the game keeps in <c>settings.xml</c>.
    /// </summary>
    public static WindowSettings Current { get; } = new();

    [Setting("mode")]
    public WindowMode Mode { get; set; } = WindowMode.Windowed;

    /// <summary>
    /// The window's width in windowed mode (the project's <c>window/size/viewport_width</c>).
    /// </summary>
    [Setting("width", Min = 320, Max = 16384)]
    public int Width { get; set; } = 1600;

    /// <summary>
    /// The window's height in windowed mode.
    /// </summary>
    [Setting("height", Min = 240, Max = 16384)]
    public int Height { get; set; } = 900;

    /// <summary>
    /// The screen the window is shown on (0 the first); -1 leaves it where the system puts it.
    /// </summary>
    [Setting("screen", Min = -1, Max = 15)]
    public int Screen { get; set; } = -1;

    [Setting("vsync")]
    public VSync VSync { get; set; } = VSync.On;

    /// <summary>
    /// The most frames per second (0 none).
    /// </summary>
    [Setting("maxFps", Min = 0, Max = 1000, Choices = new[] { 0, 30, 60, 90, 120, 144, 165, 240 })]
    public int MaxFps { get; set; }

    /// <summary>
    /// Shows the window as the settings say (nothing on a display server without windows, such as <c>--headless</c>).
    /// </summary>
    public void Apply()
    {
        Godot.Engine.MaxFps = MaxFps;
        if (DisplayServer.GetName() == "headless") return;
        var vsync = VSync switch
        {
            VSync.Off => DisplayServer.VSyncMode.Disabled,
            VSync.Adaptive => DisplayServer.VSyncMode.Adaptive,
            VSync.Mailbox => DisplayServer.VSyncMode.Mailbox,
            _ => DisplayServer.VSyncMode.Enabled,
        };
        // only a change (a driver that cannot change it warns at every call)
        if (DisplayServer.WindowGetVsyncMode() != vsync) DisplayServer.WindowSetVsyncMode(vsync);
        int screen = Screen >= 0 && Screen < DisplayServer.GetScreenCount() ? Screen : DisplayServer.WindowGetCurrentScreen();
        var mode = Mode switch
        {
            WindowMode.Borderless => DisplayServer.WindowMode.Fullscreen,
            WindowMode.Fullscreen => DisplayServer.WindowMode.ExclusiveFullscreen,
            _ => DisplayServer.WindowMode.Windowed,
        };
        // a full screen goes to the screen first; a window leaves the full screen first, then gets its size there
        if (mode != DisplayServer.WindowMode.Windowed)
        {
            if (DisplayServer.WindowGetCurrentScreen() != screen) DisplayServer.WindowSetCurrentScreen(screen);
            if (DisplayServer.WindowGetMode() != mode) DisplayServer.WindowSetMode(mode);
            return;
        }
        var area = DisplayServer.ScreenGetUsableRect(screen);
        var size = new Vector2I(Width, Height);
        // a window that does not fit between the taskbar and the screen's edges (the screen's own size, say) is shown
        // maximized: as large as the screen allows, with its title bar
        bool fits = area.Size.X <= 0 || area.Size.Y <= 0 || (size.X <= area.Size.X && size.Y <= area.Size.Y);
        if (!fits)
        {
            if (DisplayServer.WindowGetCurrentScreen() != screen) DisplayServer.WindowSetCurrentScreen(screen);
            if (DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Maximized)
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized);
            return;
        }
        if (DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Windowed)
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        bool moved = DisplayServer.WindowGetCurrentScreen() != screen;
        if (DisplayServer.WindowGetSize() == size && !moved) return;
        DisplayServer.WindowSetSize(size);
        DisplayServer.WindowSetPosition(area.Position + (area.Size - size) / 2);
    }

    /// <summary>
    /// The screen's own resolution (the size a full screen always has: Godot does not change the screen's mode).
    /// </summary>
    public static Vector2I ScreenSize(int screen = -1) =>
        DisplayServer.GetName() == "headless" ? new Vector2I(3840, 2160)
            : DisplayServer.ScreenGetSize(screen < 0 ? DisplayServer.WindowGetCurrentScreen() : screen);

    /// <summary>
    /// The window sizes the options screen offers on a screen, largest first: the screen's own resolution, the common
    /// sizes below it, and the size set. Godot cannot list a screen's display modes, and a window may have any size,
    /// so these are suggestions; one that does not fit beside the taskbar opens maximized (<see cref="Apply"/>).
    /// </summary>
    public IReadOnlyList<Vector2I> Sizes(int screen = -1)
    {
        var native = ScreenSize(screen);
        var common = new Vector2I[]
        {
            new(3840, 2160), new(3440, 1440), new(2560, 1600), new(2560, 1440), new(2560, 1080), new(1920, 1200),
            new(1920, 1080), new(1680, 1050), new(1600, 900), new(1440, 900), new(1366, 768), new(1280, 1024),
            new(1280, 800), new(1280, 720), new(1024, 768), new(800, 600),
        };
        return common.Where(s => s.X <= native.X && s.Y <= native.Y).Prepend(native).Append(new Vector2I(Width, Height))
                     .Distinct().OrderByDescending(s => s.X).ThenByDescending(s => s.Y).ToList();
    }
}
