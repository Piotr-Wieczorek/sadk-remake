namespace Sadk.Session;

/// <summary>
/// The original's offline pause, as rules without Godot (logic-core.md §3.1 "Pause"; ingame-ui.md §3.3.3): presentation
/// state, never a command, and not the session's game speed.
/// <list type="bullet">
/// <item><description><c>nMenu::System::TogglePause</c> S 005da400 does nothing in a network session (roles 1..4), while the game
/// screen is not open or while the cinematic screen is (<see cref="Allowed"/>). The pause key works while the session
/// hangs.</description></item>
/// <item><description><c>nMenu::Game::SetPaused</c> S 005ea9b0 keeps the speed scale (user profile +0x24) and sets it to 0, so no
/// tick becomes due while the frame loop goes on; unpausing gives back the kept value, raised to 1.0 when it is below
/// (<see cref="Resume"/>; a value that is not a number stays). It also pauses and resumes all sounds and fades the
/// pause panel in and out over 1.0 s.</description></item>
/// </list>
/// The remake pauses with <c>SceneTree.Paused</c> and feeds the tick driver no simulation time (the driver keeps running and
/// counts real time, so the session hangs after 2 s as the original's does); the speed itself stays simulation state, which
/// a pause never touches. The kept scale is the presentation's time scale.
/// </summary>
public sealed class LocalPause
{
    /// <summary>
    /// The game is paused (the original's <c>Game</c> +0xfff9).
    /// </summary>
    public bool Paused { get; private set; }

    /// <summary>
    /// The speed scale kept by the last pause (<c>Game</c> +0x11030).
    /// </summary>
    public float SavedScale { get; private set; } = 1f;

    /// <summary>
    /// Whether the pause key may act: a running local session (offline or a replay), its game screen open, no cinematic
    /// screen open.
    /// </summary>
    public static bool Allowed(IMatchHost? host, bool screenOpen, bool cinematicOpen) =>
        host is { Local: true } && screenOpen && !cinematicOpen;

    /// <summary>
    /// Pauses: keeps <c>currentScale</c>.
    /// </summary>
    public void Pause(float currentScale)
    {
        Paused = true;
        SavedScale = currentScale;
    }

    /// <summary>
    /// Unpauses: the scale to set again, the kept one but at least 1 (S 005ea9b0 compares with 1.0 and keeps the larger,
    /// so a scale of 0 kept while the options panel had stopped the game comes back as 1).
    /// </summary>
    public float Resume()
    {
        Paused = false;
        if (SavedScale < 1f) SavedScale = 1f;
        return SavedScale;
    }

    /// <summary>
    /// The simulation seconds a frame feeds the driver: none while paused, else the presentation's scaled step.
    /// </summary>
    public static double SimSeconds(bool paused, double scaledDelta) => paused ? 0 : scaledDelta;
}
