using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 3: the eight street planners cancel a street under construction whose path became invalid
/// (<c>StreetPlanner::CancelConstruction</c> S 00663740; streets-transport.md).
/// </summary>
[SimSystem("core.game.streetplanners")]
public sealed partial class StreetPlannerSystem : SimSystem { }
