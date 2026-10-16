using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 20: eliminations, progress, the winner (<c>VictoryCond_Update</c> S 00535d70; players-victory.md).
/// </summary>
[SimSystem("core.game.victory", After = "core.game.chests")]
public sealed partial class VictorySystem : SimSystem { }
