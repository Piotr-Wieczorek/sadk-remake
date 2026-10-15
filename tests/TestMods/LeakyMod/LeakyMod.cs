using Sadk.Engine.Mods;
using Sadk.TestTargets;

namespace LeakyMod;

/// <summary>
/// Subscribes to a static engine event and never unsubscribes: the engine's event keeps this mod's code alive.
/// </summary>
public sealed class Entry : IMod
{
    public void OnLoad(ModContext ctx) => EngineEvents.Tick += OnTick;
    void OnTick() { }
}
