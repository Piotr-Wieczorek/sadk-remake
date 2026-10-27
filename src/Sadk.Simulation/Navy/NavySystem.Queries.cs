using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// The navy's answers to the presentation (INavyQueries; game-commands.md §5.1, ingame-ui.md §3.6): the route actions'
/// availability and failure codes, a ship's expedition requests and its name key. Pure reads.
/// </para>
/// </remarks>
public sealed partial class NavySystem : INavyQueries
{
    int INavyQueries.AssignShipBlockReason(EntityId route, int player) =>
        RouteById(route) is { } r ? Expeditions.GetAssignShipBlockReason(r, player) : -1;

    bool INavyQueries.HasActivePlayerExpedition(EntityId route, int player) =>
        RouteById(route) is { } r && Expeditions.HasActivePlayerExpedition(r, player);

    int INavyQueries.FoundColonyBlockReason(EntityId route, int player) =>
        RouteById(route) is { } r ? Expeditions.GetFoundColonyBlockReason(r, player) : -1;

    IReadOnlyList<BuildingRequest> INavyQueries.ShipRequests(EntityId ship) =>
        Transport is { } t ? t.NeedsOf(ship).Select(n => new BuildingRequest(n.Good, n.Serving?.Id ?? EntityId.None)).ToArray()
            : Array.Empty<BuildingRequest>();

    string INavyQueries.ShipNameKey(EntityId ship) => ShipById(ship) is { } s ? ShipNameKey(s) : "";
}
