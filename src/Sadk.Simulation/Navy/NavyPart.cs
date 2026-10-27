using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// A part of the navy that <see cref="NavySystem"/> owns (the harbours' links, the coast queries, the sea routes, the ships'
/// navigation, their cargo, the expeditions and the shipyards). The system keeps the ships, the routes and the harbours, the
/// tick order, the save sections and the seams; a part reaches the world, the other systems and the navy's lists through it,
/// and its sibling parts through the properties it declares.
/// </summary>
public abstract class NavyPart
{
    private protected NavyPart(NavySystem navy) => Navy = navy;

    /// <summary>
    /// The system that owns the part.
    /// </summary>
    protected NavySystem Navy { get; }

    private protected World World => Navy.World;

    private protected MapSystem Map => Navy.Map;

    private protected PlayerTable Players => Navy.Players;

    private protected ShipConfigDef Config => Navy.Config;

    private protected StreetNetSystem? Net => Navy.Net;

    private protected VillageSystem? Village => Navy.Village;

    private protected TransportSystem? Transport => Navy.Transport;

    private protected SettlerSystem? Settlers => Navy.Settlers;

    private protected Ship? ShipById(EntityId id) => Navy.ShipById(id);

    private protected Harbour? HarbourById(EntityId id) => Navy.HarbourById(id);

    private protected ShipRoute? RouteById(EntityId id) => Navy.RouteById(id);

    private protected bool Phase(Ship s, int n) => Navy.Phase(s, n);
}
