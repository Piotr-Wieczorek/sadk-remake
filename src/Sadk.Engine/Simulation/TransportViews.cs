using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A package was put on a flag's stacks or taken off them (the original's callback slots +0x68 "attached" and +0x6c
/// "detached", raised by <c>TransportLink_AttachPackageToFlag</c> S 0053c980 and <c>TransportLink_DetachPackageFromFlag</c>
/// S 0053c9d0; sim-boundary.md §5.1): the presentation adds the good to the flag's pile or takes it away. A package that the
/// flag registered without a free stack place (streets-transport.md §3.9, "Fate of a stack-less package") raises it too.
/// </summary>
/// <param name="Package">The package.</param>
/// <param name="Flag">The flag.</param>
/// <param name="Attached">True when it was put on the flag, false when it was taken off.</param>
[ModApi]
public sealed record PackagePile(EntityId Package, EntityId Flag, bool Attached) : SimEvent;

/// <summary>
/// Where a package is held changed (docs/remake/sim-boundary.md §4.4, §5.1): what the original's item reads of its logic
/// package every tick (<c>Item::UpdateCarrierAttachment</c> S 006d09b0, run for every item by
/// <c>UpdateAllCarrierAttachments</c> S 0069c4e0). Emitted after the tick's systems (and at the end of the world's build, and
/// after the commands of a gap between two ticks) for every package whose three values differ from those it last announced (a
/// new package's from: not lying, no carrier, no ship). It reaches the tick record's consumers (the presentation,
/// <c>MatchContext.Events</c>), not the in-tick handlers (<see cref="World.On{T}"/>).
/// </summary>
/// <param name="Package">the package</param>
/// <param name="PlacedOnFlag">it lies on a flag (<see cref="IPackageView.PlacedOnFlag"/>)</param>
/// <param name="Carrier">the settler that carries it or claimed it on its flag (<see cref="IPackageView.Carrier"/>), none
/// otherwise</param>
/// <param name="CargoShip">the ship whose cargo holds it (<see cref="IPackageCargoView.CargoShip"/>), none otherwise</param>
[ModApi(Since = "0.3")]
public sealed record PackageHolderChanged(EntityId Package, bool PlacedOnFlag, EntityId Carrier, EntityId CargoShip) : SimEvent;

/// <summary>
/// A player message (sim-boundary.md §5.1, players group): the original's <c>NPlayer::PostMessage</c> with a text key, a
/// message type and the cell it points at (<see cref="MapPos.None"/> for none). The simulation posts keys, never texts; the
/// presentation looks them up and decides what to show to which local player.
/// </summary>
/// <param name="Player">The player 0..7 the message is for.</param>
/// <param name="MessageKey">The text key (<c>"!flag blocked"</c>).</param>
/// <param name="Type">The original's message type (3 for <c>"!flag blocked"</c>, streets-transport.md §5).</param>
/// <param name="Cell">The cell the message points at.</param>
[ModApi]
public sealed record MessagePosted(int Player, string MessageKey, int Type, MapPos Cell) : SimEvent
{
    /// <summary>
    /// The message's arguments (a building's type name for the village's messages, village-buildings.md §5.2); empty for none.
    /// </summary>
    public IReadOnlyList<string> Args { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The original's "post or refresh": when the player's list holds a message that <see cref="Refreshes"/> accepts, only its
    /// time is reset to 600 (<c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270, <c>Timer_ResetTo600AndRegister</c>
    /// S 005c0230; its cell, text and argument stay); otherwise the message is added (<c>!No resources found.</c>,
    /// <c>!Found Resource</c>).
    /// </summary>
    public bool Refresh { get; init; }

    /// <summary>
    /// The <c>maxDist</c> the poster passes to <c>NPlayer::Messages::FindMatchingWithArg</c> S 005c1e40: a listed message
    /// whose cell lies at a hex distance below it is the one refreshed. 1 (the same cell) for
    /// <c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270, the player's warnings (<c>Player::Update</c> S 005bf8a0) and a
    /// catapult hit (<c>Building::OnCatapultHit</c> S 0055e080); 7 for a geologist's find
    /// (<c>GoDigging::PlaceResourceSignAndNotify</c> S 0077b2f0, the push at 0077b430).
    /// </summary>
    public int RefreshDistance { get; init; } = 1;

    /// <summary>
    /// <c>NPlayer::Messages::FindMatchingWithArg</c> S 005c1e40 for one listed message: the same type (<c>+0x7c</c>), the same
    /// text key (<c>Message::GetText</c> S 005c1e10, <c>+0x24</c>) and the same argument (<c>Message::GetArg</c> S 005c1de0,
    /// <c>+0x5c</c>), both compared as whole strings (the argument not with <see cref="MatchKeyOnly"/>), and <c>MapPos::HexDistance</c> S 00675040 from this post's cell to the
    /// listed message's cell (<c>+0x1c</c>) below <see cref="RefreshDistance"/> (a signed compare; (−1, −1) is an ordinary
    /// position there, so two messages without a cell lie at distance 0). The list is walked oldest first and the first
    /// match is taken.
    /// </summary>
    /// <param name="type">The listed message's type.</param>
    /// <param name="key">Its text key.</param>
    /// <param name="arg">Its argument (empty for none).</param>
    /// <param name="cell">The cell it points at; a refresh never moves it.</param>
    public bool Refreshes(int type, string key, string arg, MapPos cell) =>
        type == Type && key == MessageKey && (MatchKeyOnly || arg == (Args.Count > 0 ? Args[0] : ""))
        && HexGrid.Distance(Cell, cell) < RefreshDistance;

    /// <summary>
    /// The original's "post unless pending": when a matching message lies on the same cell, nothing is posted and the pending
    /// one is left as it is, its time not reset (<c>TerritoryLostFlags::NotifyLostTerritory</c> S 006797f0).
    /// </summary>
    public bool UnlessPending { get; init; }

    /// <summary>
    /// The match of <see cref="Refresh"/> and <see cref="UnlessPending"/> compares type, key and cell only
    /// (<c>PlayerMessages_FindNearForPlayer</c> S 005c01b0 → <c>Messages::FindMatching</c> S 005c1fd0); without it the argument is
    /// compared too (<c>Messages::FindMatchingWithArg</c> S 005c1e40).
    /// </summary>
    public bool MatchKeyOnly { get; init; }

    /// <summary>
    /// A text the original composes before it adds the message (a composite format: <c>{0}</c> the key's text in the local
    /// language, <c>{1}</c>.. the <see cref="Args"/>), null for a plain key. The message then keeps the composed string as its text
    /// with no argument, as the original stores it (<c>NPlayer::Messages::Store</c> S 005c1900); e.g. the <c>!DEFEAT</c> letter of
    /// <c>VictoryConditions::CheckPlayerEliminated</c> S 00535b90, <c>"{0}: {1} ({2})"</c>.
    /// </summary>
    public string? TextFormat { get; init; }
}

/// <summary>
/// What the presentation and the panels read of one package (<c>NTransport::Package</c>, streets-transport.md §2.5;
/// sim-boundary.md §6.1): its good and where it is, on a flag or in a settler's hands. Its cell is the flag's cell, or the
/// carrier's cell while carried.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(EntityAdded), typeof(EntityRemoved), typeof(PackageHolderChanged))]
[ReadModel.Asked]
public interface IPackageView : IEntityView
{
    /// <summary>
    /// The good; a package is one unit.
    /// </summary>
    RegistryEntry Good { get; }

