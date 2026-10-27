using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The carriers' decision points (docs/remake/mods.md §14.2): four named contracts of core.game whose base implementations
/// are the original's code, registered under the names here (<see cref="NamedImplementations"/>). The transport asks each
/// by its name, resolved once when the world starts (<see cref="TransportSystem.Start"/>); a mod changes how carriers decide
/// by registering its class under the same name (a later mod in load order replaces an earlier one), without Harmony.
/// <para>
/// A mod set whose names all come from the base game records nothing new; a mod that replaces one makes the match
/// remake-only (§9.4), and the match records it with every name (<see cref="NamedImplementations.Record"/>). One object
/// serves every match of the mod set, so an implementation keeps no state of a match: what a mod needs to remember (a
/// congestion load per flag, an overflow slot, a carrier's own timer) lives in the mod's own <see cref="SimSystem"/>, which
/// saves and checksums it (§7.2) and which the implementation finds through the context's
/// <c>Transport.World</c> (<see cref="World.System{T}"/>). A carrier's or a package's entry in it is keyed by its
/// <see cref="EntityId"/>; one whose settler or package is gone (<see cref="SettlerSystem.ById"/>,
/// <see cref="TransportSystem.PackageById"/> null) is the system's to drop.
/// </para>
/// </summary>
[ModApi]
public static class TransportNames
{
    /// <summary>
    /// The registry of <see cref="IFlagAdmission"/>.
    /// </summary>
    public const string FlagAdmissionRegistry = "flagAdmission";

    /// <summary>
    /// May a settler put his package down at a flag (<see cref="Transport.FlagAdmission"/>).
    /// </summary>
    public const string FlagAdmission = "transport.flagAdmission";

    /// <summary>
    /// The registry of <see cref="INextHop"/>.
    /// </summary>
    public const string NextHopRegistry = "nextHop";

    /// <summary>
    /// The next flag of a package toward its target flag (<see cref="NetNextHop"/>).
    /// </summary>
    public const string NextHop = "transport.nextHop";

    /// <summary>
    /// The registry of <see cref="IPackageChooser"/>.
    /// </summary>
    public const string PackageChooserRegistry = "packageChooser";

    /// <summary>
    /// Which package a street carrier takes and which one he exchanges (<see cref="Transport.PackageChooser"/>).
    /// </summary>
    public const string ChoosePackage = "transport.choosePackage";

    /// <summary>
    /// The registry of <see cref="ICarrierBehaviour"/>.
    /// </summary>
    public const string CarrierBehaviourRegistry = "carrierBehaviour";

    /// <summary>
    /// The street carrier's state machine (<see cref="StreetCarrier"/>).
    /// </summary>
    public const string StreetCarrier = "carrier.street";
}

/// <summary>
/// May a settler put his package down at a flag (<c>Transport_CarrierTryPlacePackageOnFlag</c> S 0064dae0), registered as
/// <see cref="TransportNames.FlagAdmission"/> (<see cref="FlagAdmissionAttribute"/>). Every settler that brings a package to
/// a flag asks it: a street carrier walking to the flag and waiting before it, a carrier sent out with a ware, a worker with
/// his product, a builder. Refused, the settler waits where he is and asks again; the base implementation
/// (<see cref="FlagAdmission"/>) counts the refusals on the package, and a street carrier gives his package up after
/// <see cref="TransportSystem.GiveUpLimit"/> of them.
/// </summary>
[ModApi]
[NamedContract(TransportNames.FlagAdmissionRegistry)]
public interface IFlagAdmission
{
    /// <summary>
    /// True when the settler may walk on and put his package down at the flag; may change the package's and the flag's
    /// admission state (an exchange reservation, the ticket, the blocked count, the package attached to the flag).
    /// </summary>
    bool TryPlace(in FlagAdmissionContext admission);
}

/// <summary>
/// The settler that asks, the package in his hands and the flag he brings it to.
/// </summary>
[ModApi]
public readonly record struct FlagAdmissionContext(TransportSystem Transport, Settler Settler, Package Package, Flag Flag);

/// <summary>
/// Registers a flag admission (<see cref="IFlagAdmission"/>) under its name.
/// </summary>
[ModApi]
public sealed class FlagAdmissionAttribute(string name) : NamedAttribute(name);

/// <summary>
/// The next flag of a package (<c>GetNextHopFlagCell</c> S 006666d0 as <c>TransportMovement::ComputeNextHop</c> S 0064f3a0
/// asks it), registered as <see cref="TransportNames.NextHop"/> (<see cref="NextHopAttribute"/>). The transport keeps the
/// answer in the package's one-entry cache (<see cref="TransportSystem.ComputeNextHop"/>, saved and hashed) and asks again
/// only when it is forced (the package put on a flag, a failed revalidation every 3rd tick, a return building assigned) or
/// asked from another cell or net; the free packages' return search asks it directly for the street a package in a hand
/// heads along.
/// </summary>
[ModApi]
[NamedContract(TransportNames.NextHopRegistry)]
public interface INextHop
{
    /// <summary>
    /// The cell of the flag after <see cref="NextHopContext.From"/> on the package's way to
    /// <see cref="NextHopContext.Target"/>, a flag directly linked to it by a street; <see cref="MapPos.None"/> when
    /// there is no way. It changes no state.
    /// </summary>
    MapPos NextHop(in NextHopContext hop);
}

