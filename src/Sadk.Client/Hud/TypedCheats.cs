using Core.Game.Debug;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The original's typed cheats (<c>nMenu::Game::OnKeyDown</c> S 005ec340, camera-input-cutscenes.md §3.12, ingame-ui.md §8):
/// when Enter sends the chat line in the offline role (<c>NComm_Manager_IsRole0</c> S 004083d0; <see cref="ChatPanel"/> checks
/// it), the whole line is compared with five strings (<c>std::operator==</c> S 004156e0: exact, case-sensitive, no trimming,
/// no arguments), each in its own test, in this order. The line is then sent as chat like any other (no confirmation, no
/// message: the cheat shows only as the typed line). Each effect goes where the remake keeps its state:
/// <list type="table">
/// <item><term><c>WhatTheHell</c></term><description>the game speed 20: the original writes the profile's speed scale
/// (<c>UserProfile +0x24</c> = 20.0, the field the speed command 0x20023 writes, <c>HandleSetGameSpeed</c> S 00782a20); the
/// remake keeps the speed in the world's session, so it sends that command, <see cref="SetGameSpeed"/>(20). [known] Unlike the
/// original's write, the command also packs 20 logic ticks per net tick (the manager's <c>speedUp</c>, S 0040e560); offline
/// commands run between ticks, so nothing a player sees differs. The speed button then cycles on from 3
/// (<c>floor(20) % 3 + 1</c>, S 00782950), and neither of <c>btSpeed</c>'s pictures shows.</description></item>
/// <item><term><c>WhatCanEyeSee</c></term><description>the whole map explored (<c>MapModifier::ExploreArea</c> S 00674800): the
/// command <see cref="CheatExplore"/>.</description></item>
/// <item><term><c>DontWantToLose</c></term><description>the current map recorded as completed in the user profile
/// (<c>UserMapStates::RecordCurrentMapCompleted</c> S 0057b680, <c>UserProfile_SaveMapStates</c> S 00579430), which
/// <c>Game::Update</c> S 005efea0 answers with the end dialog: local, no simulation state (<see cref="MapCompleted"/>).
/// [TODO] S 0057b680, S 00579430: the remake has no user profile with map states; only the end dialog is shown.</description></item>
/// <item><term><c>ThatsANiceView</c></term><description>the camera's free flight on and off (<c>ResetView(2)</c> / <c>ResetView(0)</c>
/// S 007867c0): local (<see cref="ToggleView"/>).</description></item>
/// <item><term><c>ItsLikeAJackpot</c></term><description>10 of each good of the tribe into the first finished depot
/// (<c>Cheat_FillStoreWithGoods</c> S 005eba50): the command <see cref="CheatJackpot"/>.</description></item>
/// </list>
/// The original writes the simulation's state from the interface; the remake sends a command instead, so the command log and a
/// replay hold the cheat and a faithful match stays deterministic.
/// </summary>
public sealed class TypedCheats
{
    /// <summary>
    /// The strings, in the order the original tests them.
    /// </summary>
    public static IReadOnlyList<string> Lines { get; } = new[] { "WhatTheHell", "WhatCanEyeSee", "DontWantToLose", "ThatsANiceView", "ItsLikeAJackpot" };

    /// <summary>
    /// The game speed <c>WhatTheHell</c> sets (the float 20.0, <c>0x41a00000</c>, S 005ec340).
    /// </summary>
    public const int WhatTheHellSpeed = 20;

    /// <summary>
    /// Sends a command of the local player (the session's submit).
    /// </summary>
    public Action<IGameCommand> Submit { get; init; } = _ => { };

    /// <summary>
    /// <c>ThatsANiceView</c>'s camera switch.
    /// </summary>
    public Action? ToggleView { get; init; }

    /// <summary>
    /// <c>DontWantToLose</c>'s map completion.
    /// </summary>
    public Action? MapCompleted { get; init; }

    /// <summary>
    /// Tests a sent line against the five strings and runs the one it equals.
    /// </summary>
    public void Test(string line)
    {
        if (line == "WhatTheHell") Submit(new SetGameSpeed(WhatTheHellSpeed));
        if (line == "WhatCanEyeSee") Submit(new CheatExplore());
        if (line == "DontWantToLose") MapCompleted?.Invoke();
        if (line == "ThatsANiceView") ToggleView?.Invoke();
        if (line == "ItsLikeAJackpot") Submit(new CheatJackpot());
    }
}
