using Core.Game.Entities;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The friendly forms of core.game's settler and animal operations on the objects they act on (the SDK guide, "Friendly
/// forms"); each calls the operation it names and adds nothing.
/// </summary>
[ModApi]
public static class SettlerExtensions
{
    /// <summary>
    /// The settler with the id (<see cref="SettlerSystem.ById"/>), or null.
    /// </summary>
    public static Settler? Settler(this World world, EntityId id) => world.System<SettlerSystem>().ById(id);

    /// <summary>
    /// A new settler of the profession <paramref name="good"/> for <paramref name="player"/> on <paramref name="cell"/>
    /// (<see cref="SettlerSystem.CreateSettler"/>, <c>NSettlers::System::CreateSettler</c> S 00656500): made by the good's
    /// settler class, announced, and with <paramref name="leaveBuilding"/> walking out of the building it stands in (a
    /// constructor and a specialist always do). Null for a good of no settler type.
    /// </summary>
    public static Settler? SpawnSettler(this World world, RegistryEntry good, int player, MapPos cell, bool leaveBuilding = true) =>
        world.System<SettlerSystem>().CreateSettler(player, cell, good, leaveBuilding);

    /// <summary>
    /// A new settler of the profession <paramref name="good"/> for the building's owner at its entrance, as the village sends
    /// one out of a building's stock (<c>OrderSystem</c>'s spawn, S 00656500 through <c>Workers</c>): it leaves the building
    /// first when its class does (<see cref="SettlerSystem.LeavesBuilding"/>: a carrier and a soldier stand at the door).
    /// </summary>
    public static Settler? SpawnSettler(this Building building, RegistryEntry good)
    {
        var settlers = building.Village.World.System<SettlerSystem>();
        return settlers.CreateSettler(building.Owner, building.Entrance, good, settlers.LeavesBuilding(good));
    }

    /// <summary>
    /// The settler erased at once, announced as removed (<see cref="SettlerSystem.RemoveSettler"/>, <c>System::RemoveSettler</c>
    /// S 00654c20: a street torn up, workers released); false when it is no longer in its list.
    /// </summary>
    public static bool Remove(this Settler settler) => settler.System.RemoveSettler(settler);

    /// <summary>
    /// The settler loses its job and goes home to the owner's nearest depot (barracks for a soldier), where it enters and is
    /// gone (<see cref="Settlers.Settler.StopAndSetState3"/>, <c>Settler::StopAndSetState3</c> S 00656740); one that finds none
    /// dies on the way.
    /// </summary>
    public static void SendHome(this Settler settler) => settler.StopAndSetState3();

    /// <summary>
    /// The figure walks to <paramref name="cell"/> (<see cref="Npc.SetMoveTargetCell"/>, <c>se_moveNPCTo</c> S 0065df90).
    /// </summary>
    public static void MoveTo(this Npc npc, MapPos cell) => npc.SetMoveTargetCell(cell);

    /// <summary>
    /// A new animal of <paramref name="type"/> on <paramref name="cell"/> (<see cref="ResourceSystem.SpawnAnimal"/>, S 00540f40);
    /// with <paramref name="walking"/> it steps off at once, as from a spawn point or a breeder
    /// (<see cref="ResourceSystem.SpawnAnimalWalking"/>).
    /// </summary>
    public static Animal SpawnAnimal(this World world, RegistryEntry type, MapPos cell, bool walking = false) =>
        walking ? world.System<ResourceSystem>().SpawnAnimalWalking(type, cell) : world.System<ResourceSystem>().SpawnAnimal(type, cell);

    /// <summary>
    /// The animal dies as by a hunter's shot (<see cref="ResourceSystem.Kill"/>, <c>Animal::SetState5</c> S 00541b00): it lies
    /// dead for its type's time and can be picked up; nothing for one dead or dying already.
    /// </summary>
    public static void Kill(this Animal animal, World world) => world.System<ResourceSystem>().Kill(animal);
}
