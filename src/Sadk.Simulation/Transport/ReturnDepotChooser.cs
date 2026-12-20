using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The base game's return depot, <see cref="TransportNames.ReturnDepot"/>: <c>BuildingList_FindNearestConnected(list +0x20,
/// flag, kind)</c> S 00557ef0 over the depot list (<see cref="TransportSystem.NearestConnectedDepot(Flag, int)"/>): the finished
/// depot in the net continent of the start flag with the smallest path cost of the kind, the earlier on a tie.
/// <para>
/// A mod that lets a depot refuse a good derives from it, wraps the chooser before it (a constructor taking
/// <see cref="IReturnDepot"/>, <see cref="StackedPiece{TSelf, TContract}"/>) and overrides <see cref="Accepts"/> (a warehouse
/// that forbids a good), calling the base for the refusals of the mods below:
/// the nearest depot that accepts is chosen, and when none in the continent accepts, the nearest one as the original chooses
/// it, so a package never stays without a destination and nothing lies on a flag for ever. The base accepts every depot, so its
/// answers are the original's.
/// </para>
/// <para>
/// Completeness: S 00557ef0 complete (with its −2 "no connection" cost that wins over every reachable depot).
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(TransportNames.ReturnDepot)]
public class ReturnDepotChooser : StackedPiece<ReturnDepotChooser, IReturnDepot>, IReturnDepot
{
    /// <summary>
    /// The base game's chooser (or a mod's that replaces it).
    /// </summary>
    public ReturnDepotChooser() { }

    /// <summary>
    /// A chooser over the one registered before it.
    /// </summary>
    protected ReturnDepotChooser(IReturnDepot below) : base(below) { }

    /// <inheritdoc/>
    public virtual Building? Choose(in ReturnDepotContext choice)
    {
        if (Below is { } below) return below.Choose(choice);
        var c = choice;
        var top = Top;
        return c.Transport.NearestConnectedDepot(c.From, c.NetKind, depot => top.Accepts(c, depot));
    }

    /// <summary>
    /// The depot takes the package's good (the base: every depot does).
    /// </summary>
    protected virtual bool Accepts(in ReturnDepotContext choice, Building depot) => Lower?.Accepts(choice, depot) ?? true;
}
