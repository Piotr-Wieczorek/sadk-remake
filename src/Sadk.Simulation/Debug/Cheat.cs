using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Debug;

/// <summary>
/// The names of the cheats' piece registry and core.game's two cheats.
/// </summary>
[ModApi(Since = "0.4")]
public static class CheatNames
{
    /// <summary>
    /// The piece registry of the cheats (<see cref="ICheat"/>).
    /// </summary>
    public const string Registry = "debug.cheat";

    /// <summary>
    /// <c>WhatCanEyeSee</c> (<see cref="Cheats.Explore"/>).
    /// </summary>
    public const string Explore = "debug.cheat.explore";

    /// <summary>
    /// <c>ItsLikeAJackpot</c> (<see cref="Cheats.Jackpot"/>).
    /// </summary>
    public const string Jackpot = "debug.cheat.jackpot";
}

/// <summary>
/// A cheat of the simulation, registered by name (<see cref="CheatNames.Registry"/>) and run by the command
/// <see cref="CheatCommand"/> for its sender: the original's typed cheats are core.game's (<see cref="CoreGameExploreCheat"/>,
/// <see cref="CoreGameJackpotCheat"/>; the chat line, <c>nMenu::Game::OnKeyDown</c> S 005ec340), a mod adds its own or replaces
/// one by name. Every cheat runs only where the checks all cheats share allow it (<see cref="Cheats.Allowed"/>: offline, an
/// active sender), then its own <see cref="Validate"/>. One object serves every match of the mod set: it keeps no state.
/// </summary>
[ModApi(Since = "0.4")]
[Slot(CheatNames.Registry, Pieces = true)]
public interface ICheat
{
    /// <summary>
    /// Whether the cheat runs for the player now, after the shared checks; <see cref="CommandResult.Ok"/> by default.
    /// </summary>
    CommandResult Validate(World world, int player) => CommandResult.Ok;

    /// <summary>
    /// Runs the cheat for the player.
    /// </summary>
    void Apply(World world, int player);
}

/// <summary>
/// <c>WhatCanEyeSee</c> (<see cref="Cheats.Explore"/>); refused without a map.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(CheatNames.Explore)]
public class CoreGameExploreCheat : ICheat
{
    public virtual CommandResult Validate(World world, int player) =>
        world.TryGetSystem<MapSystem>(out _) ? CommandResult.Ok : CommandResult.Refused("no-map");

    public virtual void Apply(World world, int player) => Cheats.Explore(world, player);
}

/// <summary>
/// <c>ItsLikeAJackpot</c> (<see cref="Cheats.Jackpot"/>); refused without a village, accepted and without effect without a
/// finished depot, as the original's call.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(CheatNames.Jackpot)]
public class CoreGameJackpotCheat : ICheat
{
    public virtual CommandResult Validate(World world, int player) =>
        world.TryGetSystem<VillageSystem>(out _) ? CommandResult.Ok : CommandResult.Refused("no-village");

    public virtual void Apply(World world, int player) => Cheats.Jackpot(world, player);
}

/// <summary>
/// Runs a cheat by its name (<see cref="ICheat"/>, <see cref="CheatNames"/>) for the sender: the remake's command, refused in a
/// network match and for an inactive sender (<see cref="Cheats.Allowed"/>) and for a name no cheat is registered under.
/// </summary>
[ModApi(Since = "0.4")]
[GameCommand("core.game.cheat")]
public sealed record CheatCommand(string Name) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) => Cheats.Validate(ctx, Name);

    public void Execute(CommandContext ctx) => Cheats.Run(ctx, Name);
}
