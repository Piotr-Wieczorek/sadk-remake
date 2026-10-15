using Sadk.Engine.Simulation;

namespace Core.Game;

// The original's logic tick (NLogic::System::Update S 00527070; logic-core.md §4.2) as core.game's systems, in its order.
// Steps 1 and 2 (the tick counter and AdvanceNetTick, which executes the commands at a net tick boundary) are the tick
// driver's (Sadk.Session.SimHost); steps 21 and 22 (nextTickTime, the render scene's SyncLogicTick) are the driver's and the
// presentation's. Each system names the one before it, so a mod places its own between two of them
// (After = ..., Before = ...). They are empty until their subsystems are built; the player table holds the settings the
// first commands change.

/// <summary>
/// Step 3: the eight street planners cancel a street under construction whose path became invalid
/// (<c>StreetPlanner::CancelConstruction</c> S 00663740; streets-transport.md).
/// </summary>
[SimSystem("core.game.streetplanners")]
public sealed class StreetPlannerSystem : SimSystem { }

/// <summary>
/// Step 5: opens the bracket that collects the map's dirty areas (<c>MapUpdateBatch_Begin</c> S 00532180; the world's
/// <see cref="MapUpdateBatch"/>).
/// </summary>
[SimSystem("core.game.mapbatch.begin", After = "core.game.players")]
public sealed class MapBatchBeginSystem : SimSystem
{
    public override void Update() => World.MapBatch.Begin();
}

/// <summary>
/// Step 6: buildings (<c>NVillage::System::Update</c>; village-buildings.md).
/// </summary>
[SimSystem("core.game.village", After = "core.game.mapbatch.begin")]
public sealed class VillageSystem : SimSystem { }

/// <summary>
/// Step 7: the street net (<c>NNet::System::Update</c>; streets-transport.md).
/// </summary>
[SimSystem("core.game.streetnet", After = "core.game.village")]
public sealed class StreetNetSystem : SimSystem { }

/// <summary>
/// Step 8: closes the bracket of step 5 and flushes it: obstructed doodads removed, the construction map recomputed for
/// the dirty rectangle (<c>MapUpdateBatch_End</c> S 005321c0).
/// </summary>
[SimSystem("core.game.mapbatch.end", After = "core.game.streetnet")]
public sealed class MapBatchEndSystem : SimSystem
{
    public override void Update() => World.MapBatch.End();
}

/// <summary>
/// Step 9: settlers (<c>NSettlers::System::Update</c>; settlers-jobs.md).
/// </summary>
[SimSystem("core.game.settlers", After = "core.game.mapbatch.end")]
public sealed class SettlerSystem : SimSystem { }

/// <summary>
/// Step 10: transport (<c>NTransport::System::Update</c> S 0064cbe0; streets-transport.md).
/// </summary>
[SimSystem("core.game.transport", After = "core.game.settlers")]
public sealed class TransportSystem : SimSystem { }

/// <summary>
/// Step 13: fights (<c>NMilitary::System::Update</c>; military.md).
/// </summary>
[SimSystem("core.game.military", After = "core.game.doodads")]
public sealed class MilitarySystem : SimSystem { }

/// <summary>
/// Step 15: statistics, when initialised (<c>NLogic::Statistics::Update</c> S 00537ba0).
/// </summary>
[SimSystem("core.game.statistics", After = "core.game.navy")]
public sealed class StatisticsSystem : SimSystem { }

/// <summary>
/// Step 16: computer players (<c>NAI::System::Tick</c> S 00581a30; ai-player.md). Its post-load runs after the resources', as
/// in <c>NLogic::System::PostLoad</c>. A new game's computer slots are activated through <see cref="INewPlayerHandler"/>
/// (<c>NAI::System::ActivatePlayer</c>); the AI's own id allocations (an AI cell per new building, needs) come with it.
/// </summary>
[SimSystem("core.game.ai", After = "core.game.statistics")]
[BuildOrder(WorldBuildPhase.PostLoad, After = "core.game.resources")]
public sealed class ComputerPlayerSystem : SimSystem, INewPlayerHandler { }

/// <summary>
/// Step 17: sacrifices (<c>NSacrifice::System</c>, vtable slot +4).
/// </summary>
[SimSystem("core.game.sacrifices", After = "core.game.ai")]
public sealed class SacrificeSystem : SimSystem { }

/// <summary>
/// Step 19: map chests (<c>LogicChestSystem::Update</c> S 0052d660; logic-core.md §3.5). Its post-load (the "chest added"
/// events) runs before the spawn points', as in <c>NLogic::System::PostLoad</c>. A new game with a game seed (a network
/// match) distributes the chests after the players (<c>Game_DistributeChestsForNetworkMatch</c> S 00775dd0,
/// players-victory.md §3.4); an offline match has no seed and no chests. The distribution is not built yet: a seeded setup
/// is reported.
/// </summary>
[SimSystem("core.game.chests", After = "core.game.spawns")]
[BuildOrder(WorldBuildPhase.PostLoad, Before = "core.game.spawns")]
public sealed class ChestSystem : SimSystem
{
    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.NewGame && build.Setup.GameSeed != 0)
            build.Warn($"the setup has the game seed {build.Setup.GameSeed:x8}: the chests of a network match are not distributed yet");
    }
}

/// <summary>
/// Step 20: eliminations, progress, the winner (<c>VictoryCond_Update</c> S 00535d70; players-victory.md).
/// </summary>
[SimSystem("core.game.victory", After = "core.game.chests")]
public sealed class VictorySystem : SimSystem { }

/// <summary>
/// Step 23: the map script's <c>onLogicTick(tick)</c> (<c>GameScript_CallOnLogicTick</c> S 005b20d0), part of the
/// deterministic tick: it may change the simulation and draw random numbers (logic-core.md §4.2; lua.md). In the world build
/// it runs the script's top-level chunk (<see cref="WorldBuildPhase.MapScript"/>, before any player exists),
/// <c>onStarted()</c> (<see cref="WorldBuildPhase.Started"/>) and <c>onLoaded()</c> (<see cref="WorldBuildPhase.Loaded"/>), all
/// with the tick counter at −1 (lua.md §4.1). The script host is not built yet: the twenty shipped free-game maps have no
/// script; a map package that carries one says so (<c>LoadedMap.HasScript</c>), and the session reports that it does not run.
/// </summary>
[SimSystem("core.game.mapscript", After = "core.game.victory")]
public sealed class MapScriptSystem : SimSystem { }
