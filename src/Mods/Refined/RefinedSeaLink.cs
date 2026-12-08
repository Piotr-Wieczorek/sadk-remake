using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Village;

namespace Refined;

/// <summary>
/// <c>military.seaLink</c>, fixed: an attack by sea counts only a ship that can carry it. The original makes a ship of the player
/// on a route count as ready whenever its mission is active while an attack dispatches its attackers (<c>g_bSeaAttackDispatch</c>
/// S 0088a4cc in <c>Harbor::EvaluateRouteToPlayer</c> S 005b48c0), whatever fight the mission carries; but the ship it then
/// sends the soldiers with (<c>AttackConnector::SendSoldiersBySea</c> S 00575510) must carry this fight. So a building whose
/// nearest landing's route has the player's ship busy with another fight is chosen to go by sea and sends nobody, although
/// another landing with a free ship would have taken its soldiers, and the attack's count and the soldiers sent differ
/// (navy-and-military.md §5.2, mod-surface.md decision 14). Here a ship on an active mission counts as ready only for the fight
/// it carries (<see cref="CountsAsReady"/>), and a building counts by sea only when its own route's ship can carry the fight
/// being dispatched, or (outside a dispatch) when an idle ship at its exit can (<see cref="FindSeaLink"/>, through
/// <see cref="SeaLink.ShipFor"/>). Switch: <c>refined.seaAttackShips</c>.
/// </summary>
[SeaLink(MilitaryNames.SeaLink, Setting = RefinedSettings.SeaAttackShips)]
public sealed class SeaAttackShipsCarryTheirFight(ISeaLink below) : SeaLink(below)
{
    /// <inheritdoc/>
    public override bool CountsAsReady(in SeaLinkContext c, Ship ship) =>
        base.CountsAsReady(c, ship) && (c.Dispatching is not { } fight || ship.MilitaryFight == fight.Id);

    /// <inheritdoc/>
    public override SeaLinkPair? FindSeaLink(in SeaLinkContext c, Building building, Building target) =>
        base.FindSeaLink(c, building, target) is { } link && Top.ShipFor(c, link, building.Owner) is not null ? link : null;
}
