using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 5: opens the bracket that collects the map's dirty areas (<c>MapUpdateBatch_Begin</c> S 00532180; the world's
/// <see cref="MapUpdateBatch"/>).
/// </summary>
/// <remarks>
/// <para>
/// The original's logic tick (NLogic::System::Update S 00527070; logic-core.md §4.2) as core.game's systems, in its order.
/// Steps 1 and 2 (the tick counter and AdvanceNetTick, which executes the commands at a net tick boundary) are the tick
/// driver's (Sadk.Session.SimHost); steps 21 and 22 (nextTickTime, the render scene's SyncLogicTick) are the driver's and the
/// presentation's. Each system names the one before it, so a mod places its own between two of them (After = ..., Before =
/// ...). They are empty until their subsystems are built; the player table holds the settings the first commands change. The
/// village, street net, street planners, settlers and transport are partial classes in their own folders (Village/, Net/,
/// Settlers/, Transport/, Sacrifices/), one file per concern; step 17, the sacrifices, is Sacrifices/SacrificeSystem.cs.
/// </para>
/// </remarks>
[SimSystem("core.game.mapbatch.begin", After = "core.game.players")]
public sealed class MapBatchBeginSystem : SimSystem
{
    public override void Update() => World.MapBatch.Begin();
}

/// <summary>
/// Step 8: closes the bracket of step 5 and flushes it: obstructed doodads removed, the construction map recomputed for
/// the dirty rectangle (<c>MapUpdateBatch_End</c> S 005321c0).
/// </summary>
[SimSystem("core.game.mapbatch.end", After = "core.game.streetnet")]
public sealed class MapBatchEndSystem : SimSystem
{
    public override void Update() => World.MapBatch.End();
}

// Step 15, the statistics, is Statistics/StatisticsSystem.cs; step 16, the computer players, AI/ComputerPlayerSystem.cs; step 19,
// the map chests, Chests/ChestSystem.cs.

// Step 23, the map script's onLogicTick, is MapScript/MapScriptSystem.cs.
