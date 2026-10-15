using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 9: settlers (<c>NSettlers::System::Update</c>; settlers-jobs.md).
/// </summary>
[SimSystem("core.game.settlers", After = "core.game.mapbatch.end")]
public sealed partial class SettlerSystem : SimSystem { }
