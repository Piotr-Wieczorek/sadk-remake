using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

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

/// <summary>
/// <c>0x20003 GE_Building_Destroy</c> (<c>HandleDestroyBuilding</c> S 00781150; building unique, 64 bits): demolish
/// (<see cref="VillageSystem.DestroyBuilding"/>). The destroy block reasons are the sender's interface's (village-buildings.md §3.5). A building
/// that does not exist, or another player's, is refused (<see cref="VillageCommandChecks.Owned(CommandContext, long)"/>;
/// [original-bug] S 00781150: the original checks no owner).
/// </summary>
[GameCommand("core.game.destroybuilding", Original = 0x20003)]
public sealed record DestroyBuilding(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => VillageCommandChecks.Owned(ctx, Building);

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b) village.DestroyBuilding(b);
    }
}

/// <summary>
/// <c>0x2000A</c> (<c>HandleToggleProduction</c> S 00780f80; building unique): production on or off
/// (<see cref="VillageSystem.SetProductionEnabled"/>) against <c>Production::IsEnabled</c> (<see cref="Building.ProductionEnabled"/>):
/// on a barracks with a training part on it therefore always switches off (clears the requests and moves the input stock out).
/// Only the owner's ([original-bug] S 00780f80: the original checks no owner).
/// </summary>
[GameCommand("core.game.toggleproduction", Original = 0x2000A)]
public sealed record ToggleProduction(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => VillageCommandChecks.Owned(ctx, Building);

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b) village.SetProductionEnabled(b, !b.ProductionEnabled);
    }
}

/// <summary>
/// <c>0x2001E</c> (<c>HandleToggleGoodFlag</c> S 007817f0; building unique, good id): a store's collection of a good toggled
/// (<see cref="VillageSystem.ToggleGoodFlag"/>). Only the owner's ([original-bug] S 007817f0: the original checks no owner); a good
/// the registry lacks is refused.
/// </summary>
[GameCommand("core.game.togglegoodflag", Original = 0x2001E)]
public sealed record ToggleGoodFlag(long Building, int Good) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var owned = VillageCommandChecks.Owned(ctx, Building);
        if (!owned.Accepted) return owned;
        return ctx.World.Registry is { } r && r.TryGetById(BaseKinds.Good, Good, out _) ? CommandResult.Ok : CommandResult.Refused("unknown-good");
    }

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b && ctx.World.Registry!.TryGetById(BaseKinds.Good, Good, out var good))
            village.ToggleGoodFlag(b, good);
    }
}

/// <summary>
/// <c>0x20029 GE_Construction_Pause</c> (<c>HandleAbortConstruction</c> S 00782fc0; building unique): pause the effective
/// construction (<see cref="VillageSystem.PauseConstruction"/>). Only the owner's ([original-bug] S 00782fc0: the original checks no
/// owner).
/// </summary>
[GameCommand("core.game.pauseconstruction", Original = 0x20029)]
public sealed record PauseConstruction(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => VillageCommandChecks.Owned(ctx, Building);

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b) village.PauseConstruction(b);
    }
}

/// <summary>
/// <c>0x2002A GE_Construction_Continue</c> (<c>HandleCommand_2002A</c> S 00782840; building unique): continue a paused effective
/// construction (<see cref="VillageSystem.ContinueConstruction"/>). Only the owner's ([original-bug] S 00782840: the original checks
/// no owner).
/// </summary>
[GameCommand("core.game.continueconstruction", Original = 0x2002A)]
public sealed record ContinueConstruction(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => VillageCommandChecks.Owned(ctx, Building);

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b) village.ContinueConstruction(b);
    }
}

/// <summary>
/// The checks the village's commands share, for a mod's commands about a building too.
/// </summary>
[ModApi]
public static class VillageCommandChecks
{
    /// <summary>
    /// The handlers look the building up by unique id and ignore the command when it does not exist (village-buildings.md
    /// §5.1); here such a command is refused, so the sender learns it.
    /// </summary>
    public static CommandResult Exists(CommandContext ctx, long building) =>
        ctx.World.System<VillageSystem>().ById(new EntityId(building)) is null ? CommandResult.Refused("no-such-building") : CommandResult.Ok;

    /// <summary>
    /// The building exists and is the sender's (<see cref="CommandContext.Sender"/> names a slot of the player table and owns it),
    /// else the command is refused (<c>no-such-building</c>, <c>not-your-building</c>): the check of a command on the sender's own
    /// building. A command that names another player's building on purpose (an attack) checks <see cref="Exists"/> only.
    /// [original-bug] S 00781150: the original's executors (that one and the others each command cites) look the building up by
    /// its unique id and check no owner, so a peer could demolish, pause or switch another player's buildings.
    /// </summary>
    public static CommandResult Owned(CommandContext ctx, long building) => Owned(ctx, building, out _);

    /// <inheritdoc cref="Owned(CommandContext, long)"/>
    public static CommandResult Owned(CommandContext ctx, long building, out Building found)
    {
        found = ctx.World.System<VillageSystem>().ById(new EntityId(building))!;
        if (found is null) return CommandResult.Refused("no-such-building");
        return PlayerTable.IsSlot(ctx.Sender) && found.Owner == ctx.Sender ? CommandResult.Ok : CommandResult.Refused("not-your-building");
    }
}

/// <summary>
/// <c>0x2000F GE_Military_Upgrade</c> (<c>EventInt64</c>: building unique; sender <c>SendStartUpgrade</c> S 00781470, action
/// 5; <c>HandleStartUpgrade</c> S 00781540): start the building's upgrade (<see cref="VillageUpgrades.Start"/>) when
/// <c>Upgrade::GetBlockReason</c> is 0. Only the owner's ([original-bug] S 00781540: the original checks no owner). The original ignores a blocked command silently; here it is refused
/// with the reason (<c>blocked-&lt;n&gt;</c>), so the sender learns it.
/// </summary>
[GameCommand("core.game.startupgrade", Original = 0x2000F)]
public sealed record StartUpgrade(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var owned = VillageCommandChecks.Owned(ctx, Building, out var b);
        if (!owned.Accepted) return owned;
        int reason = ctx.World.System<VillageSystem>().Upgrades.BlockReason(b);
        return reason == 0 ? CommandResult.Ok : CommandResult.Refused($"blocked-{reason}");
    }

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { } b && village.Upgrades.BlockReason(b) == 0) village.Upgrades.Start(b);
    }
}

/// <summary>
/// <c>0x20010 GE_Military_CancelUpgrade</c> (<c>EventInt64</c>: building unique; sender action 30; <c>HandleCancelUpgrade</c>
/// S 007815d0): cancel the building's running upgrade (<see cref="VillageUpgrades.Cancel"/>). Only the owner's ([original-bug]
/// S 007815d0: the original checks no owner). A building
/// without a running upgrade ignores it in the original; here it is refused (<c>not-upgrading</c>).
/// </summary>
[GameCommand("core.game.cancelupgrade", Original = 0x20010)]
public sealed record CancelUpgrade(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var owned = VillageCommandChecks.Owned(ctx, Building, out var b);
        if (!owned.Accepted) return owned;
        return b.Upgrade.Active ? CommandResult.Ok : CommandResult.Refused("not-upgrading");
    }

    public void Execute(CommandContext ctx)
    {
        var village = ctx.World.System<VillageSystem>();
        if (village.ById(new EntityId(Building)) is { Upgrade.Active: true } b) village.Upgrades.Cancel(b);
    }
}
