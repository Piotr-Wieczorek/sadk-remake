using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;

namespace AudioBaseMod;

/// <summary>
/// Every effect is audible: the base below the test mod's layer (core.game's client code, whose base is the original's, needs
/// Godot's servers to load).
/// </summary>
[SlotImplementation]
public sealed class EveryEffect : IAudibleRule
{
    public bool Audible(in AudibleQuery query) => true;
}
