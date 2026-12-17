using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <remarks>
/// <para>
/// What the presentation draws of the packages besides their events (docs/remake/sim-boundary.md §4.4): where each is held,
/// announced where it changed (<see cref="PackageHolderChanged"/>).
/// </para>
/// </remarks>
public sealed partial class TransportSystem : IRenderInputSource
{
    /// <summary>
    /// <see cref="PackageHolderChanged"/> for every package, in creation order, whose holder (lying on a flag, its carrier, its
    /// cargo ship) differs from the one it announced last (<see cref="Package.AnnouncedHolder"/>, the presentation's
    /// bookkeeping: neither saved nor hashed). Only reads the world.
    /// </summary>
    public void AnnounceRenderInputs()
    {
        for (int i = 0; i < packages.Count; i++)
        {
            var p = packages[i];
            var holder = new PackageHolder(p.PlacedOnFlag, p.Carrier, p.CargoShip);
            if (holder == p.AnnouncedHolder) continue;
            p.AnnouncedHolder = holder;
            World.Emit(new PackageHolderChanged(p.Id, holder.PlacedOnFlag, holder.Carrier, holder.CargoShip));
        }
    }
}

/// <summary>
/// Where a package is held, as <see cref="PackageHolderChanged"/> announces it.
/// </summary>
internal readonly record struct PackageHolder(bool PlacedOnFlag, EntityId Carrier, EntityId CargoShip)
{
    /// <summary>
    /// A new package's: not lying, no carrier, no ship.
    /// </summary>
    public static PackageHolder None { get; } = new(false, EntityId.None, EntityId.None);
}
