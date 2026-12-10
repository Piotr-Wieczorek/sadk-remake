using Core.Game.Entities;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// Spawn points for the map editor's undo (<see cref="IEditObjectKind"/>): taken off as <c>LogicSpawnSystem::RemoveSpawnAt</c>
/// S 0052ce80 does (<see cref="SpawnPointSystem.DetachSpawn"/>) and put back as the same object at its slot
/// (<see cref="SpawnPointSystem.ReattachSpawn"/>). The map editor registers it while it is loaded
/// (<see cref="EditObjectKinds.Register"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SpawnPointEditKind : IEditObjectKind
{
    sealed record Token(SpawnPoint Spawn, int Index);

    public EntityKind Kind => EntityKind.SpawnPoint;

    public object? Capture(World world, EntityId id)
    {
        var system = world.System<SpawnPointSystem>();
        var spawns = system.Spawns;
        for (int i = 0; i < spawns.Count; i++)
            if (spawns[i].Id == id) return new Token(spawns[i], i);
        return null;
    }

    public void Detach(World world, object token) => world.System<SpawnPointSystem>().DetachSpawn(((Token)token).Spawn);

    public void Reattach(World world, object token)
    {
        var t = (Token)token;
        world.System<SpawnPointSystem>().ReattachSpawn(t.Spawn, t.Index);
    }
}
