using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <remarks>
/// <para>
/// What the presentation draws of the packages besides their events (docs/remake/sim-boundary.md §4.4): where each is held,
/// announced where it changed (<see cref="PackageHolderChanged"/>). A package is marked where its holder is written (the
/// setters of <see cref="Package.Carrier"/>, <see cref="Package.PlacedOnFlag"/> and <see cref="Package.CargoShip"/>, and its
/// added event), so the announcement after a tick compares only the marked ones.
/// </para>
/// </remarks>
public sealed partial class TransportSystem : IRenderInputSource
{
    // the packages marked since the last announcement, in the order they were marked: the presentation's bookkeeping, neither
    // saved nor hashed
    readonly List<Package> marked = new();

    /// <summary>
    /// Marks a package for the next announcement: a source of its holder was written. Only bookkeeping: the package is compared
    /// with what it announced last when the announcement runs.
    /// </summary>
    internal void MarkRenderInputs(Package p)
    {
        if (p.RenderMarked) return;
        p.RenderMarked = true;
        marked.Add(p);
    }

    /// <summary>
    /// <see cref="PackageHolderChanged"/> for every package, in creation order, whose holder (lying on a flag, its carrier, its
    /// cargo ship) differs from the one it announced last (<see cref="Package.AnnouncedHolder"/>, the presentation's
    /// bookkeeping: neither saved nor hashed). Only reads the world.
    /// </summary>
    public void AnnounceRenderInputs()
    {
        ClearMarks();
        for (int i = 0; i < packages.Count; i++) Announce(packages[i]);
    }

    /// <summary>
    /// <see cref="AnnounceRenderInputs"/> for the packages marked since the last announcement, in the order they were marked,
    /// those still in the world; with <see cref="World.CheckRenderInputMarks"/> the others are compared as well.
    /// </summary>
    public void AnnounceMarkedRenderInputs()
    {
        for (int i = 0; i < marked.Count; i++)
        {
            var p = marked[i];
            p.RenderMarked = false;
            if (packageById.TryGetValue(p.Id, out var live) && live == p) Announce(p);
        }
        marked.Clear();
        if (!World.CheckRenderInputMarks) return;
        for (int i = 0; i < packages.Count; i++)
        {
            var p = packages[i];
            var holder = new PackageHolder(p.PlacedOnFlag, p.Carrier, p.CargoShip);
            if (holder != p.AnnouncedHolder)
                throw new InvalidOperationException($"after tick {World.Tick}: {p} holds {holder}, announced {p.AnnouncedHolder}, unmarked");
        }
    }

    void ClearMarks()
    {
        for (int i = 0; i < marked.Count; i++) marked[i].RenderMarked = false;
        marked.Clear();
    }

    void Announce(Package p)
    {
        var holder = new PackageHolder(p.PlacedOnFlag, p.Carrier, p.CargoShip);
        if (holder == p.AnnouncedHolder) return;
        p.AnnouncedHolder = holder;
        World.Emit(new PackageHolderChanged(p.Id, holder.PlacedOnFlag, holder.Carrier, holder.CargoShip));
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
