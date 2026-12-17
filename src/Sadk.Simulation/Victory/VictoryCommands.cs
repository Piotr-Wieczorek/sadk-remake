using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Victory;

/// <summary>
/// <c>0x2002B GE_PlayerLeftGame</c> (<c>Event1Integer</c>: the player index that left, not the sender;
/// <c>HandleCommand_2002B</c> S 00782910; players-victory.md §3.8, game-commands.md §3.4): that player's castle (the victory
/// conditions' search, <see cref="VictorySystem.FindHeadquarters"/>) is removed with spilling
/// (<see cref="VillageSystem.RemoveBuilding"/>); no castle, nothing. The victory tick at the end of the same logic tick
/// eliminates the player through the normal rule. Nothing else of the player is touched: its other buildings, settlers and
/// stock stay.
/// <para>
/// No interface sends it: the session sends it when a player leaves (in the original the NComm manager of the host, with its
/// own slot as sender). The command checks no sender, as in the original; the host's session takes it only from its own package
/// (a client's package that carries it loses it, <c>NetSession.AdmitBlock</c>).
/// </para>
/// </summary>
[GameCommand("core.game.playerleft", Original = 0x2002B)]
public sealed record PlayerLeft(int Player) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => CommandResult.Ok;

    public void Execute(CommandContext ctx)
    {
        if (ctx.World.System<VictorySystem>().FindHeadquarters(Player) is { } castle) ctx.World.System<VillageSystem>().RemoveBuilding(castle, true);
    }
}
