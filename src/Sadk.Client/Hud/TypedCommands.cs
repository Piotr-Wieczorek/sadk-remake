using Core.Game.Debug;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// What a typed command runs with (<see cref="TypedCommands"/>): the line as typed, the local player's submit (the command goes
/// to the session as the player's own) and the match's services.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record TypedCommandContext(string Line, Action<IGameCommand> Submit, ServiceContainer Services);

/// <summary>
/// The typed commands of the chat (<c>nMenu::Game::OnKeyDown</c> S 005ec340, camera-input-cutscenes.md §3.12, ingame-ui.md §8): a
/// registry by the line that runs them. When Enter sends the chat line in the offline role (<c>NComm_Manager_IsRole0</c>
/// S 004083d0; <see cref="ChatPanel"/> checks it), the whole line is the entry's name (<c>std::operator==</c> S 004156e0: exact,
/// case-sensitive, no trimming, no arguments); the line is then sent as chat like any other (no confirmation, no message: the
/// command shows only as the typed line). The base game's are the original's five cheats, each where the remake keeps its
/// state:
/// <list type="table">
/// <item><term><c>WhatTheHell</c></term><description>the game speed 20: the original writes the profile's speed scale
/// (<c>UserProfile +0x24</c> = 20.0, the field the speed command 0x20023 writes, <c>HandleSetGameSpeed</c> S 00782a20); the
/// remake keeps the speed in the world's session, so it sends that command, <see cref="SetGameSpeed"/>(20). [known] Unlike the
/// original's write, the command also packs 20 logic ticks per net tick (the manager's <c>speedUp</c>, S 0040e560); offline
/// commands run between ticks, so nothing a player sees differs. The speed button then cycles on from 3
/// (<c>floor(20) % 3 + 1</c>, S 00782950), and neither of <c>btSpeed</c>'s pictures shows.</description></item>
/// <item><term><c>WhatCanEyeSee</c></term><description>the whole map explored (<c>MapModifier::ExploreArea</c> S 00674800): the
/// command <see cref="CheatExplore"/>.</description></item>
/// <item><term><c>DontWantToLose</c></term><description>the current map recorded as completed in the user profile and the end
/// dialog opened (<see cref="IMatchOutcome.CompleteLocally"/>): local, no simulation state.</description></item>
/// <item><term><c>ThatsANiceView</c></term><description>the camera's free flight on and off (<c>ResetView(2)</c> /
/// <c>ResetView(0)</c> S 007867c0): local (<see cref="IMatchCamera.ToggleFreeFlight"/>).</description></item>
/// <item><term><c>ItsLikeAJackpot</c></term><description>10 of each good of the tribe into the first finished depot
/// (<c>Cheat_FillStoreWithGoods</c> S 005eba50): the command <see cref="CheatJackpot"/>.</description></item>
/// </list>
/// The original writes the simulation's state from the interface; the remake sends a command instead, so the command log and a
/// replay hold the cheat and a match stays deterministic. A mod adds a line or replaces one:
/// <code><![CDATA[
/// ctx.Register(TypedCommands.Registry, "ShowMeTheMoney", c => c.Submit(new MyGrant()));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class TypedCommands
{
    /// <summary>
    /// The typed commands by their line, in the order the original tests its strings (100..500); a mod's at 1000 when it gives
    /// no order.
    /// </summary>
    public static readonly RegistryKey<Action<TypedCommandContext>> Registry = new("core.game.typedCommands") { DefaultOrder = 1000 };

    /// <summary>The original's five lines.</summary>
    public const string WhatTheHell = "WhatTheHell", WhatCanEyeSee = "WhatCanEyeSee", DontWantToLose = "DontWantToLose",
        ThatsANiceView = "ThatsANiceView", ItsLikeAJackpot = "ItsLikeAJackpot";

    /// <summary>
    /// The game speed <c>WhatTheHell</c> sets (the float 20.0, <c>0x41a00000</c>, S 005ec340).
    /// </summary>
    public const int WhatTheHellSpeed = 20;

    /// <summary>
    /// Registers the base game's lines (core.game's client entry), in the order S 005ec340 tests them.
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, WhatTheHell, c => c.Submit(new SetGameSpeed(WhatTheHellSpeed)), 100);
        to.Register(Registry, WhatCanEyeSee, c => c.Submit(new CheatExplore()), 200);
        to.Register(Registry, DontWantToLose, c => c.Services.Get<IMatchOutcome>()?.CompleteLocally(), 300);
        to.Register(Registry, ThatsANiceView, c => c.Services.Get<IMatchCamera>()?.ToggleFreeFlight(), 400);
        to.Register(Registry, ItsLikeAJackpot, c => c.Submit(new CheatJackpot()), 500);
    }

    /// <summary>
    /// Runs the command a sent line names, if any: true when one ran.
    /// </summary>
    public static bool Run(Registry<Action<TypedCommandContext>> registry, TypedCommandContext c)
    {
        if (!registry.TryGet(c.Line, out var run)) return false;
        run(c);
        return true;
    }

    /// <summary>
    /// The lines registered, in order.
    /// </summary>
    public static IReadOnlyList<string> Lines(Registry<Action<TypedCommandContext>> registry) => registry.Entries.Select(e => e.Name).ToList();
}
