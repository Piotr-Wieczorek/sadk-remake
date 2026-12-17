using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>0x2000D GE_Military_StartAttack</c> (<c>EventInt64_1Integer</c>: the target building, the fraction as f32 bits;
/// <c>HandleStartAttack</c> S 00782cb0): when the target exists and is no fight's target, <see cref="AttackDispatch.StartAttack"/>.
/// [known] <c>nGame::System::SendStartAttack</c> S 00781a00 sends it for the game selection's building (kind Building, a valid
/// id); <c>AttackSlider::ExecuteAttack</c> S 00624700 passes <c>max(MinAttackerFraction, slider+0x23c)</c> as raw f32 bits;
/// S 00782cb0 reads +0x18 as a float.
/// </summary>
/// <remarks>
/// <para>
/// The military's commands (game-commands.md §3.4, military.md §5). An attack names another player's building, so it checks no
/// owner, as the original's executor: an attack on an own or allied building is started ([original-bug], a fix candidate; whether
/// the remake refuses non-enemies is an open decision, spec Q5). A retreat runs only for a fight the sender leads. Where the original would index outside its tables the command is refused ([deviation: crash], each
/// command cites its executor).
/// </para>
/// </remarks>
[GameCommand("core.game.attack", Original = 0x2000D)]
public sealed record StartAttack(long Building, float Fraction) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        if (!PlayerTable.IsSlot(ctx.Sender)) return CommandResult.Refused("no-such-player");
        if (ctx.World.System<VillageSystem>().ById(new EntityId(Building)) is not { } b) return CommandResult.Refused("no-such-building");
        return b.Fight.IsValid ? CommandResult.Refused("already-attacked") : CommandResult.Ok;
    }

    public void Execute(CommandContext ctx)
    {
        if (ctx.World.System<VillageSystem>().ById(new EntityId(Building)) is { Fight.IsValid: false } b)
            ctx.World.System<MilitarySystem>().AttackDispatch.StartAttack(ctx.Sender, b, Fraction);
    }
}

/// <summary>
/// <c>0x2000E GE_Military_CancelAttack</c> (<c>EventInt64</c>; <c>HandleCancelAttack</c> S 00782bf0): honoured when the target has a
/// fight led by the sender (fight+0x18) in phase Fighting (<c>Military_IsField8A0Zero</c> S 00570d10;
/// <see cref="FightController.RequestCancel"/>). [known] S 00782bf0.
/// </summary>
[GameCommand("core.game.retreat", Original = 0x2000E)]
public sealed record Retreat(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.System<VillageSystem>().ById(new EntityId(Building)) is null ? CommandResult.Refused("no-such-building") : CommandResult.Ok;

    public void Execute(CommandContext ctx)
    {
        var military = ctx.World.System<MilitarySystem>();
        if (ctx.World.System<VillageSystem>().ById(new EntityId(Building)) is { } b && military.FightController.FightOf(b) is { } f
            && f.AttackerPlayer == ctx.Sender && military.FightController.PhaseOf(f) == FightPhase.Fighting)
            military.FightController.RequestCancel(f);
    }
}

/// <summary>
/// <c>0x20012 GE_Military_ToggleSoldierKind</c> (<c>EventInt64</c>; S 00781690): when <see cref="Garrisons.CanToggleSoldierKind"/>
/// holds, the kind flips (<see cref="Garrisons.ToggleSoldierKind"/>). Only the owner's
/// (<see cref="VillageCommandChecks.Owned(CommandContext, long)"/>; [original-bug] S 00781690: the original checks no owner).
/// </summary>
[GameCommand("core.game.togglesoldierkind", Original = 0x20012)]
public sealed record ToggleSoldierKind(long Building) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => VillageCommandChecks.Owned(ctx, Building);

    public void Execute(CommandContext ctx)
    {
        var military = ctx.World.System<MilitarySystem>();
        if (ctx.World.System<VillageSystem>().ById(new EntityId(Building)) is { } b && military.Garrisons.CanToggleSoldierKind(b)) military.Garrisons.ToggleSoldierKind(b);
    }
}
