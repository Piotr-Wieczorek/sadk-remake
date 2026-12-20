using Core.Game.Map;
using Core.Game.MapScript;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>nGame::System::HandlePlaceBuilding</c> S 00781980 (read 2026-10-16): the sender's player entry, then
    /// <c>CanPlaceBuildingTypeAt(type, cell, player)</c> (no <c>ignoreCentre</c>, no second player, no border allowance); a
    /// failure is silent. Whether the sender may place the type at all is asked of <c>village.placeBuilding</c>
    /// (<see cref="PlaceRule"/>) first: core.game's allows only what the build menu offers the sender (the type's lock for the
    /// player, the tribe, the construction time and the size, village-buildings.md §3.1; the original checks none of them, so a
    /// castle type placed by command completes at once: [original-bug] S 00781980, fixed). Where the original would read
    /// outside its tables (a sender that is no slot, a type id the registry lacks) the command is refused
    /// ([deviation: crash] S 00781980).
    /// [decision: closed — the place command's Validate; a mod wraps the command by its handler (CommandHandler) and asks CanPlaceAt]
    /// </summary>
    internal CommandResult ValidatePlace(PlaceBuilding command, CommandContext ctx)
    {
        if (!PlayerTable.IsSlot(ctx.Sender)) return CommandResult.Refused("no-such-player");
        if (World.Registry is not { } registry || !registry.TryGetById(BaseKinds.Building, command.Type, out var type))
            return CommandResult.Refused("unknown-type");
        if (!World.TryGetSystem<MapSystem>(out var map)) return CommandResult.Refused("no-map");
        var building = (BuildingDef)type.Definition;
        var locks = World.TryGetSystem<MapScriptSystem>(out var script) ? script.Locks : null;
        var query = new PlaceBuildingQuery(ctx.Sender, type, building, World.System<PlayerTable>()[ctx.Sender].Tribe?.Definition as TribeDef,
            locks?.IsLocked(ctx.Sender, PlayerLocks.Buildings, type.Id) == true);
        if (!PlaceRule.Allows(query)) return CommandResult.Refused("not-allowed");
        var cell = new MapPos(command.X, command.Y);
        if (!map.Query.CanPlaceBuildingTypeAt(building, cell, ctx.Sender)) return CommandResult.Refused("cannot-place");
        return CommandResult.Ok;
    }

    IPlaceBuildingRule? placeRule;

    /// <summary>
    /// The match's <c>village.placeBuilding</c> (<see cref="IPlaceBuildingRule"/>).
    /// </summary>
    public IPlaceBuildingRule PlaceRule => placeRule ??= World.Rules.TryGet<IPlaceBuildingRule>(out var r) ? r : new CoreGamePlaceBuilding();

    ILevelPlotRule? levelPlotRule;

    /// <summary>
    /// The match's <c>village.levelPlot</c> (<see cref="ILevelPlotRule"/>).
    /// </summary>
    public ILevelPlotRule LevelPlotRule => levelPlotRule ??= World.Rules.TryGet<ILevelPlotRule>(out var r) ? r : new CoreGameLevelPlot();

    internal void ExecutePlace(PlaceBuilding command, CommandContext ctx)
    {
        World.Registry!.TryGetById(BaseKinds.Building, command.Type, out var type);
        PlaceBuilding(World.System<PlayerTable>()[ctx.Sender], type, new MapPos(command.X, command.Y));
    }
}
