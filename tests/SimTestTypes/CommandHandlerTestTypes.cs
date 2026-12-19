using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Command handlers for the command handlers' tests (CommandHandlerTests), apart from Sadk.Tests as the other test types.

/// <summary>
/// A first mod's handler of core.game's placement: no building on an even column.
/// </summary>
[SlotImplementation("core.game.placebuilding")]
public sealed class NoEvenColumns(ICommandHandler below) : CommandHandler<PlaceBuilding>(below)
{
    public override CommandResult Validate(PlaceBuilding c, CommandContext ctx) =>
        c.X % 2 == 0 ? CommandResult.Refused("an even column") : base.Validate(c, ctx);
}

/// <summary>
/// A second mod's handler over the first's: no building on a column divisible by three either.
/// </summary>
[SlotImplementation("core.game.placebuilding")]
public sealed class NoThirdColumns(ICommandHandler below) : CommandHandler<PlaceBuilding>(below)
{
    public override CommandResult Validate(PlaceBuilding c, CommandContext ctx) =>
        c.X % 3 == 0 ? CommandResult.Refused("a third column") : base.Validate(c, ctx);
}

/// <summary>
/// A handler of a command no mod declares.
/// </summary>
[SlotImplementation("test.nosuchcommand")]
public sealed class HandlesNothing(ICommandHandler below) : CommandHandler<PlaceBuilding>(below);
