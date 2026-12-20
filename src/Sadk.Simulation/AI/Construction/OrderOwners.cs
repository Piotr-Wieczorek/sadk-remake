using Core.Game.AI.Economy;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <summary>
/// The names of the construction system's order owners (<see cref="IAiOrderOwner"/>): the registry and the base game's nine,
/// in the order <c>Player::Activate</c> S 00582870 registers them (<see cref="Base"/>), which decides ties between equal scores.
/// </summary>
[ModApi(Since = "0.4")]
public static class AiOrderOwnerNames
{
    /// <summary>
    /// The registry of the order owners (<see cref="SlotRegistries.AiOrderOwner"/>).
    /// </summary>
    public const string Registry = SlotRegistries.AiOrderOwner;

    /// <summary>4: the forester construction (<see cref="ForesterConstruction"/>, IOrderOwner face S 007ea750).</summary>
    public const string Forester = "ai.order.forester";

    /// <summary>7: the ship construction (<see cref="ShipConstruction"/>, S 007ea7d8).</summary>
    public const string Ships = "ai.order.ships";

    /// <summary>8: the hunter construction (<see cref="ConstructionHunter"/>).</summary>
    public const string Hunter = "ai.order.hunter";

    /// <summary>2: the needs' construction (<see cref="Needs.NeedsConstruction"/>).</summary>
    public const string Needs = "ai.order.needs";

    /// <summary>1: the cells' depot creation (<see cref="CellDepotCreation"/>, S 007ea58c).</summary>
    public const string Depots = "ai.order.depots";

    /// <summary>6: the cells' clearing (<see cref="CellClearing"/>, S 007ea510).</summary>
    public const string Clearing = "ai.order.clearing";

    /// <summary>3: the military building creation (<see cref="Expansion.MilitaryBuildingCreation"/>).</summary>
    public const string MilitaryBuildings = "ai.order.militaryBuildings";

    /// <summary>5: the catapult construction (<see cref="Military.CatapultConstruction"/>).</summary>
    public const string Catapults = "ai.order.catapults";

    /// <summary>9: the casern placement (<see cref="Military.CasernPlacement"/>).</summary>
    public const string Casern = "ai.order.casern";

    /// <summary>
    /// The base owners in the order every computer player polls them: <c>ConstructionSystem::Activate</c> S 00592a20 registers
    /// the forester, ship and hunter constructions, then <c>Player::Activate</c> S 00582870 the needs' construction, the cells'
    /// two and the military's three; <c>ConstructionSystem::Load</c> S 00592860 and <c>Player::Load</c> register them again in the
    /// same order.
    /// </summary>
    public static IReadOnlyList<string> Base { get; } =
        new[] { Forester, Ships, Hunter, Needs, Depots, Clearing, MilitaryBuildings, Catapults, Casern };

    /// <summary>
    /// The highest id of a base owner: a mod's owner takes a higher one.
    /// </summary>
    public const int LastBaseId = 9;

    /// <summary>
    /// core.game's load check of the order owners (<see cref="CoreGameLoadCheck"/>), beside the engine's check that a profile's
    /// names are registered and listed once (<see cref="SlotUses.Check"/>): a mod's owner takes an id above
    /// <see cref="LastBaseId"/> that no other owner of the set has, a base owner keeps its name's id, and a profile lists only
    /// added owners (the base ones run for every computer player).
    /// </summary>
    public static void Check(Registry registry, NamedImplementations named, Diagnostics diagnostics)
    {
        if (named.Registry(Registry) is not { } owners) return;
        var byId = new SortedDictionary<int, string>();
        foreach (var (name, entry) in owners.Entries)
        {
            if (!named.TryGet<IAiOrderOwner>(Registry, name, out var owner)) continue;
            int baseIndex = IndexOf(name);
            if (baseIndex >= 0 && owner.Id != BaseIds[baseIndex])
                diagnostics.Error(entry.Owner, $"the order owner {name} keeps the base game's id {BaseIds[baseIndex]}, not {owner.Id}", name);
            else if (baseIndex < 0 && owner.Id <= LastBaseId)
                diagnostics.Error(entry.Owner, $"the order owner {name} has the id {owner.Id}; a mod's owner takes an id above {LastBaseId}", name);
            if (byId.TryGetValue(owner.Id, out var other))
                diagnostics.Error(entry.Owner, $"the order owners {other} and {name} share the id {owner.Id}", name);
            else byId[owner.Id] = name;
        }
        if (!registry.TryGetKind(BaseKinds.AiProfile, out _)) return;
        foreach (var e in registry.Entries(BaseKinds.AiProfile))
            if (e.Definition is AiProfileDef profile)
                foreach (var use in profile.OrderOwners)
                    if (IndexOf(use.Use) >= 0)
                        diagnostics.Error(e.Owner, $"the order owner {use.Use} is polled by every computer player; a profile lists only added owners", e.ToString());
    }

