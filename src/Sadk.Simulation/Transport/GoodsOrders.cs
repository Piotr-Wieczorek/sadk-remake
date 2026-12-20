using System.Runtime.CompilerServices;
using Core.Game.Net;
using Core.Game.Transport.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// How the transport serves the goods its buildings and ships need (<c>NeedSystem::Update</c> S 00652170,
/// streets-transport.md §3.11), registered as <see cref="TransportNames.GoodsOrders"/>, beside the village's settler orders
/// (<see cref="Village.ISettlerOrders"/>): which open need of a good is served first at a goods network, whether a free package
/// is there and which serves it, which depot supplies the good, and whether the package or a new carrier from the depot goes.
/// The dispatcher's loop around them (players, categories, goods by rank, one node per goods network, every 20th tick) is the
/// transport's; so are the stamp the chosen need gets and the marking of the distribution group around the choice.
/// </summary>
[ModApi(Since = "0.4")]
[Slot(TransportNames.GoodsOrdersRegistry, Pieces = true)]
public interface IGoodsOrders
{
    /// <summary>
    /// <c>GoodOrderIndex_SelectOrderForNode</c> S 00652e00: which of the bucket's open needs, at the goods network of
    /// <paramref name="node"/>, is served first; null for none there. The base: category 2 (a store's) the highest
    /// <c>(now − stamp) − 10 × units already in the store</c> (S 00651330), 1 (a ship's) the oldest, 0 the goods distribution of
    /// the owner's group for the good (S 00652b70, <c>ArrangementBase::PickNext</c> S 005c30c0) or, without one, the oldest. The
    /// caller writes the chosen need's stamp and marks the group's entries around the call.
    /// </summary>
    NeedGood? SelectNeed(in GoodsOrderContext c, NeedBucket<NeedGood> bucket, Flag node);

    /// <summary>
    /// <c>PackageNeedSystem::HasFreePackageInNetwork</c> S 006501d0: a free package of the good lies in the goods network of
    /// <paramref name="node"/>, so the dispatcher looks for one before a depot sends a carrier.
    /// </summary>
    bool HasFreePackage(in GoodsOrderContext c, Flag node);

    /// <summary>
    /// <c>PackageNeedSystem::FindNearestFreePackage</c> S 006502d0: the free package of the good that serves a need whose target
    /// flag is <paramref name="target"/>, null for none. The base: of the free packages in registration order, in the target's
    /// goods network and not lying on the target itself, the nearest by hex distance between the flags, the first on a tie.
    /// </summary>
    Package? FindFreePackage(in GoodsOrderContext c, Flag target);

    /// <summary>
    /// <c>BuildingList_FindNearestConnectedWithGood</c> S 00557da0 over the depot list (mods.md §14.4's supplier search): the
    /// depot that supplies the good to <paramref name="from"/>, null for none. The base:
    /// <see cref="TransportSystem.NearestConnectedSupplier"/>.
    /// </summary>
    Building? FindSupplier(in GoodsOrderContext c, Flag from, bool ignoreGoodFlags);

    /// <summary>
    /// <c>NeedSystem::Update</c> S 00652170's comparison: true when the free package goes to the need, false when the supplier
    /// sends a carrier with a new unit (if it is ready to). The base: no supplier, or the path cost from the target to the
    /// package's flag at most the cost from the supplier's entrance to the target (kind 0).
    /// </summary>
    bool PreferPackage(in GoodsOrderContext c, NeedGood need, Package package, Building? supplier);
}

/// <summary>
/// The dispatcher's question: the transport, the player whose open needs are visited, the good and the need category of the
/// bucket (0 a building's, 1 a ship's, 2 a finished store's; <see cref="TransportSystem.CategoryOf"/>).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct GoodsOrderContext(TransportSystem Transport, int Player, RegistryEntry Good, int Category)
{
    /// <summary>
    /// The world of the match.
    /// </summary>
    public World World => Transport.World;
}

