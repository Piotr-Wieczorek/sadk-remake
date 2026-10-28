using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// Step 7: the street net (<c>NNet::System::Update</c>; streets-transport.md).
/// </summary>
[ModApi]
[SimSystem("core.game.streetnet", After = "core.game.village")]
public sealed partial class StreetNetSystem : SimSystem { }
