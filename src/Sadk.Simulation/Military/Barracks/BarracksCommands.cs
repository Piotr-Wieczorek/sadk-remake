using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

/// <summary>
/// <c>0x20018 GE_Casern_ToggleTraining</c> (<c>EventInt64_1Integer</c>: building unique, slot 0 sword / 1 bow; the barracks
/// panel's actions 15..18; <c>HandleCommand_20018</c> S 007823f0): the slot's switch of the building's soldier training
/// toggled and the requests resynchronised (<see cref="VillageSystem.ToggleTrainingSlot"/>). Like the original: no owner
/// check, and any building (every building has the component). [deviation: crash] S 00566db0: the original indexes the slot
/// unchecked; another index is refused (game-commands.md §3.4).
/// </summary>
[GameCommand("core.game.togglecaserntraining", Original = 0x20018)]
public sealed record ToggleCasernTraining(long Building, int Slot) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var exists = VillageCommandChecks.Exists(ctx, Building);
        if (!exists.Accepted) return exists;
        return Slot is 0 or 1 ? CommandResult.Ok : CommandResult.Refused("no-such-slot");
    }

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b) village.ToggleTrainingSlot(b, Slot);
    }
}

/// <summary>
/// <c>0x20019 GE_Casern_ToggleUpgrading</c> (<c>EventInt64</c>: building unique; actions 19/20; <c>HandleCommand_20019</c>
/// S 00782480): the promotion's switch toggled and the requests resynchronised (<see cref="VillageSystem.ToggleTrainingUpgrade"/>).
/// No owner check.
/// </summary>
[GameCommand("core.game.togglecasernupgrade", Original = 0x20019)]
public sealed record ToggleCasernUpgrade(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => VillageCommandChecks.Exists(ctx, Building);

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b) village.ToggleTrainingUpgrade(b);
    }
}
