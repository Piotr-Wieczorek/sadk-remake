using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>nGame::System::HandlePlaceBuilding</c> S 00781980 (read 2026-10-16): the sender's player entry, then
    /// <c>CanPlaceBuildingTypeAt(type, cell, player)</c> (no <c>ignoreCentre</c>, no second player, no border allowance); a
    /// failure is silent. Like the original it checks neither the type's lock for the player, nor the tribe, nor the
    /// construction time (the build menu filters those, village-buildings.md §3.1), so a castle type placed by command
    /// completes at once. Where the original would read outside its tables (a sender that is no slot, a type id the registry
    /// lacks) the command is refused ([deviation: crash] S 00781980). [original-bug] S 00781980: no lock, tribe or construction
    /// time check at execution; the maintainer decided that the Refined mod validates all three, which it does not do yet.
    /// </summary>
    internal CommandResult ValidatePlace(PlaceBuilding command, CommandContext ctx)
    {
        if (!PlayerTable.IsSlot(ctx.Sender)) return CommandResult.Refused("no-such-player");
        if (World.Registry is not { } registry || !registry.TryGetById(BaseKinds.Building, command.Type, out var type))
            return CommandResult.Refused("unknown-type");
        if (!World.TryGetSystem<MapSystem>(out var map)) return CommandResult.Refused("no-map");
        var cell = new MapPos(command.X, command.Y);
        if (!map.Query.CanPlaceBuildingTypeAt((BuildingDef)type.Definition, cell, ctx.Sender)) return CommandResult.Refused("cannot-place");
        return CommandResult.Ok;
    }

    internal void ExecutePlace(PlaceBuilding command, CommandContext ctx)
    {
        World.Registry!.TryGetById(BaseKinds.Building, command.Type, out var type);
        PlaceBuilding(World.System<PlayerTable>()[ctx.Sender], type, new MapPos(command.X, command.Y));
    }
}
