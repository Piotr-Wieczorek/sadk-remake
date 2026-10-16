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
public sealed record PackagePile(EntityId Package, EntityId Flag, bool Attached) : SimEvent;

/// <summary>
/// A player message (sim-boundary.md §5.1, players group): the original's <c>NPlayer::PostMessage</c> with a text key, a
/// message type and the cell it points at (<see cref="MapPos.None"/> for none). The simulation posts keys, never texts; the
/// presentation looks them up and decides what to show to which local player.
/// </summary>
/// <param name="Player">The player 0..7 the message is for.</param>
/// <param name="MessageKey">The text key (<c>"!flag blocked"</c>).</param>
/// <param name="Type">The original's message type (3 for <c>"!flag blocked"</c>, streets-transport.md §5).</param>
/// <param name="Cell">The cell the message points at.</param>
public sealed record MessagePosted(int Player, string MessageKey, int Type, MapPos Cell) : SimEvent
{
    /// <summary>
    /// The message's arguments (a building's type name for the village's messages, village-buildings.md §5.2); empty for none.
    /// </summary>
    public IReadOnlyList<string> Args { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The original's "post or refresh": when a message of the same type and key (and argument, unless
    /// <see cref="MatchKeyOnly"/>) lies on the same cell, its time is reset to 600 instead of a new one being added
    /// (<c>PlayerMessages_SendOrRefreshToPlayer</c> S 005c0270, <c>Timer_ResetTo600AndRegister</c> S 005c0230).
    /// </summary>
    public bool Refresh { get; init; }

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
}

/// <summary>
/// What the presentation and the panels read of one package (<c>NTransport::Package</c>, streets-transport.md §2.5;
/// sim-boundary.md §6.1): its good and where it is, on a flag or in a settler's hands. Its cell is the flag's cell, or the
/// carrier's cell while carried.
/// </summary>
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
public interface IPackageCargoView
{
    EntityId CargoShip { get; }
}
