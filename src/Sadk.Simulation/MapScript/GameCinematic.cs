using Core.Game.AI;
using Core.Game.Chests;
using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The game's cinematic pair (camera-input-cutscenes.md §3.8): what a campaign map's cinematic stops in the simulation while
/// its screen is open. The original runs it from the cinematic screen (<c>nMenu::Cinematic::OnShow</c> S 005fbd30,
/// <c>OnHide</c> S 005faee0); the remake from <c>menu.startCinematic</c> and the command <see cref="CinematicFinished"/>, at the
/// same moments of the match.
/// </summary>
public static class GameCinematic
{
    /// <summary>
    /// <c>nGame::System::BeginCinematic</c> S 00782b60: the computer players' enabled byte is kept (<c>nGame::System +0x634</c>)
    /// and cleared, the chests' enabled byte cleared (<c>LogicChestSystem +0x24</c>), <c>cinematicActive</c> set and the
    /// sacrifices paused (<see cref="SacrificeSystem.BeginCinematic"/>, <c>PauseForCinematic</c> S 0065f550). The screen's flag
    /// <c>nGame::System +0x635</c>, which stops the autosave, is the presentation's (<c>CinematicOpen</c>).
    /// </summary>
    public static void Begin(World world)
    {
        if (world.TryGetSystem<ComputerPlayerSystem>(out var ai))
        {
            ai.EnabledBeforeCinematic = ai.Enabled;
            ai.Enabled = false;
        }
        if (world.TryGetSystem<ChestSystem>(out var chests)) chests.Enabled = false;
        if (world.TryGetSystem<SacrificeSystem>(out var sacrifices)) sacrifices.BeginCinematic();
    }

    /// <summary>
    /// <c>nGame::System::EndCinematic</c> S 00782bb0: the computer players' kept byte restored, the chests enabled again
    /// (<c>LogicChestSystem::Enable</c> S 0052d090), <c>cinematicActive</c> cleared and the sacrifices resumed
    /// (<see cref="SacrificeSystem.EndCinematic"/>, <c>ResumeAfterCinematic</c> S 0065f610).
    /// </summary>
    public static void End(World world)
    {
        if (world.TryGetSystem<ComputerPlayerSystem>(out var ai)) ai.Enabled = ai.EnabledBeforeCinematic;
        if (world.TryGetSystem<ChestSystem>(out var chests)) chests.Enabled = true;
        if (world.TryGetSystem<SacrificeSystem>(out var sacrifices)) sacrifices.EndCinematic();
    }
}
