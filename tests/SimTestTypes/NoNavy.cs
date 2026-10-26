using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// Takes the navy's place in the tick (the statistics run after it) without writing any part of a save: a mod set without
/// ships.
/// </summary>
[SimSystem("core.game.navy", After = "core.game.military")]
public sealed class NoNavy : SimSystem;