/// <summary>
/// The package, the flag it goes on from and the flag it goes to (its target's flag, or the return building's flag the
/// free packages' search is about to give it).
/// </summary>
[ModApi]
public readonly record struct NextHopContext(TransportSystem Transport, Package Package, Flag From, Flag Target);

/// <summary>
/// Registers a next-hop rule (<see cref="INextHop"/>) under its name.
/// </summary>
[ModApi]
public sealed class NextHopAttribute(string name) : NamedAttribute(name);

/// <summary>
/// Which package a street carrier takes (<c>CarrierChoosePackageOnStreet</c> S 0064d8d0 with <c>FindBestPackageToCarry</c>
/// S 0064d7e0, at the looks of <c>WaitForPackage</c> S 0077ac50) and which one he takes in exchange for his own
/// (<c>FindSwapPackageAtStreetEnd</c> S 0064d750 with <c>FindBestSwapPackageOnFlag</c> S 0064d2f0, from the flag
/// admission), registered as <see cref="TransportNames.ChoosePackage"/> (<see cref="PackageChooserAttribute"/>). The
/// answers change no state: the carrier claims the chosen package (<see cref="Settlers.WaitForPackage"/>) and reserves the
/// exchange partner (<see cref="FlagAdmission"/>).
/// </summary>
[ModApi]
[NamedContract(TransportNames.PackageChooserRegistry)]
public interface IPackageChooser
{
    /// <summary>
    /// The package the carrier takes from one of his street's two flags, null for none. A chosen package lies on
    /// <see cref="StreetChoiceContext.Start"/> or <see cref="StreetChoiceContext.End"/>, awaits pickup (a target, a next
    /// waypoint, no carrier) and has its next waypoint at the street's other end.
    /// </summary>
    Package? ChooseOnStreet(in StreetChoiceContext choice);

    /// <summary>
    /// The package on <see cref="ExchangeChoiceContext.Flag"/> the carrier takes in exchange for
    /// <see cref="ExchangeChoiceContext.Carried"/>, toward <see cref="ExchangeChoiceContext.Toward"/> (his street's other
    /// end), null for none. A partner must pass <see cref="Kernels.FlagStacks{TPackage}.CanSwap"/>: the drop takes it off
    /// the flag only then (<see cref="TransportSystem.PutDownCarriedPackage"/>).
    /// </summary>
    Package? ChooseExchange(in ExchangeChoiceContext choice);
}

/// <summary>
/// The carrier, his street with its two flags, and the flag of the two he stands on (null for neither).
/// </summary>
[ModApi]
public readonly record struct StreetChoiceContext(
    TransportSystem Transport, Carrier Carrier, Street Street, Flag Start, Flag End, Flag? StandingOn);

/// <summary>
/// The carrier, the package in his hands, the flag he puts it down at, and his street's other end.
/// </summary>
[ModApi]
public readonly record struct ExchangeChoiceContext(
    TransportSystem Transport, Carrier Carrier, Package Carried, Flag Flag, Flag Toward);

/// <summary>
/// Registers a package chooser (<see cref="IPackageChooser"/>) under its name.
/// </summary>
[ModApi]
public sealed class PackageChooserAttribute(string name) : NamedAttribute(name);

/// <summary>
/// What a carrier does each tick in his state (<see cref="Settler.State"/>), registered by name
/// (<see cref="CarrierBehaviourAttribute"/>); a carrier assigned to a street runs <see cref="TransportNames.StreetCarrier"/>
/// (<c>Carrier::UpdateStreetTransport</c> S 0065b200, <see cref="StreetCarrier"/>). Extend it through
/// <see cref="StreetCarrier"/>, whose states are virtual handlers and whose state id space leaves room for a mod's own
/// states (<see cref="StreetCarrier.FirstModState"/>).
/// </summary>
[ModApi]
[NamedContract(TransportNames.CarrierBehaviourRegistry)]
public interface ICarrierBehaviour
{
    /// <summary>
    /// One tick of an active carrier (<see cref="SettlerStates.IsActive"/>) on his street.
    /// </summary>
    void Update(in CarrierContext carrier);
}

/// <summary>
/// The carrier, his job movies (<see cref="TransportSystem.MoviesOf"/>) and his street (null when the street reference no
/// longer finds one).
/// </summary>
[ModApi]
public readonly record struct CarrierContext(TransportSystem Transport, Carrier Carrier, CarrierMovies Movies, Street? Street);

/// <summary>
/// Registers a carrier behaviour (<see cref="ICarrierBehaviour"/>) under its name.
/// </summary>
[ModApi]
public sealed class CarrierBehaviourAttribute(string name) : NamedAttribute(name);
