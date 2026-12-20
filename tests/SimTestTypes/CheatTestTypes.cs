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

/// <summary>
/// A mod's <c>WhatCanEyeSee</c> in core.game's place (GodModeTests): the player explores the cells around the map's centre only,
/// radius 3; the god mode's sight is this cheat then.
/// </summary>
[SlotImplementation(CheatNames.Explore)]
public sealed class NearSightCheat : CoreGameExploreCheat
{
    public override void Apply(World world, int player)
    {
        var map = world.System<Core.Game.Map.MapSystem>();
        map.ExploreArea(new MapPos(map.Width / 2, map.Height / 2), 3, player);
    }
}

/// <summary>
/// A mod's <c>ItsLikeAJackpot</c> in core.game's place (GodModeTests): core.game's cheat whose goods are only the first ware of the
/// tribe's list; the god mode tops up only that good then.
/// </summary>
[SlotImplementation(CheatNames.Jackpot)]
public sealed class OneWareJackpot : CoreGameJackpotCheat
{
    public override IEnumerable<(Sadk.Engine.Registry.RegistryEntry Entry, Sadk.Engine.Content.GoodDef Good)> Goods(World world, int player) =>
        base.Goods(world, player).Where(g => g.Good.Type == Sadk.Engine.Content.GoodType.Ware).Take(1);
}
