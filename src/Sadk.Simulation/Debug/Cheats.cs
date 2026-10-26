using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Debug;

/// <summary>
/// The simulation parts of the original's typed cheats (the chat line, <c>nMenu::Game::OnKeyDown</c> S 005ec340;
/// sadk-resurrected docs/sim/camera-input-cutscenes.md §3.12, ingame-ui.md §8). The original tests the line only in the offline
/// role (<c>NComm_Manager_IsRole0</c> S 004083d0) and then writes the state from the interface directly, outside its command
/// path; the remake sends each cheat that changes the world as a command of its own (<see cref="CheatExplore"/>,
/// <see cref="CheatJackpot"/>), so the command log and a replay hold it and a faithful match stays deterministic. The commands
/// are the remake's (no original id: the original has no event for them) and are refused in a network match, as the original
/// never runs them there. The god mode (<see cref="GodModeSystem"/>) uses the same rules.
/// </summary>
public static class Cheats
{
    /// <summary>
    /// The count <c>ItsLikeAJackpot</c> adds of each good (the <c>GoodAmount</c>'s amount, a constant of
    /// <c>Cheat_FillStoreWithGoods</c> S 005eba50).
    /// </summary>
    public const int JackpotAmount = 10;

    /// <summary>
    /// <c>WhatCanEyeSee</c> (S 005ec340): <c>MapModifier::ExploreArea((width / 2, height / 2), height, player)</c> S 00674800
    /// (<see cref="MapSystem.ExploreArea"/>: the player and every active player that is not its enemy explore the area, and the
    /// owners of the buildings they now see are marked spotted). Nothing for an inactive player or without a map.
    /// </summary>
    public static void Explore(World world, int player)
    {
        if (!world.TryGetSystem<MapSystem>(out var map) || map.Width == 0 || !world.System<PlayerTable>().IsActive(player)) return;
        map.ExploreArea(new MapPos(map.Width / 2, map.Height / 2), map.Height, player);
    }

    /// <summary>
    /// The goods of <c>Cheat_FillStoreWithGoods</c> S 005eba50: the tribe's goods list (<c>tp_addGood</c>, tribe property
    /// +0x24), then its jobs list (<c>tp_addJob</c>, +0x34: the second carrier and the soldier ranks), in list order, each
    /// looked up in the good table and skipped when its good type is 2 or 3 (<see cref="GoodType.WareGroup"/>,
    /// <see cref="GoodType.EitherGroup"/>) or when the table has no such good.
    /// </summary>
    public static IEnumerable<(RegistryEntry Entry, GoodDef Good)> JackpotGoods(TribeDef tribe)
    {
        foreach (var list in new[] { tribe.Goods, tribe.Jobs })
            foreach (var r in list)
                if (r.Entry is { Definition: GoodDef { Type: not (GoodType.WareGroup or GoodType.EitherGroup) } good } entry)
                    yield return (entry, good);
    }

    /// <summary>
    /// <c>ItsLikeAJackpot</c>, <c>Cheat_FillStoreWithGoods</c> S 005eba50: the player's first finished depot
    /// (<see cref="VillageSystem.FirstFinishedDepot"/>, S 00558730) gets <see cref="JackpotAmount"/> of each of
    /// <see cref="JackpotGoods"/> in its store stock (<c>stockB</c>, <c>Depot +0x28</c>: <see cref="Building.OutputStock"/>)
    /// through <c>Stock::AddEntry</c> S 00539e10, which checks no capacity and no accepted goods, so soldiers and settlers
    /// land in a storehouse as well. Nothing when the player has no finished depot. Returns the building, or null.
    /// </summary>
    public static Building? Jackpot(World world, int player)
    {
        if (!world.TryGetSystem<VillageSystem>(out var village) || !PlayerTable.IsSlot(player)) return null;
        if (world.System<PlayerTable>()[player].TribeDef is not { } tribe || village.FirstFinishedDepot(player) is not { } depot) return null;
        foreach (var (entry, _) in JackpotGoods(tribe)) depot.OutputStock.AddEntry(entry, JackpotAmount);
        world.Emit(new BuildingStockChanged(depot.Id));
        return depot;
    }

    /// <summary>
    /// The checks every cheat command shares: offline only (<see cref="MatchSetup.Network"/>; the original's role-0 test
    /// S 004083d0), and an active sender.
    /// </summary>
    internal static CommandResult Allowed(CommandContext ctx)
    {
        if (ctx.World.Setup.Network) return CommandResult.Refused("cheat-offline-only");
        if (!ctx.World.System<PlayerTable>().IsActive(ctx.Sender)) return CommandResult.Refused("player-inactive");
        return CommandResult.Ok;
    }
}

/// <summary>
/// The typed cheat <c>WhatCanEyeSee</c> for the sender (<see cref="Cheats.Explore"/>). The remake's command: the original
/// explores from the interface (S 005ec340); refused in a network match.
/// </summary>
[GameCommand("core.game.cheat.explore")]
public sealed record CheatExplore : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var allowed = Cheats.Allowed(ctx);
        if (!allowed.Accepted) return allowed;
        return ctx.World.TryGetSystem<MapSystem>(out _) ? CommandResult.Ok : CommandResult.Refused("no-map");
    }

    public void Execute(CommandContext ctx) => Cheats.Explore(ctx.World, ctx.Sender);
}

/// <summary>
/// The typed cheat <c>ItsLikeAJackpot</c> for the sender (<see cref="Cheats.Jackpot"/>). The remake's command: the original
/// fills the stock from the interface (S 005ec340, S 005eba50); refused in a network match. Without a finished depot it is
/// accepted and does nothing, as the original's call does.
/// </summary>
[GameCommand("core.game.cheat.jackpot")]
public sealed record CheatJackpot : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var allowed = Cheats.Allowed(ctx);
        if (!allowed.Accepted) return allowed;
        return ctx.World.TryGetSystem<VillageSystem>(out _) ? CommandResult.Ok : CommandResult.Refused("no-village");
    }

    public void Execute(CommandContext ctx) => Cheats.Jackpot(ctx.World, ctx.Sender);
}
