using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// A system that stops while a campaign map's cinematic screen is open (camera-input-cutscenes.md §3.8; the capability of
/// <see cref="GameCinematic"/>): every system of the match that implements it is told when the cinematic begins and ends, in
/// tick order. core.game's are the computer players (their enabled byte kept and cleared), the chests (disabled) and the
/// sacrifices (paused, the running ones shifted by the pause at the end), the three of <c>nGame::System::BeginCinematic</c>
/// S 00782b60 and <c>EndCinematic</c> S 00782bb0; a mod's system that should stand still while the screen is open implements it
/// too.
/// </summary>
[ModApi(Since = "0.4")]
[Capability]
public interface ICinematicPause
{
    /// <summary>
    /// The cinematic began.
    /// </summary>
    void BeginCinematic();

    /// <summary>
    /// The cinematic ended.
    /// </summary>
    void EndCinematic();
}

/// <summary>
/// The game's cinematic pair (camera-input-cutscenes.md §3.8): what a campaign map's cinematic stops in the simulation while
/// its screen is open. The original runs it from the cinematic screen (<c>nMenu::Cinematic::OnShow</c> S 005fbd30,
/// <c>OnHide</c> S 005faee0); the remake from <c>menu.startCinematic</c> and the command <see cref="CinematicFinished"/>, at the
/// same moments of the match. The screen's flag <c>nGame::System +0x635</c>, which stops the autosave, is the presentation's
/// (<c>CinematicOpen</c>).
/// </summary>
[ModApi(Since = "0.4")]
public static class GameCinematic
{
    /// <summary>
    /// <c>nGame::System::BeginCinematic</c> S 00782b60: every <see cref="ICinematicPause"/> of the world, in tick order
    /// (the original's order is the computer players, the chests, the sacrifices; their steps do not depend on each other).
    /// </summary>
    public static void Begin(World world)
    {
        foreach (var s in world.Capabilities<ICinematicPause>()) s.BeginCinematic();
    }

    /// <summary>
    /// <c>nGame::System::EndCinematic</c> S 00782bb0: every <see cref="ICinematicPause"/> of the world, in tick order.
    /// </summary>
    public static void End(World world)
    {
        foreach (var s in world.Capabilities<ICinematicPause>()) s.EndCinematic();
    }
}
