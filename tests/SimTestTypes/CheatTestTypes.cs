using Core.Game;
using Core.Game.Debug;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's cheat of its own name (CheatTests): the sender makes peace with every other active player
/// (<see cref="PlayerRelation.Allied"/>), run by <see cref="CheatCommand"/>; refused while the sender has no other player.
/// </summary>
[SlotImplementation(Name)]
public sealed class PeaceCheat : ICheat
{
    public const string Name = "test.cheat.peace";

    public CommandResult Validate(World world, int player) =>
        world.System<PlayerTable>().ActivePlayers.Any(p => p.Index != player) ? CommandResult.Ok : CommandResult.Refused("test-alone");

    public void Apply(World world, int player)
    {
        var table = world.System<PlayerTable>();
        foreach (var p in table.ActivePlayers)
            if (p.Index != player) table.SetRelation(player, p.Index, PlayerRelation.Allied);
    }
}

/// <summary>
/// A mod that takes <c>ItsLikeAJackpot</c> away (CheatTests): the cheat of core.game's name, refused.
/// </summary>
[SlotImplementation(CheatNames.Jackpot)]
public sealed class NoJackpot : ICheat
{
    public CommandResult Validate(World world, int player) => CommandResult.Refused("test-no-jackpot");

    public void Apply(World world, int player) { }
}
