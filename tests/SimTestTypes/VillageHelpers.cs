using Core.Game;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A transport for the village tests: packages on a flag counted per good up to a capacity, the requests as they come and
/// go. The real transport (packages, needs, carriers) is built elsewhere.
/// </summary>
[SimSystem("villagetest.transport", After = "core.game.mapscript")]
public sealed class FakeTransport : SimSystem, IVillageTransport
{
    /// <summary>
    /// Packages one flag holds per good before it counts as full.
    /// </summary>
    public int Capacity { get; set; } = 100;

    public List<(EntityId Flag, RegistryEntry Good)> Packages { get; } = new();

    public int RequestsAdded { get; private set; }

    public int RequestsRemoved { get; private set; }

    public bool IsFlagFullForGood(Flag flag, RegistryEntry good) => Packages.Count(p => p.Flag == flag.Id && ReferenceEquals(p.Good, good)) >= Capacity;

    public void PutPackageOnFlag(Flag flag, RegistryEntry good) => Packages.Add((flag.Id, good));

    public void RequestAdded(Building building, WareRequest request) => RequestsAdded++;

    public void RequestRemoved(Building building, WareRequest request) => RequestsRemoved++;
}
