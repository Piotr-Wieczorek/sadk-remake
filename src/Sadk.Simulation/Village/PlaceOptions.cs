using Sadk.Engine;

namespace Core.Game.Village;

/// <summary>
/// How <see cref="VillageSystem.PlaceBuilding(Player, Sadk.Engine.Registry.RegistryEntry, Sadk.Engine.MapPos, in PlaceOptions)"/>
/// places a building: the branches of <c>NVillage::System::PlaceBuilding</c> S 0055a090 and <c>Building::ctor_Place</c>
/// S 0055d980 that the original chooses by its batch-editing state (<c>NLogic::Edit</c>) and the remake's set-up mode. The
/// default (<see cref="Play"/>) places as a match does: a construction site, materials requested, the territory once the
/// building is occupied.
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct PlaceOptions
{
    /// <summary>
    /// The original's batch-editing branch (the editor's and the map scripts' placement): the building complete at once, its
    /// territory activated without the occupancy test, its worker inside, a depot's initial stock or a territory building's
    /// first soldier (<see cref="VillageSystem.PlaceBuilding(Player, Sadk.Engine.Registry.RegistryEntry, Sadk.Engine.MapPos, in PlaceOptions)"/>'s
    /// remarks). A building is placed so as well when its owner's god mode says so (<see cref="IVillageBatchEditing"/>).
    /// </summary>
    public bool BatchEditing { get; init; }

    /// <summary>
    /// The territory the building takes is not announced as taken from anybody (no <c>TerritoryChanged</c> notification of
    /// <c>MapSystem.AddTerritorySource</c>): the map's own buildings at a new game's start, which take land from nobody.
    /// </summary>
    public bool QuietTerritory { get; init; }

    /// <summary>
    /// The ground stays as it lies: neither the building's plot nor its flag's cell is levelled (the map's own buildings, on
    /// the ground the map has).
    /// </summary>
    public bool KeepGround { get; init; }

    /// <summary>
    /// The map editor's world (set-up mode, docs/remake/map-editor.md §5): batch editing's completion and land without
    /// anything of a match (no worker, soldier or initial stock, no productivity statistic, no border contacts or sight), its
    /// flag placed as the editor places one.
    /// </summary>
    public bool SetUp { get; init; }

    /// <summary>As a match places: a construction site (the default).</summary>
    public static PlaceOptions Play => default;

    /// <summary>A building of the map at a new game's start: batch editing, its land taken quietly, on the ground as it lies.</summary>
    public static PlaceOptions MapStart => new() { BatchEditing = true, QuietTerritory = true, KeepGround = true };

    /// <summary>
    /// A building of the map editor's world; <paramref name="keepGround"/> leaves the ground as it lies (a map's own building,
    /// or the editor's placement without levelling).
    /// </summary>
    public static PlaceOptions ForSetUp(bool keepGround) => new() { BatchEditing = true, SetUp = true, KeepGround = keepGround };
}
