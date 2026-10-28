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
    /// A building went away (<see cref="BuildingRemoved"/>, every reason but a type change, after which it is still there):
    /// the handler gets the event, as the building no longer exists when it runs.
    /// </summary>
    protected void OnBuildingRemoved(Action<BuildingRemoved> handler) => On<BuildingRemoved>(e =>
    {
        if (e.Reason != RemoveReason.TypeChanged) handler(e);
    });
}