/// <summary>
/// The base game's goods orders, <see cref="TransportNames.GoodsOrders"/>: the original's selectors and scans of the need
/// dispatcher, unchanged.
/// <para>
/// A mod that serves a good's needs in another order, takes packages from farther away or prefers one depot derives from it,
/// wraps the service before it (a constructor taking <see cref="IGoodsOrders"/>, <see cref="StackedPiece{TSelf, TContract}"/>)
/// and overrides the steps it changes, asking the base for the rest. While only the base game's is registered (the service is of
/// exactly this class, so no piece lies below it), the transport's dispatcher runs the original's code without asking it.
/// </para>
/// <list type="table">
/// <listheader><term>Function</term><description>Address, state</description></listheader>
/// <item><term>GoodOrderIndex_SelectOrderForNode</term><description>S 00652e00, complete (<see cref="SelectNeed"/>; the stamp in the caller)</description></item>
/// <item><term>GoodOrderBucket_SelectByStockAndAge</term><description>S 00651330, complete (<see cref="SelectNeed"/>)</description></item>
/// <item><term>GoodOrderBucket_SelectByArrangement</term><description>S 00652b70, complete (<see cref="SelectNeed"/>; the marking in the caller)</description></item>
/// <item><term>ArrangementBase::PickNext</term><description>S 005c30c0, complete (<see cref="SelectNeed"/>)</description></item>
/// <item><term>PackageNeedSystem::HasFreePackageInNetwork</term><description>S 006501d0, complete (<see cref="HasFreePackage"/>)</description></item>
/// <item><term>PackageNeedSystem::FindNearestFreePackage</term><description>S 006502d0, complete (<see cref="FindFreePackage"/>)</description></item>
/// <item><term>BuildingList_FindNearestConnectedWithGood</term><description>S 00557da0, complete (<see cref="FindSupplier"/>)</description></item>
/// <item><term>NeedSystem::Update, the cost comparison</term><description>S 00652170, complete (<see cref="PreferPackage"/>)</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(TransportNames.GoodsOrders)]
public class GoodsOrderService : StackedPiece<GoodsOrderService, IGoodsOrders>, IGoodsOrders
{
    /// <summary>
    /// The base game's service (or a mod's that replaces it).
    /// </summary>
    public GoodsOrderService() { }

    /// <summary>
    /// A service over the one registered before it.
    /// </summary>
    protected GoodsOrderService(IGoodsOrders below) : base(below) { }

    /// <inheritdoc/>
    public virtual NeedGood? SelectNeed(in GoodsOrderContext c, NeedBucket<NeedGood> bucket, Flag node) =>
        Below is { } below ? below.SelectNeed(c, bucket, node) : c.Transport.SelectNeedOriginal(c.Player, bucket, node);

    /// <inheritdoc/>
    public virtual bool HasFreePackage(in GoodsOrderContext c, Flag node) =>
        Below is { } below ? below.HasFreePackage(c, node) : HasFreePackageAlone(c, node);

    /// <inheritdoc/>
    public virtual Package? FindFreePackage(in GoodsOrderContext c, Flag target) =>
        Below is { } below ? below.FindFreePackage(c, target) : FindFreePackageAlone(c, target);

    /// <inheritdoc/>
    public virtual Building? FindSupplier(in GoodsOrderContext c, Flag from, bool ignoreGoodFlags) =>
        Below is { } below ? below.FindSupplier(c, from, ignoreGoodFlags) : FindSupplierAlone(c, from, ignoreGoodFlags);

    /// <inheritdoc/>
    public virtual bool PreferPackage(in GoodsOrderContext c, NeedGood need, Package package, Building? supplier) =>
        Below is { } below ? below.PreferPackage(c, need, package, supplier) : PreferPackageAlone(c, need, package, supplier);

    // the steps without a piece below: the steps above at the bottom of the stack, and the transport's dispatcher while the
    // match's service is of exactly this class (no piece below it; TransportSystem's direct path), so both run the same code
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool HasFreePackageAlone(in GoodsOrderContext c, Flag node) => c.Transport.HasFreePackageInNetwork(c.Good, node);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Package? FindFreePackageAlone(in GoodsOrderContext c, Flag target) => c.Transport.FindNearestFreePackage(c.Good, target);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Building? FindSupplierAlone(in GoodsOrderContext c, Flag from, bool ignoreGoodFlags) =>
        c.Transport.NearestConnectedSupplier(from, c.Good, ignoreGoodFlags);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool PreferPackageAlone(in GoodsOrderContext c, NeedGood need, Package package, Building? supplier) =>
        c.Transport.PrefersPackageOriginal(need, package, supplier);
}
