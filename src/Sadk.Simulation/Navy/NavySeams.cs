using Sadk.Engine;
using Core.Game.AI;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The navy's side of the village (<c>NVillage::Construction::dtor</c> S 0055e8c0): removing a ship-building site erases the ship it
/// still references. The village asks the service <c>village.navy</c> (<see cref="World.Service{T}"/>).
/// </summary>
[ModApi(Since = "0.4")]
[Service("village.navy")]
public interface IVillageNavy
{
    /// <summary>
    /// A ship-building site's construction is destroyed (<see cref="VillageSystem.RemoveBuilding"/>, its components).
    /// </summary>
    void ShipSiteRemoved(Building site);

    /// <summary>
    /// The ship a ship-building site's construction still references (<c>Construction +0x50</c>) with its construction's remaining
    /// values (<c>+0x48</c> the main part, <c>+0x4c</c> the frame), which the removal's refund reads
    /// (<c>Construction::CollectReturnedGoods</c> S 0055e510); null when the building references none.
    /// </summary>
    (float RemainingMain, float RemainingFrame)? SiteShip(Building site);
}

/// <remarks>
/// <para>
/// The seams the other systems ask of the navy (navy.md §5.4, §5.5): the street net's flag and sea street destructors, the
/// sacrifices' harbours and ships, the village's ship-building sites and the settlers' ship builders.
/// </para>
/// </remarks>
public sealed partial class NavySystem : IStreetNetHooks, ISacrificeNavy, IVillageNavy, ISettlerShips
{
    /// <summary>
    /// The last two parts of <c>NNet::Flag::dtor</c> S 0066a8d0: the queued settlers unlinked (<see cref="FlagQueue.FlagDestroyed"/>),
    /// then the harbour (<c>NavyLink_UnlinkHarborBuilding</c> S 0053c1f0): the flag's harbour loses it (<see cref="HarbourLinks.DetachFlag"/>),
    /// then <c>Flag::UnlinkNavyObject</c> S 00669eb0: the computer players told while the flag still holds its harbour
    /// (<c>AIPlayers_NotifyHarborRemoved</c> S 0053be70, <see cref="INavyAi"/>), then the flag's harbour reference cleared.
    /// </summary>
    void IStreetNetHooks.FlagDestroyed(Flag flag)
    {
        Net?.Queue.FlagDestroyed(flag);
        if (HarbourById(flag.Harbour) is { } h && h.Flag == flag.Id)
        {
            HarbourLinks.DetachFlag(h);
            Ai?.HarborRemoved(flag);
        }
        flag.Harbour = EntityId.None;
    }

    /// <summary>
    /// The last step of <c>NNet::Street::dtor</c> S 00669210 for a sea street: the ship route's street reference cleared.
    /// </summary>
    void IStreetNetHooks.SeaStreetRemoved(Street street) => SeaRoutes.SeaStreetRemoved(street);

    IReadOnlyList<(EntityId Id, MapPos Cell)> ISacrificeNavy.Harbours() => harbours.Select(h => (h.Id, h.Cell)).ToArray();

    IReadOnlyList<(EntityId Id, MapPos Cell)> ISacrificeNavy.CompletedShipsOf(int player) =>
        ships.Where(s => s.Owner == player && s.Finished).Select(s => (s.Id, s.Cell)).ToArray();

    void ISacrificeNavy.ScheduleSinking(EntityId ship)
    {
        if (ShipById(ship) is { } s) ScheduleSinking(s);
    }

    void IVillageNavy.ShipSiteRemoved(Building site) => Shipyards.ShipSiteRemoved(site);

    (float RemainingMain, float RemainingFrame)? IVillageNavy.SiteShip(Building site) => Shipyards.SiteShip(site);

    void ISettlerShips.UnlinkShipConstructor(Constructor builder) => Shipyards.UnlinkShipConstructor(builder);
}
