using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// <c>0x20002 GE_Building_Create</c> (<c>Event3Integer</c>: type id, x, y; <c>HandlePlaceBuilding</c> S 00781980): a
/// construction site of the building type whose original id is <c>Type</c>, anchored at the cell (<c>X</c>, <c>Y</c>), for the
/// sender. The original sends no reply and fails silently (game-commands.md §3.4, village-buildings.md §3.1).
/// </summary>
[GameCommand("core.game.placebuilding", Original = 0x20002)]
public sealed record PlaceBuilding(int Type, int X, int Y) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => ctx.World.System<VillageSystem>().ValidatePlace(this, ctx);

    public void Execute(CommandContext ctx) => ctx.World.System<VillageSystem>().ExecutePlace(this, ctx);
}
