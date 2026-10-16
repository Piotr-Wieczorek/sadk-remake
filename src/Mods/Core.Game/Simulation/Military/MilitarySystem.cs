using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 13: fights (<c>NMilitary::System::Update</c>; military.md).
/// </summary>
[SimSystem("core.game.military", After = "core.game.doodads")]
public sealed partial class MilitarySystem : SimSystem { }
