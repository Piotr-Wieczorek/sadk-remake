using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class VillageSystem
{
    // Placeholders until the placement is built: every placement is refused.
    internal CommandResult ValidatePlace(PlaceBuilding command, CommandContext ctx) => CommandResult.Refused("not-built");

    internal void ExecutePlace(PlaceBuilding command, CommandContext ctx) { }
}
