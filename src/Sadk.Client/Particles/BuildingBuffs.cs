using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The effects of a building's buffs (<see cref="IBuildingBuff"/>, the match's <see cref="BuildingBuffSet"/>;
/// <c>S2CG::Building::Update</c> S 006abcf0, run every frame for a building without a scaffold whose <c>showEffects</c> is
/// set): each buff's effect (<see cref="IBuildingBuff.Effect"/>) runs while the simulation's test holds
/// (<see cref="BuildingRenderInputs.Buffs"/>; <c>Particles::StartByName</c>, a no-op on a running handle) and is stopped with
/// <c>Stop(true)</c> while it does not. A test that does not apply to the building's type leaves its handle alone. The effects
/// play at the building's position with no rotation.
/// </summary>
public static class BuildingBuffs
{
    /// <summary>
    /// The effect names of the buffs, by their places (what <see cref="BuildingBuffState"/>'s bits are).
    /// </summary>
    public static string[] EffectsOf(BuildingBuffSet buffs)
    {
        var effects = new string[buffs.Count];
        for (int i = 0; i < effects.Length; i++) effects[i] = buffs[i].Effect;
        return effects;
    }
}
