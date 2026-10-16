using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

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
/// (<c>TransportSystem.FreePackages.cs</c>), the carriers (<c>TransportSystem.Carriers.cs</c>) and the checksum
/// (<c>TransportSystem.Checksum.cs</c>).
/// </summary>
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
    VillageStandIn? standIn;
    StreetNetSystem? net;
    SettlerSystem? settlers;

    /// <summary>
    /// +0x04, the <c>initialised</c> byte: 1 from <c>Init</c>; saved and hashed (S 0064cf20, S 0064cbb0).
    /// </summary>
    public bool Initialised { get; private set; }

    /// <summary>
    /// The village side (<see cref="ITransportVillage"/>): the first system that implements it, else the stand-in.
    /// </summary>
    public ITransportVillage Village => village ??= World.Systems.OfType<ITransportVillage>().FirstOrDefault() ?? (standIn = new VillageStandIn(World));

    /// <summary>
    /// The stand-in village side when no system implements <see cref="ITransportVillage"/>; null otherwise.
    /// </summary>
    public VillageStandIn? StandIn => ReferenceEquals(Village, standIn) ? standIn : null;

    /// <summary>
    /// The street net.
    /// </summary>
    public StreetNetSystem Net => net ??= World.System<StreetNetSystem>();

    SettlerSystem Settlers => settlers ??= World.System<SettlerSystem>();

    public override void Start(MatchSetup setup) => Initialised = true;

    /// <summary>
    /// <c>NTransport::System::Update</c> S 0064cbe0.
    /// </summary>
    public override void Update()
    {
        StandIn?.Tick();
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
        PlayerTable.IsSlot(player) ? World.System<PlayerTable>()[player].Priorities.RankOf(good.OriginalId ?? -1) : 0;

    internal Settler? SettlerOf(EntityId id) => id.IsValid ? Settlers.ById(id) : null;
}
