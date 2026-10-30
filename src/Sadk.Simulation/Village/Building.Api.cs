using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// What a mod asks of a building and does with it, on the building itself (the SDK guide, "Friendly forms"): each member is
/// the friendly form of an operation of the village (<see cref="VillageSystem"/>), which it calls.
/// </summary>
public sealed partial class Building
{
    /// <summary>
    /// The village that holds the building (set where the village makes one: a placement, a load, an ownership change).
    /// </summary>
    public VillageSystem Village { get; internal init; } = null!;

    /// <summary>
    /// Whether the building's type is the entry of <paramref name="key"/> (<c>b.Is("woodcutter")</c>).
    /// </summary>
    [ModApi]
    public bool Is(string key) => Type?.Key == key;

    /// <summary>
    /// Whether the building's type is <paramref name="type"/>.
    /// </summary>
    [ModApi]
    public bool Is(BuildingDef type) => Type is { } t && t.Definition == type;

    /// <summary>
    /// <see cref="VillageSystem.ChangeType"/> (<c>Building::SetType</c> S 0055c110 as an upgrade's completion runs it): the
    /// building's type replaced in place by <paramref name="type"/>, a definition of the building kind.
    /// </summary>
    [ModApi]
    public void ChangeType(BuildingDef type) =>
        ChangeType(type.Entry ?? throw new ArgumentException($"{type.GetType().Name} is no registry entry's definition", nameof(type)));

    /// <summary>
    /// <see cref="VillageSystem.ChangeType"/> with the type's registry entry.
    /// </summary>
    [ModApi]
    public void ChangeType(RegistryEntry type) => Village.ChangeType(this, type);
}