    /// <summary>
    /// The flag the package is registered on (<c>flagRef</c>), none while carried.
    /// </summary>
    EntityId Flag { get; }

    /// <summary>
    /// The settler that carries the package or has claimed it on its flag (<c>carrierRef</c>), none otherwise.
    /// </summary>
    EntityId Carrier { get; }

    /// <summary>
    /// The package lies on a flag (<c>placedOnFlag</c>); false while it is in a hand or in cargo.
    /// </summary>
    bool PlacedOnFlag { get; }

    /// <summary>
    /// The building the package is on its way to (a need's building or a storehouse it is returned to), none for a free
    /// package without one.
    /// </summary>
    EntityId TargetBuilding { get; }
}

/// <summary>
/// The ship whose cargo holds a package (<c>NTransport::Package +0x98</c>, its id at <c>+0xac</c>; streets-transport.md §2.5),
/// none otherwise: the presentation hides the good of a package aboard a ship (<c>Item::UpdateCarrierAttachment</c>
/// S 006d09b0, <c>Item::Update</c> S 006d0720; world-objects-rendering.md §3.3). A package that does not implement it is on
/// no ship.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(PackageHolderChanged))]
[ReadModel.Asked]
public interface IPackageCargoView
{
    EntityId CargoShip { get; }
}

/// <summary>
/// A good reached the building or ship it was carried to (docs/remake/mod-api.md M5, api-27;
/// <c>NTransport::System::DeliverPackage</c> S 0064cc60): a package that served a need delivered (<c>NeedSystem::DeliverPackage</c>
/// S 00651bc0: the building collects the good, <c>Depot::CollectGoods</c>), or a free package brought back into its return
/// building's stock (S 006509a0, <see cref="Returned"/>). Emitted once the good is in the building, before the package's
/// removal. Made while wanted (<see cref="World.Wants{T}"/>): a match in which nothing listens for it makes none.
/// </summary>
/// <param name="Package">the package, removed right after</param>
/// <param name="Good">its good</param>
/// <param name="Owner">the player whose package it was</param>
/// <param name="Building">the building that took the good; none for a ship's need</param>
/// <param name="Ship">the ship whose need it served; none for a building's</param>
/// <param name="Carrier">the carrier that brought it in; none for a package delivered where it lay on the target's flag
/// (<c>NeedSystem::SettleIdlePackages</c> S 00651f10)</param>
/// <param name="Returned">a free package brought back into its return building, which served no need</param>
[ModApi(Since = "0.4")]
public sealed record GoodDelivered(EntityId Package, RegistryEntry Good, int Owner, EntityId Building, EntityId Ship, EntityId Carrier,
    bool Returned) : SimEvent;

/// <summary>
/// A need for one unit of a good got the package that serves it (docs/remake/mod-api.md M5, api-27): the dispatcher's choice
/// (<c>NeedSystem::Update</c> S 00652170: a free package, or a new one a supplier sends out, <c>DispatchPackageFromBuilding</c>
/// S 00651770) or a mod's (<c>TransportSystem.AssignToNeed</c>): the package's target set, the need served by it and out of the
/// open index. The good arrives later (<see cref="GoodDelivered"/>), or the need is open again when the package is released
/// or lost. Made while wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Package">the serving package</param>
/// <param name="Good">the good needed</param>
/// <param name="Owner">the player whose need it is</param>
/// <param name="Building">the building that needs it; none for a ship's need</param>
/// <param name="Ship">the ship that needs it; none for a building's</param>
/// <param name="Category">the need's order category (<c>GoodOrder_GetCategory</c> S 006541e0: 0 production and construction,
/// 1 a ship's, 2 a store's)</param>
/// <param name="RequestedAt">the tick the need was made (its stamp)</param>
[ModApi(Since = "0.4")]
public sealed record NeedServed(EntityId Package, RegistryEntry Good, int Owner, EntityId Building, EntityId Ship, int Category,
    int RequestedAt) : SimEvent;
