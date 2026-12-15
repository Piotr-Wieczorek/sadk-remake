using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The end of a cinematic (sim-boundary.md §7; lua.md §4.3): the presentation sends it when the cinematic screen closes,
/// whether it showed the pages or skipped them, and a headless runner at once. It runs what the original's
/// <c>nMenu::Cinematic::OnHide</c> S 005faee0 runs between two ticks: <c>nGame::System::EndCinematic</c> S 00782bb0
/// (<see cref="GameCinematic.End"/>: the computer players and the chests on again, the sacrifice pause ended and the running
/// sacrifices shifted by its length), then the map
/// script's <c>quest_cinematicDone()</c> (<c>GameScript_CallQuestCinematicDone</c> S 005b2360), which lets the quest machine go
/// on. Refused while no cinematic runs. The original has no such command: offline the screen calls both directly; in a
/// network match no cinematic runs in the original (the scripts have no <c>logic</c> there).
/// </summary>
[GameCommand("core.game.cinematicfinished", Watcher = true)]
public sealed record CinematicFinished : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.TryGetSystem<SacrificeSystem>(out var s) && s.CinematicActive ? CommandResult.Ok : CommandResult.Refused("no-cinematic");

    public void Execute(CommandContext ctx)
    {
        GameCinematic.End(ctx.World);
        if (ctx.World.TryGetSystem<MapScriptSystem>(out var script)) script.CallIfDefined("quest_cinematicDone");
    }
}

/// <summary>
/// A map-script callback the UI raises (lua-runtime.md §4.3, §4.4; sim-boundary.md §7): <c>createQuestUi</c>,
/// <c>destroyQuestUi</c>, <c>quest_cinematicDone</c> (prefer <see cref="CinematicFinished"/>, which also ends the pause) and the
/// button events <c>&lt;widget&gt;_isClicked</c> / <c>_isPressed</c>, which run only while the event flag is set. Run between two
/// ticks on every machine, so the globals they change stay equal everywhere. Refused for any other name.
/// </summary>
/// <param name="Name">The global function's name.</param>
[GameCommand("core.game.scriptcallback")]
public sealed record ScriptCallback(string Name) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        MapScriptSystem.IsUiCallback(Name ?? "") ? CommandResult.Ok : CommandResult.Refused("no-script-callback");

    public void Execute(CommandContext ctx)
    {
        if (!ctx.World.TryGetSystem<MapScriptSystem>(out var script)) return;
        bool button = Name.EndsWith("_isClicked", StringComparison.Ordinal) || Name.EndsWith("_isPressed", StringComparison.Ordinal);
        if (button && !script.EventsEnabled) return;
        script.CallIfDefined(Name);
    }
}
