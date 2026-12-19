using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The base game's package chooser, <see cref="TransportNames.ChoosePackage"/> (streets-transport.md §3.8 "Choosing a
/// package", §3.9 "Exchange"), on the transport's rules over its flags (<see cref="TransportSystem.Choice"/>,
/// <see cref="Kernels.PackageChoice{TFlag, TPackage}"/>): the score is the owner's transport rank of the good, +50 when the
/// far flag has no room for it; only scores below 100 count; the first package found wins a tie. A mod extends it by deriving
/// from it and registering its class under the same name.
/// <para>
/// The exchange test inside <c>FindBestPackageToCarry</c> S 0064d7e0 (a full far flag costs nothing when it offers an
/// exchange partner) is the kernel's own <c>FindBestSwapPackageOnFlag</c>, not <see cref="ChooseExchange"/>.
/// </para>
/// <para>
/// Completeness: <c>CarrierChoosePackageOnStreet</c> S 0064d8d0, <c>FindBestPackageToCarry</c> S 0064d7e0,
/// <c>FindSwapPackageAtStreetEnd</c> S 0064d750 (its street and flag lookup is <see cref="TransportSystem.FindSwapPackageAtStreetEnd"/>),
/// <c>FindBestSwapPackageOnFlag</c> S 0064d2f0 complete.
/// </para>
/// </summary>
[ModApi]
[SlotImplementation(TransportNames.ChoosePackage)]
public class PackageChooser : StackedPiece<PackageChooser, IPackageChooser>, IPackageChooser
{
    /// <summary>
    /// The base game's chooser (or a mod's that replaces it).
    /// </summary>
    public PackageChooser() { }

    /// <summary>
    /// A chooser over the one registered before it.
    /// </summary>
    protected PackageChooser(IPackageChooser below) : base(below) { }

    /// <summary>
    /// <c>NTransport::System::CarrierChoosePackageOnStreet(carrier)</c> S 0064d8d0
    /// (<see cref="Kernels.PackageChoice{TFlag, TPackage}.ChooseOnStreet"/>).
    /// </summary>
    public virtual Package? ChooseOnStreet(in StreetChoiceContext choice) =>
        Below is { } below ? below.ChooseOnStreet(choice) :
        choice.Transport.Choice.ChooseOnStreet(choice.Start, choice.End, choice.StandingOn);

    /// <summary>
    /// <c>FindBestSwapPackageOnFlag</c> S 0064d2f0 (<see cref="Kernels.PackageChoice{TFlag, TPackage}.FindBestSwapPackageOnFlag"/>).
    /// </summary>
    public virtual Package? ChooseExchange(in ExchangeChoiceContext choice) =>
        Below is { } below ? below.ChooseExchange(choice) :
        choice.Transport.Choice.FindBestSwapPackageOnFlag(choice.Flag, choice.Toward, choice.Carried);
}
