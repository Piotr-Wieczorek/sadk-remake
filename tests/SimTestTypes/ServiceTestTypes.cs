using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's system over core.game's service <c>village.sacrifices</c> (ServiceTests): every production of modes 6 and 10 runs
/// at twice the speed its owner's sacrifices give; the rest passes on to the service it covers.
/// </summary>
[SimSystem("test.fastproduction")]
public sealed class FastProduction : SimSystem, IVillageSacrifices
{
    IVillageSacrifices? below;

    /// <summary>
    /// The service this one covers (core.game's sacrifices).
    /// </summary>
    public IVillageSacrifices? Below => below ??= World.ServiceBelow<IVillageSacrifices>(this);

    public float ProductionSpeedFactor(int player) => 2 * (Below?.ProductionSpeedFactor(player) ?? 1f);
    public float WorkerPauseFactor(int player) => Below?.WorkerPauseFactor(player) ?? 1f;
    public int CornDoublingFlag(int player) => Below?.CornDoublingFlag(player) ?? 0;
    public int MinerNeedNoFoodFlag(int player) => Below?.MinerNeedNoFoodFlag(player) ?? 0;
    public int TerritoryBonus(int player) => Below?.TerritoryBonus(player) ?? 0;
    public void UpdateBuilding(Building b) => Below?.UpdateBuilding(b);
    public void OnBuildingDestroyed(Building b) => Below?.OnBuildingDestroyed(b);
    public bool CinematicActive => Below?.CinematicActive ?? false;
}
