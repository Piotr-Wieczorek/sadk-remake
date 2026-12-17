using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A system of core.game's world (<see cref="SimSystem"/>) with the friendly forms of what a system does with it (the SDK
/// guide, "Friendly forms"): subscriptions that hand the handler the entity an event is about, resolved from the event's id
/// when the handler runs (<see cref="World.On{T}"/>: right after the system that emitted it). The events stay plain records for
/// the presentation; only the simulation's handlers get the objects. Derive a mod's system from it instead of
/// <see cref="SimSystem"/> and subscribe in <see cref="SimSystem.Start"/>.
/// <code><![CDATA[
/// [SimSystem("mymod.watch", After = "core.game.village", Before = "core.game.village.remakestate")]
/// public sealed class Watch : GameSystem
/// {
///     public override void Start(MatchSetup setup) => OnBuildingCompleted(b => { if (b.Is("woodcutter")) ... });
/// }
/// ]]></code>
/// </summary>
[ModApi]
public abstract class GameSystem : SimSystem
{
    /// <summary>
    /// The world's village.
    /// </summary>
    protected VillageSystem Village => World.System<VillageSystem>();

    /// <summary>
    /// A building was placed in play (<see cref="BuildingAdded"/> with <see cref="AddReason.Placed"/>: a place command, a
    /// script, a computer player); not a loaded one, a type change or an ownership change.
    /// </summary>
    protected void OnBuildingPlaced(Action<Building> handler) => On<BuildingAdded>(e =>
    {
        if (e.Reason == AddReason.Placed && Village.ById(e.Id) is { } b) handler(b);
    });

    /// <summary>
    /// A building's type was replaced in place (<see cref="BuildingAdded"/> with <see cref="AddReason.TypeChanged"/>: an
    /// upgrade's completion, <see cref="Building.ChangeType(RegistryEntry)"/>), with its new type.
    /// </summary>
    protected void OnBuildingTypeChanged(Action<Building> handler) => On<BuildingAdded>(e =>
    {
        if (e.Reason == AddReason.TypeChanged && Village.ById(e.Id) is { } b) handler(b);
    });

    /// <summary>
    /// A building's construction completed (<see cref="BuildingCompleted"/>).
    /// </summary>
    protected void OnBuildingCompleted(Action<Building> handler) => On<BuildingCompleted>(e =>
    {
        if (Village.ById(e.Id) is { } b) handler(b);
    });

    /// <summary>
    /// A building went away (<see cref="BuildingRemoved"/>, every reason but a type change, after which it is still there,
    /// and the map editor's <see cref="RemoveReason.Detached"/> and <see cref="RemoveReason.Reannounced"/>, after which the
    /// same building comes back): the handler gets the event, as the building no longer exists when it runs. A handler that
    /// wants those too listens to <see cref="BuildingRemoved"/> itself.
    /// </summary>
    protected void OnBuildingRemoved(Action<BuildingRemoved> handler) => On<BuildingRemoved>(e =>
    {
        if (e.Reason is not (RemoveReason.TypeChanged or RemoveReason.Detached or RemoveReason.Reannounced)) handler(e);
    });

    /// <summary>
    /// A ship built at a shipyard is finished (<see cref="Navy.ShipCompleted"/>); the handler gets the ship.
    /// </summary>
    protected void OnShipCompleted(Action<Navy.Ship> handler) => On<Navy.ShipCompleted>(e =>
    {
        if (World.System<Navy.NavySystem>().ShipById(e.Ship) is { } ship) handler(ship);
    });

    /// <summary>
    /// A sacrifice started (<see cref="SacrificeState"/> <c>Started</c>, its costs delivered); the handler gets the running
    /// sacrifice. For an effect of the sacrifice's own, name it in the definition (<see cref="Sacrifices.ISacrificeEffect"/>).
    /// </summary>
    protected void OnSacrificeStarted(Action<Sacrifices.RunningSacrifice> handler) => On<SacrificeState>(e =>
    {
        if (e.State == SacrificeStateKind.Started && World.System<Sacrifices.SacrificeSystem>().FindRunning(e.Sacrifice) is { } s) handler(s);
    });

    /// <summary>
    /// A sacrifice ended (<see cref="SacrificeState"/> <c>Removed</c>: expired, aborted or its building lost); the handler gets
    /// the event, as the sacrifice is gone by then.
    /// </summary>
    protected void OnSacrificeEnded(Action<SacrificeState> handler) => On<SacrificeState>(e =>
    {
        if (e.State == SacrificeStateKind.Removed) handler(e);
    });

    /// <summary>
    /// A settler was made in play (<see cref="EntityAdded"/> of a settler with <see cref="AddReason.Spawned"/>: the village's
    /// orders, a script, a mod's <see cref="Settlers.SettlerExtensions.SpawnSettler(World, RegistryEntry, int, MapPos, bool)"/>);
    /// not a loaded one. The handler gets the settler, before its first update.
    /// </summary>
    protected void OnSettlerSpawned(Action<Settlers.Settler> handler) => On<EntityAdded>(e =>
    {
        if (e.Kind == EntityKind.Settler && e.Reason == AddReason.Spawned && World.System<Settlers.SettlerSystem>().ById(e.Id) is { } s) handler(s);
    });

    /// <summary>
    /// A settler went away (<see cref="EntityRemoved"/> of a settler: it entered a depot, died or was removed); the handler gets
    /// the event, as the settler no longer exists when it runs.
    /// </summary>
    protected void OnSettlerRemoved(Action<EntityRemoved> handler) => On<EntityRemoved>(e =>
    {
        if (e.Kind == EntityKind.Settler) handler(e);
    });
}
