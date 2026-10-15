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
/// Step 5: opens the bracket that collects the map's dirty areas (<c>MapUpdateBatch_Begin</c> S 00532180).
/// </summary>
[SimSystem("core.game.mapbatch.begin", After = "core.game.players")]
public sealed class MapBatchBeginSystem : SimSystem { }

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
public sealed class MapBatchEndSystem : SimSystem { }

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
/// Step 11: resources and animals (<c>NResources::System::Update</c>; map-resources.md).
/// </summary>
[SimSystem("core.game.resources", After = "core.game.transport")]
public sealed class ResourceSystem : SimSystem { }

/// <summary>
/// Step 12: doodads (<c>NDoodads::System::Update</c>).
/// </summary>
[SimSystem("core.game.doodads", After = "core.game.resources")]
public sealed class DoodadSystem : SimSystem { }

/// <summary>
/// Step 13: fights (<c>NMilitary::System::Update</c>; military.md).
/// </summary>
[SimSystem("core.game.military", After = "core.game.doodads")]
public sealed class MilitarySystem : SimSystem { }

/// <summary>
/// Step 14: ships (<c>NNavy::System</c>, vtable slot +4; navy.md).
/// </summary>
[SimSystem("core.game.navy", After = "core.game.military")]
public sealed class NavySystem : SimSystem { }

/// <summary>
/// Step 15: statistics, when initialised (<c>NLogic::Statistics::Update</c> S 00537ba0).
/// </summary>
[SimSystem("core.game.statistics", After = "core.game.navy")]
public sealed class StatisticsSystem : SimSystem { }

/// <summary>
/// Step 16: computer players (<c>NAI::System::Tick</c> S 00581a30; ai-player.md).
/// </summary>
[SimSystem("core.game.ai", After = "core.game.statistics")]
public sealed class ComputerPlayerSystem : SimSystem { }

/// <summary>
/// Step 17: sacrifices (<c>NSacrifice::System</c>, vtable slot +4).
/// </summary>
[SimSystem("core.game.sacrifices", After = "core.game.ai")]
public sealed class SacrificeSystem : SimSystem { }

/// <summary>
/// Step 18: spawn points (<c>LogicSpawnSystem::Update</c> S 0052ccc0; logic-core.md §3.5).
/// </summary>
[SimSystem("core.game.spawns", After = "core.game.sacrifices")]
public sealed class SpawnPointSystem : SimSystem { }

/// <summary>
/// Step 19: map chests (<c>LogicChestSystem::Update</c> S 0052d660; logic-core.md §3.5).
/// </summary>
[SimSystem("core.game.chests", After = "core.game.spawns")]
public sealed class ChestSystem : SimSystem { }

/// <summary>
/// Step 20: eliminations, progress, the winner (<c>VictoryCond_Update</c> S 00535d70; players-victory.md).
/// </summary>
[SimSystem("core.game.victory", After = "core.game.chests")]
public sealed class VictorySystem : SimSystem { }

/// <summary>
/// Step 23: the map script's <c>onLogicTick(tick)</c> (<c>GameScript_CallOnLogicTick</c> S 005b20d0), part of the
/// deterministic tick: it may change the simulation and draw random numbers (logic-core.md §4.2; lua.md).
/// </summary>
[SimSystem("core.game.mapscript", After = "core.game.victory")]
public sealed class MapScriptSystem : SimSystem { }
