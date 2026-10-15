using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 10: transport (<c>NTransport::System::Update</c> S 0064cbe0; streets-transport.md).
/// </summary>
[SimSystem("core.game.transport", After = "core.game.settlers")]
public sealed partial class TransportSystem : SimSystem { }
