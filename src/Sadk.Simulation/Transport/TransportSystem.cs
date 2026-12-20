using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Transport;

/// <summary>
/// Step 10: transport (<c>NTransport::System</c>, 0x454 bytes, <c>NLogic::System+0x1c</c>; streets-transport.md §2.5, §2.6,
/// §3.6-§3.12). It holds the packages (<c>PackageSystem</c>, +0x08), the free packages (<c>PackageNeedSystem</c>, +0xa0) and the
/// needs with their open index (<c>NeedSystem</c>, +0xc8), and runs the street carriers' jobs (<see cref="ICarrierJobs"/>).
/// <para>
/// <see cref="Update"/> is <c>NTransport::System::Update</c> S 0064cbe0: with the unsigned tick, <c>tick % 11 == 0</c> the need
/// dispatcher, <c>tick % 3 == 0</c> the route revalidation of waiting packages, <c>tick % 5 == 0</c> the free packages, in this
/// order; all three also run at tick 0.
/// </para>
/// The parts: packages and routing (<c>TransportSystem.Packages.cs</c>), the hand-over at a flag
/// (<c>TransportSystem.Handover.cs</c>), the needs and the dispatcher (<c>TransportSystem.Needs.cs</c>), the free packages
/// (<c>TransportSystem.FreePackages.cs</c>), the carriers (<c>TransportSystem.Carriers.cs</c>) and the save, load, checksum and state hash
/// (<c>TransportSystem.Store.cs</c>).
/// </summary>
[ModApi]
[SimSystem("core.game.transport", After = "core.game.settlers")]
public sealed partial class TransportSystem : SimSystem
{
    /// <summary>
    /// The need dispatcher's period (S 0064cbe0).
    /// </summary>
    public static uint NeedPeriod => 11;

    /// <summary>
    /// The route revalidation's period (S 0064cbe0).
    /// </summary>
    public static uint RevalidationPeriod => 3;

    /// <summary>
    /// The free packages' period (S 0064cbe0).
    /// </summary>
    public static uint FreePackagePeriod => 5;

    ITransportVillage? village;
    StreetNetSystem? net;
    SettlerSystem? settlers;

    /// <summary>
    /// +0x04, the <c>initialised</c> byte: 1 from <c>Init</c>; saved and hashed (S 0064cf20, S 0064cbb0).
    /// </summary>
    public bool Initialised { get; private set; }

    /// <summary>
    /// The village side (<see cref="ITransportVillage"/>, the service <c>transport.village</c>: core.game's village unless a
    /// mod's system offers it).
    /// </summary>
    public ITransportVillage Village => village ??= World.Service<ITransportVillage>()
        ?? throw new InvalidOperationException("the world has no transport.village service (no village)");

    /// <summary>
    /// The street net.
    /// </summary>
    public StreetNetSystem Net => net ??= World.System<StreetNetSystem>();

    SettlerSystem Settlers => settlers ??= World.System<SettlerSystem>();

    /// <summary>
    /// <c>Init</c>; the systems beside the transport it asks, each the first of the world's systems that is one (null: none),
    /// and the carriers' decision points by name from the world's mod set (<see cref="TransportNames"/>): a name no mod
    /// registers is an <c>InvalidOperationException</c>.
    /// </summary>
    public override void Start(MatchSetup setup)
    {
        Initialised = true;
        sacrifices = World.Service<IVillageSacrifices>();
        Navy = World.Systems.OfType<NavySystem>().FirstOrDefault();
        admission = Named<IFlagAdmission>(TransportNames.FlagAdmissionRegistry, TransportNames.FlagAdmission);
        nextHop = Named<INextHop>(TransportNames.NextHopRegistry, TransportNames.NextHop);
        chooser = Named<IPackageChooser>(TransportNames.PackageChooserRegistry, TransportNames.ChoosePackage);
        streetCarrier = Named<ICarrierBehaviour>(TransportNames.CarrierBehaviourRegistry, TransportNames.StreetCarrier);
        returnDepot = Named<IReturnDepot>(TransportNames.ReturnDepotRegistry, TransportNames.ReturnDepot);
        goodsOrders = Named<IGoodsOrders>(TransportNames.GoodsOrdersRegistry, TransportNames.GoodsOrders);
        // the base game's alone (its exact class has no piece below it): the dispatcher runs the original's code directly
        goodsOrdersAlone = goodsOrders.GetType() == typeof(GoodsOrderService);
    }

    IVillageSacrifices? sacrifices;
    IFlagAdmission admission = null!;
    INextHop nextHop = null!;
    IPackageChooser chooser = null!;
    ICarrierBehaviour streetCarrier = null!;
    IReturnDepot returnDepot = null!;
    IGoodsOrders goodsOrders = null!;
    bool goodsOrdersAlone;

    /// <summary>
    /// The match's flag admission, <see cref="TransportNames.FlagAdmission"/>.
    /// </summary>
    public IFlagAdmission Admission => admission;

    /// <summary>
    /// The match's next-hop rule, <see cref="TransportNames.NextHop"/>.
    /// </summary>
    public INextHop NextHopRule => nextHop;

    /// <summary>
    /// The match's package chooser, <see cref="TransportNames.ChoosePackage"/>.
    /// </summary>
    public IPackageChooser Chooser => chooser;

    /// <summary>
    /// The match's street carrier, <see cref="TransportNames.StreetCarrier"/>.
    /// </summary>
    public ICarrierBehaviour StreetCarrierBehaviour => streetCarrier;

    /// <summary>
    /// The match's return-depot choice, <see cref="TransportNames.ReturnDepot"/>.
    /// </summary>
    public IReturnDepot ReturnDepot => returnDepot;

    /// <summary>
    /// The match's goods orders, <see cref="TransportNames.GoodsOrders"/>: the need dispatcher's choices.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IGoodsOrders GoodsOrders => goodsOrders;

    T Named<T>(string registry, string name) where T : class =>
        World.Named.TryGet<T>(registry, name, out var implementation) ? implementation
            : throw new InvalidOperationException($"the transport asks for {name} in {registry}, which no mod of the set registers");

    /// <summary>
    /// <c>NTransport::System::Update</c> S 0064cbe0.
    /// </summary>
    public override void Update()
    {
        uint tick = unchecked((uint)World.Tick);
        if (tick % NeedPeriod == 0) UpdateNeeds();
        if (tick % RevalidationPeriod == 0) RevalidatePackages();
        if (tick % FreePackagePeriod == 0) UpdateFreePackages();
    }

    /// <summary>
    /// The owner's transport rank of a good (<c>NPlayer::GoodPriorities::GetRankOfGood</c> S 005c2620): 0 for a good not in
    /// the list; a lower rank is carried first.
    /// </summary>
    public int RankOf(int player, RegistryEntry good) =>
        PlayerTable.IsSlot(player) ? World.System<PlayerTable>()[player].Priorities.RankOf(good.Id) : 0;

    internal Settler? SettlerOf(EntityId id) => id.IsValid ? Settlers.ById(id) : null;
}
