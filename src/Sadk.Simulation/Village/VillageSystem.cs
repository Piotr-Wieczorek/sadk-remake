using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// Step 6: buildings (<c>NVillage::System::Update</c>; village-buildings.md).
/// </summary>
[ModApi]
[SimSystem("core.game.village", After = "core.game.mapbatch.begin")]
public sealed partial class VillageSystem : SimSystem { }
