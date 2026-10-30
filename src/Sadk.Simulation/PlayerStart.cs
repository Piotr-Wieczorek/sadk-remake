using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Where a new game's player starts (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 step 7): the player, its start
/// position, the start building type (the first building type with depot, casern and territory building all set, in the
/// order of the building property map; null when the registry has none), the map's starting goods for its tribe and the
/// tribe's bonus list when the player gets it (<c>Depot::AddInitialStock</c> S 0055b020: both lists are added to the start
/// building's depot).
/// </summary>
[ModApi]
public sealed record PlayerStart(Player Player, MapPos Position, RegistryEntry? StartBuilding, IReadOnlyList<(int Good, int Amount)> InitialGoods,
    IReadOnlyList<GoodAmount> Bonus);
