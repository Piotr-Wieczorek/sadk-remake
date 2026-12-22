using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// <c>0x20024 GE_Sacrifice_Order</c> (<c>EventInt64_1Integer</c>: building, sacrifice id; sender <c>SacrificeButton::OnClicked</c>
/// S 0062f390): <c>CheckCanOrder(id) == 0</c> → <c>Order(id, free = false)</c> (<see cref="SacrificeSystem.Order"/>). A sacrifice id the
/// registry lacks is refused (the original would read a missing record).
/// </summary>
/// <remarks>
/// <para>
/// The five sacrifice commands (game-commands.md §3.4, executors S 00782510, S 00782660, S 007825b0, S 00782700, S 007827a0).
/// Each looks the building up by its unique id and needs its type's working mode 9 and, in the remake, a building of the sender's
/// ([original-bug] S 00782510, S 00782660, S 007825b0, S 00782700, S 007827a0: the executors check no owner, the component's owner
/// is used, not the sender, so a peer could order, start or abort with another player's building); the executors fail silently. Here a command the original would ignore is refused with the
/// reason, so the sender learns it; the check codes are the original's (quests-sacrifices-stats.md §3.2.3, §3.2.4, §3.2.8), asked through the rules
/// <c>sacrifice.order</c>, <c>sacrifice.start</c> and <c>sacrifice.abort</c>; a code of a mod's layer is refused as
/// <c>sacrifice-refused</c> with the text key the layer names for it (<see cref="CommandResult.Text"/>,
/// <see cref="SacrificeSystem.RefusalText"/>), the one the interface shows for the same code.
/// </para>
/// </remarks>
[GameCommand("core.game.ordersacrifice", Original = 0x20024)]
public sealed record OrderSacrifice(long Building, int Sacrifice) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (SacrificeCommandChecks.Building(ctx, Building, out var b, out var sacrifices) is { Accepted: false } refused) return refused;
        if (sacrifices.Definition(Sacrifice) is null) return CommandResult.Refused("unknown-sacrifice");
        int code = sacrifices.CheckCanOrder(b, Sacrifice);
        return code switch
        {
            0 => CommandResult.Ok,
            1 => CommandResult.Refused("sacrifice-not-ready"),
            5 => CommandResult.Refused("research-running-here"),
            4 => CommandResult.Refused("needs-research"),
            7 => CommandResult.Refused("regenerating"),
            3 => CommandResult.Refused("dependency"),
            2 => CommandResult.Refused("no-enemy"),
            6 => CommandResult.Refused("sacrifice-locked"),
            -1 => CommandResult.Refused("no-such-player"),
            _ => CommandResult.Refused("sacrifice-refused", sacrifices.RefusalText(SacrificeCheck.Order, code)),
        };
    }

    public void Execute(CommandContext ctx)
    {
        var sacrifices = ctx.World.System<SacrificeSystem>();
        sacrifices.Order(ctx.World.System<VillageSystem>().ById(new EntityId(Building))!, Sacrifice);
    }
}

/// <summary>
/// <c>0x20025 GE_Sacrifice_AbortSacrifice</c> (<c>EventInt64</c>: building; action 23): <c>CanAbortOrCancel</c> S 00561050 → a
/// running sacrifice aborted, else the order cancelled (<see cref="SacrificeSystem.AbortOrCancel"/>).
/// </summary>
[GameCommand("core.game.abortsacrifice", Original = 0x20025)]
public sealed record AbortSacrifice(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (SacrificeCommandChecks.Building(ctx, Building, out var b, out var sacrifices) is { Accepted: false } refused) return refused;
        int code = sacrifices.AbortOrCancelBlockReason(b);
        return code switch
        {
            0 => CommandResult.Ok,
            1 => CommandResult.Refused("nothing-ordered"),
            2 => CommandResult.Refused("sacrifice-spent"),
            3 => CommandResult.Refused("not-abortable"),
            _ => CommandResult.Refused("sacrifice-refused", sacrifices.RefusalText(SacrificeCheck.Abort, code)),
        };
    }

    public void Execute(CommandContext ctx) =>
        ctx.World.System<SacrificeSystem>().AbortOrCancel(ctx.World.System<VillageSystem>().ById(new EntityId(Building))!);
}

