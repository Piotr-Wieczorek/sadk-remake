using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// What <see cref="IStartLevelRule"/> is asked: a player, its kind as every machine sees it (<see cref="SlotKinds.Shared"/>:
/// a local and a remote human are both <see cref="SlotKind.LocalHuman"/>) and the start resources it was created with (the
/// original's <c>Player+0xec</c> <c>state</c>, one of <see cref="StartResourceLevels"/>).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct StartLevelQuery(int Player, SlotKind Kind, int StartResources);

/// <summary>
/// <c>players.startLevel</c> (mod-surface.md A9): what a player's start resources mean beyond the setup's level, the two readers
/// of the original's <c>state</c>: whether the start stock gets the tribe's bonus list (<c>Player::IsStateDefault</c>
/// S 005be350) and whether the player's mines need food (<c>Player::IsStateNotDefault</c> S 005be330). The base game's
/// (<see cref="CoreGameStartLevel"/>) is the original's. A mod gives a slot its own handicap (a bonus for a weak player, mines
/// that need no food) from the query, or from a slot setting it declares.
/// <para>
/// <see cref="Player.GetsStartBonus"/> and <see cref="Player.MinesNeedFood"/> ask it while a mod layers it (the table holds it,
/// <see cref="PlayerTable.StartLevel"/>); else they compute the original's formula. The start stock reads
/// <see cref="Player.GetsStartBonus"/> (<see cref="PlayerStart.Bonus"/>, the village's <c>Depot::AddInitialStock</c> S 0055b020),
/// the interface reads <see cref="Player.MinesNeedFood"/>. [TODO] S 00565bd0, S 005657c0: the village's mines decide whether
/// they must eat by the owner's kind and level (<c>MineOwner</c>, <c>MineRules.IsStateNotDefault</c>), not by this rule:
/// api-29's <c>production.mustEat</c> (mod-surface.md E4) reads it (docs/known-bugs.md, api-33's row).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("players.startLevel")]
public interface IStartLevelRule
{
    /// <summary>
    /// <c>Player::IsStateDefault</c> S 005be350: the start stock gets the tribe's bonus list.
    /// </summary>
    bool GetsStartBonus(in StartLevelQuery query);

    /// <summary>
    /// <c>Player::IsStateNotDefault</c> S 005be330: the player's mines need food.
    /// </summary>
    bool MinesNeedFood(in StartLevelQuery query);
}

/// <summary>
/// core.game's <c>players.startLevel</c> (<see cref="IStartLevelRule"/>): the original's two tests of <c>state</c>.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameStartLevel : IStartLevelRule
{
    /// <summary>
    /// S 005be350: a computer at start resources 3 (<see cref="StartResourceLevels.Hardcore"/>), anyone else at 0 or 1.
    /// </summary>
    public virtual bool GetsStartBonus(in StartLevelQuery q) => OriginalGetsStartBonus(q.Kind, q.StartResources);

    /// <summary>
    /// S 005be330: a computer unless at start resources 3, anyone else unless at 0.
    /// </summary>
    public virtual bool MinesNeedFood(in StartLevelQuery q) => OriginalMinesNeedFood(q.Kind, q.StartResources);

    /// <summary>
    /// <c>Player::IsStateDefault</c> S 005be350.
    /// </summary>
    public static bool OriginalGetsStartBonus(SlotKind kind, int state) => kind == SlotKind.Computer
        ? state == StartResourceLevels.Hardcore
        : state is StartResourceLevels.High or StartResourceLevels.Medium;

    /// <summary>
    /// <c>Player::IsStateNotDefault</c> S 005be330.
    /// </summary>
    public static bool OriginalMinesNeedFood(SlotKind kind, int state) =>
        kind == SlotKind.Computer ? state != StartResourceLevels.Hardcore : state != StartResourceLevels.High;
}

/// <summary>
/// Where and with what a player starts (<see cref="IPlayerStartRule"/>): the start position, the start building type (null:
/// none), the map's starting goods (good id and amount) and the bonus list added to the start building's depot.
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct StartPlan(MapPos Position, RegistryEntry? StartBuilding, IReadOnlyList<(int Good, int Amount)> InitialGoods,
    IReadOnlyList<GoodAmount> Bonus);

/// <summary>
/// What <see cref="IPlayerStartRule"/> is asked about a new game's active player: its slot, kind as every machine sees it,
/// tribe, start resources and the original's plan (<see cref="StartPlan"/>: the map's start position or the headquarters the map
/// has, the first building type with depot, casern and territory building, the map's starting goods for the tribe, the tribe's
/// bonus list when <see cref="Player.GetsStartBonus"/>).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct PlayerStartQuery(int Player, SlotKind Kind, RegistryEntry? Tribe, int StartResources, StartPlan Original);

/// <summary>
/// <c>match.playerStart</c> (mod-surface.md A9): where and with what each active player of a new game starts
/// (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 step 7, <c>Depot::AddInitialStock</c> S 0055b020), so a mod gives a slot
/// other goods, another start building or another place. The base game's (<see cref="CoreGamePlayerStart"/>) is the original's
/// plan, <see cref="PlayerStartQuery.Original"/>.
/// <para>
/// The table asks it once per active player, in slot order, while a mod layers it; the plan's position is where the computer
/// player starts (<see cref="INewPlayerHandler.ActivateComputer"/>) and the start building stands
/// (<see cref="INewPlayerHandler.PlaceStart"/>, <see cref="PlayerStart"/>). A position outside the map or a start building
/// that is no building type is refused. Then <see cref="PlayerStarted"/>.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("match.playerStart")]
public interface IPlayerStartRule
{
    /// <summary>
    /// The player's start.
    /// </summary>
    StartPlan Plan(in PlayerStartQuery query);
}

/// <summary>
/// core.game's <c>match.playerStart</c> (<see cref="IPlayerStartRule"/>): the original's plan.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGamePlayerStart : IPlayerStartRule
{
    /// <summary>
    /// S 005abb60 step 7: <see cref="PlayerStartQuery.Original"/>.
    /// </summary>
    public virtual StartPlan Plan(in PlayerStartQuery q) => q.Original;
}

/// <summary>
/// A new game's player started (<see cref="PlayerTable"/>'s creation of the players, S 005abb60 step 7): after its computer
/// player was activated and its start building placed (<see cref="INewPlayerHandler"/>), with the plan it started from
/// (<see cref="IPlayerStartRule"/>). A load announces no start.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record PlayerStarted(int Player, MapPos Position, RegistryEntry? StartBuilding) : SimEvent;
