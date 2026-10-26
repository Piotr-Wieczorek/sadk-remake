using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The effects of a building's six buffs (<see cref="BuildingBuff"/>; <c>S2CG::Building::Update</c> S 006abcf0, run every frame
/// for a building without a scaffold whose <c>showEffects</c> is set): each buff's effect runs while the simulation's test holds
/// (<see cref="IBuildingBuffsView"/>; <c>Particles::StartByName</c>, a no-op on a running handle) and is stopped with
/// <c>Stop(true)</c> while it does not. A test that does not apply to the building's type leaves its handle alone. The effects
/// play at the building's position with no rotation.
/// </summary>
public static class BuildingBuffs
{
    /// <summary>
    /// The effect of every buff but two (the string at S 007fa390).
    /// </summary>
    public const string SpeedUp = "ShipSpeedUp";

    /// <summary>
    /// The armor buff's effect (S 007fa82c).
    /// </summary>
    public const string Armor = "BuildingArmor";

    /// <summary>
    /// The rest buff's effect (S 007fa820).
    /// </summary>
    public const string Pause = "WorkerPause";

    /// <summary>
    /// The effect a buff runs.
    /// </summary>
    public static string EffectOf(BuildingBuff buff) => buff switch
    {
        BuildingBuff.Armor => Armor,
        BuildingBuff.WorkerPause => Pause,
        _ => SpeedUp,
    };
}