/// <summary>
/// <c>0x20026 GE_Sacrifice_StartOrdered</c> (<c>EventInt64_1Integer</c>: building, target player; action 22 with the owner's
/// own index, or the target chooser <c>SacrificeTargetPanel::OnChildClicked</c> S 00626c20): <c>CheckCanStart() == 0</c> → the
/// target stored, then <see cref="SacrificeSystem.StartOrdered"/>. [deviation: crash]: the original does not validate the target;
/// for a definition aimed at enemies an index that is not a player reads its player table out of bounds, so it is refused
/// here (§3.2.4). For one
/// aimed at the owner the target is overwritten with the owner's index, whatever was sent.
/// </summary>
[GameCommand("core.game.startsacrifice", Original = 0x20026)]
public sealed record StartOrderedSacrifice(long Building, int Target) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (SacrificeCommandChecks.Building(ctx, Building, out var b, out var sacrifices) is { Accepted: false } refused) return refused;
        int code = sacrifices.CheckCanStart(b);
        var result = code switch
        {
            0 => CommandResult.Ok,
            1 => CommandResult.Refused("nothing-ordered"),
            2 => CommandResult.Refused("sacrifice-running"),
            4 => CommandResult.Refused("sacrifice-spent"),
            3 => CommandResult.Refused("goods-missing"),
            6 => CommandResult.Refused("regenerating"),
            5 => CommandResult.Refused("already-running"),
            7 => CommandResult.Refused("no-enemy"),
            8 => CommandResult.Refused("sacrifice-locked"),
            -1 => CommandResult.Refused("no-such-player"),
            _ => CommandResult.Refused("sacrifice-refused", sacrifices.RefusalText(SacrificeCheck.Start, code)),
        };
        if (!result.Accepted) return result;
        if (sacrifices.Definition(b.Sacrifice.SacrificeDefId) is { Definition: Sadk.Engine.Content.SacrificeDef { Target: Sadk.Engine.Content.SacrificeTarget.Enemies } } entry)
        {
            if (!PlayerTable.IsSlot(Target)) return CommandResult.Refused("no-such-target");
            // sacrifice.targets, asked only while a mod layers it: a target the rule refuses
            if (sacrifices.TargetRule is not null && !sacrifices.MayTarget(b.Owner, entry, Target)) return CommandResult.Refused("target-refused");
        }
        return CommandResult.Ok;
    }

    public void Execute(CommandContext ctx)
    {
        var sacrifices = ctx.World.System<SacrificeSystem>();
        var b = ctx.World.System<VillageSystem>().ById(new EntityId(Building))!;
        sacrifices.SetTarget(b, Target);
        sacrifices.StartOrdered(b);
    }
}

/// <summary>
/// <c>0x20027 GE_Sacrifice_StartResearch</c> (<c>EventInt64_1Integer</c>: building, sacrifice id; <c>SacrificeButton::OnClicked</c>
/// when ordering is not possible but research is): unless the owner's research already runs at this building,
/// <see cref="SacrificeSystem.StartResearch"/>. The original validates the id no further (not that it needs research, nor that
/// it is not researched); one the registry lacks is refused (the original would read a missing record).
/// </summary>
[GameCommand("core.game.startsacrificeresearch", Original = 0x20027)]
public sealed record StartSacrificeResearch(long Building, int Sacrifice) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (SacrificeCommandChecks.Building(ctx, Building, out var b, out var sacrifices) is { Accepted: false } refused) return refused;
        if (sacrifices.Definition(Sacrifice) is null) return CommandResult.Refused("unknown-sacrifice");
        return sacrifices.PlayerData(b.Owner).Research.IsAtBuilding(b.Id) ? CommandResult.Refused("research-running-here") : CommandResult.Ok;
    }

    public void Execute(CommandContext ctx) =>
        ctx.World.System<SacrificeSystem>().StartResearch(ctx.World.System<VillageSystem>().ById(new EntityId(Building))!, Sacrifice);
}

/// <summary>
/// <c>0x20028 GE_Sacrifice_AbortResearch</c> (<c>EventInt64</c>: building; action 21): when the owner's research runs it is
/// cancelled (<see cref="SacrificeSystem.CancelResearch"/>), whichever sacrifice building the command names.
/// </summary>
[GameCommand("core.game.abortsacrificeresearch", Original = 0x20028)]
public sealed record AbortSacrificeResearch(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (SacrificeCommandChecks.Building(ctx, Building, out var b, out var sacrifices) is { Accepted: false } refused) return refused;
        return sacrifices.PlayerData(b.Owner).Research.Running ? CommandResult.Ok : CommandResult.Refused("no-research");
    }

    public void Execute(CommandContext ctx)
    {
        var b = ctx.World.System<VillageSystem>().ById(new EntityId(Building))!;
        ctx.World.System<SacrificeSystem>().CancelResearch(b.Owner);
    }
}

static class SacrificeCommandChecks
{
    /// <summary>
    /// The common lookup: the building exists and is the sender's (<see cref="VillageCommandChecks.Owned(CommandContext, long)"/>),
    /// its type has working mode 9, its owner is a player slot, and the world has the sacrifice system.
    /// </summary>
    public static CommandResult Building(CommandContext ctx, long id, out Building building, out SacrificeSystem sacrifices)
    {
        building = null!;
        sacrifices = null!;
        if (!ctx.World.TryGetSystem<SacrificeSystem>(out sacrifices)) return CommandResult.Refused("no-sacrifices");
        if (!ctx.World.TryGetSystem<VillageSystem>(out _)) return CommandResult.Refused("no-such-building");
        if (VillageCommandChecks.Owned(ctx, id, out var b) is { Accepted: false } notOwned) return notOwned;
        if (!sacrifices.IsSacrificeBuilding(b)) return CommandResult.Refused("not-a-sacrifice-building");
        if (!PlayerTable.IsSlot(b.Owner)) return CommandResult.Refused("no-such-player");
        building = b;
        return CommandResult.Ok;
    }
}
