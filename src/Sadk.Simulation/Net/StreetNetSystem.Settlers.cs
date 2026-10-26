using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The street net's side of walking (<see cref="ISettlerStreets"/>, settlers-jobs.md §3.8.5): the settler system finds it
/// among the world's systems.
/// </summary>
public sealed partial class StreetNetSystem : ISettlerStreets
{
    readonly IStreetNetwork?[] networks = new IStreetNetwork?[PlayerTable.SlotCount];

    EntityId ISettlerStreets.OwnFlagAt(int player, MapPos cell) => FindFlagAt(player, cell)?.Id ?? EntityId.None;

    MapPos ISettlerStreets.FindNearestFlagWithLink(int player, MapPos pos, EntityId flag) =>
        PlayerTable.IsSlot(player) && FlagById(flag) is { } f
            ? FindNearestFlagWithLink(player, pos, f.NetContinent(1), 1)?.Cell ?? MapPos.None
            : MapPos.None;

    IStreetNetwork? ISettlerStreets.StreetsOf(int player) =>
        PlayerTable.IsSlot(player) ? networks[player] ??= NetworkOf(player) : null;

    FlagQueue? queue;

    /// <summary>
    /// The flag queue (<c>Flag +0x188</c>, the waiting spots of <c>FlagParking</c>; Navy/FlagQueue.cs).
    /// </summary>
    public FlagQueue Queue => queue ??= new FlagQueue(World);

    IFlagQueue? ISettlerStreets.FlagQueue => Queue;
}