    static readonly int[] BaseIds = { 4, 7, 8, 2, 1, 6, 3, 5, 9 };

    static int IndexOf(string name)
    {
        for (int i = 0; i < Base.Count; i++)
            if (Base[i] == name) return i;
        return -1;
    }
}

/// <summary>
/// An order owner of a computer player's construction system (<c>IOrderOwner</c>; ai-player.md §3.5), a kind of the computer
/// players (docs/remake/mods.md §14.6): a source of construction requests. Every 50 ticks without an active order
/// (<c>ConstructionSystem::Tick</c> S 00592210) the system polls its owners in their order: a valid request scores
/// <c>(now − timestamp) · priority</c> and the strictly best one is built (<c>ConsiderNeedRequest</c> S 00592070); the owner is
/// told where the building was placed (<see cref="Placed"/>) or why the order ended (<see cref="Finished"/>). The active owner
/// is saved by its id (<see cref="ConstructionSystem.ActiveOwnerId"/>). The base game's nine are the original's modules
/// (<see cref="AiOrderOwnerNames"/>, ids 1..9), polled by every computer player in the original's order; a mod adds one under a
/// name of its own with an id above 9, polled after them by the players whose profile lists it
/// (<see cref="AiProfileDef.OrderOwners"/>), and keeps its request per player where it likes (a component of the player, a
/// <c>[Saved]</c> member of its system). One object serves every match and player.
/// <code><![CDATA[
/// [SlotImplementation("frontier.towers")]
/// public sealed class TowerOrders : AiOrderOwner
/// {
///     public override int Id => 20;
///     public override ConstructionOrder RequestOf(AiPlayer player) => player.World.System<TowerSystem>().OrderOf(player.Slot);
///     public override void Placed(AiPlayer player, MapPos pos) => RequestOf(player).Invalidate();
///     public override void Finished(AiPlayer player, bool couldNotAfford) => RequestOf(player).Invalidate();
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(AiOrderOwnerNames.Registry, Pieces = true)]
public interface IAiOrderOwner
{
    /// <summary>
    /// The owner's number (the original's vtable slot 3, the construction system's <c>activeNeedId</c>): 1..9 for the base
    /// game's, above 9 for a mod's; unique in the mod set, never 0.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The player's pending request (vtable slot 0; <see cref="ConstructionOrder.IsValid"/> false for none). The same object on
    /// every call for a player.
    /// </summary>
    ConstructionOrder RequestOf(AiPlayer player);

    /// <summary>
    /// The building of the player's order was placed at <paramref name="pos"/> (vtable slot +4).
    /// </summary>
    void Placed(AiPlayer player, MapPos pos);

    /// <summary>
    /// The player's order ended without a placement (vtable slot +8): <paramref name="couldNotAfford"/> for the cost (state 4),
    /// false for no place (state 5).
    /// </summary>
    void Finished(AiPlayer player, bool couldNotAfford);
}

