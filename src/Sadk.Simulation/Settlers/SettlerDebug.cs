using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// A debug command of the remake, not the original's (it has no original id and maps to no original event): makes
/// <c>Count</c> settlers of a profession (the good's original id) for a player on a cell, through the settler creator with the
/// given <c>leaveBuilding</c>, and sends each NPC among them, in creation order, to the next cell of the spiral around the
/// target (<c>NPC::SetMoveTargetCell</c>, the path of <c>se_moveNPCTo</c>). Settlers of the other types live by their own
/// rules: without buildings they go home, stray and die. It lets a world without buildings show settlers walking.
/// <para>
/// Refused in a network match (<see cref="MatchSetup.Network"/>): it is no move of the game, and every peer of the lockstep
/// would run it.
/// </para>
/// </summary>
[GameCommand("core.game.debug.spawnsettlers", Watcher = true)]
public sealed record DebugSpawnSettlers(int Player, int Good, int X, int Y, int Count, int TargetX = -1, int TargetY = -1, bool LeaveBuilding = false)
    : IGameCommand
{
    /// <summary>
    /// The most settlers one command makes.
    /// </summary>
    public static int MaxCount => 500;

    public CommandResult Validate(CommandContext ctx)
    {
        var world = ctx.World;
        if (world.Setup.Network) return CommandResult.Refused("debug-offline-only");
        if (!world.TryGetSystem<SettlerSystem>(out _) || !world.TryGetSystem<MapSystem>(out var map) || map.Width == 0)
            return CommandResult.Refused("no-map");
        if (!world.System<PlayerTable>().IsActive(Player)) return CommandResult.Refused("player-inactive");
        if (!map.InMap(new MapPos(X, Y))) return CommandResult.Refused("cell-outside-map");
        if (Count is < 1 || Count > MaxCount) return CommandResult.Refused("count");
        if (world.Registry is not { } registry || !registry.TryGetById(BaseKinds.Good, Good, out var e)
            || e.Definition is not GoodDef { SettlerType: not SettlerType.None })
            return CommandResult.Refused("not-a-settler-good");
        return CommandResult.Ok;
    }

    public void Execute(CommandContext ctx)
    {
        var world = ctx.World;
        var settlers = world.System<SettlerSystem>();
        var good = world.Registry!.GetById(BaseKinds.Good, Good);
        var targets = TargetX >= 0 ? HexGrid.Spiral(new MapPos(TargetX, TargetY), 10).GetEnumerator() : null;
        for (int i = 0; i < Count; i++)
        {
            var s = settlers.CreateSettler(Player, new MapPos(X, Y), good, LeaveBuilding);
            if (s is Npc npc && targets is not null && targets.MoveNext()) npc.SetMoveTargetCell(targets.Current);
        }
    }
}