/// <summary>
/// The base of the order owners: an owner over the one registered before it under its name (its constructor takes
/// <see cref="IAiOrderOwner"/>) leaves what it does not override, and <c>base</c>, to that one.
/// <code><![CDATA[
/// [SlotImplementation(AiOrderOwnerNames.Forester)]
/// public sealed class EagerForesters(IAiOrderOwner below) : AiOrderOwner(below)
/// {
///     public override ConstructionOrder RequestOf(AiPlayer player)
///     {
///         var r = base.RequestOf(player);
///         if (r.IsValid && r.Priority < 40) r.Priority = 40;   // foresters before the rest
///         return r;
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public abstract class AiOrderOwner : StackedPiece<AiOrderOwner, IAiOrderOwner>, IAiOrderOwner
{
    /// <summary>
    /// An owner at the bottom of its name.
    /// </summary>
    protected AiOrderOwner() { }

    /// <summary>
    /// An owner over the one registered before it under its name.
    /// </summary>
    protected AiOrderOwner(IAiOrderOwner below) : base(below) { }

    /// <inheritdoc/>
    public virtual int Id => Below?.Id ?? 0;

    /// <inheritdoc/>
    public virtual ConstructionOrder RequestOf(AiPlayer player) => Below?.RequestOf(player) ?? None;

    /// <inheritdoc/>
    public virtual void Placed(AiPlayer player, MapPos pos) => Below?.Placed(player, pos);

    /// <inheritdoc/>
    public virtual void Finished(AiPlayer player, bool couldNotAfford) => Below?.Finished(player, couldNotAfford);

    // the request of an owner with nothing below: none
    static readonly ConstructionOrder None = new();
}

/// <summary>
/// 4: <see cref="ForesterConstruction"/> (<c>ConstructionSystem</c>'s module; IOrderOwner face S 007ea750).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Forester)]
public class CoreGameForesterOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 4;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Construction.Forester.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Construction.Forester.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Construction.Forester.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 7: <see cref="ShipConstruction"/> (IOrderOwner face S 007ea7d8).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Ships)]
public class CoreGameShipOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 7;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Construction.Ships.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Construction.Ships.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Construction.Ships.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 8: <see cref="ConstructionHunter"/>.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Hunter)]
public class CoreGameHunterOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 8;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Construction.Hunter.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Construction.Hunter.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Construction.Hunter.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 2: <see cref="Needs.NeedsConstruction"/>.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Needs)]
public class CoreGameNeedsOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 2;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.NeedsConstruction.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.NeedsConstruction.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.NeedsConstruction.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 1: <see cref="CellDepotCreation"/> (IOrderOwner face S 007ea58c).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Depots)]
public class CoreGameDepotOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 1;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Cells.DepotCreation.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Cells.DepotCreation.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Cells.DepotCreation.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 6: <see cref="CellClearing"/> (IOrderOwner face S 007ea510).
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Clearing)]
public class CoreGameClearingOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 6;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Cells.Clearing.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Cells.Clearing.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Cells.Clearing.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 3: <see cref="Expansion.MilitaryBuildingCreation"/>.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.MilitaryBuildings)]
public class CoreGameMilitaryBuildingOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 3;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Military.MilitaryCreation.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Military.MilitaryCreation.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Military.MilitaryCreation.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 5: <see cref="Military.CatapultConstruction"/>.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Catapults)]
public class CoreGameCatapultOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 5;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Military.Catapults.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Military.Catapults.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Military.Catapults.OnOrderFinished(couldNotAfford);
}

/// <summary>
/// 9: <see cref="Military.CasernPlacement"/>.
/// </summary>
[ModApi(Since = "0.4"), SlotImplementation(AiOrderOwnerNames.Casern)]
public class CoreGameCasernOrders : AiOrderOwner
{
    /// <inheritdoc/>
    public override int Id => 9;

    /// <inheritdoc/>
    public override ConstructionOrder RequestOf(AiPlayer player) => player.Military.Casern.Request;

    /// <inheritdoc/>
    public override void Placed(AiPlayer player, MapPos pos) => player.Military.Casern.OnPlaced(pos);

    /// <inheritdoc/>
    public override void Finished(AiPlayer player, bool couldNotAfford) => player.Military.Casern.OnOrderFinished(couldNotAfford);
}
