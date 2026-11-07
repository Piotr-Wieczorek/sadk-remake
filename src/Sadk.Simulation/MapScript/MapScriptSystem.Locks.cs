using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

public sealed partial class MapScriptSystem
{
    /// <summary>
    /// Lock maps 0 (building types) and 3 (job types) of the player entries (<see cref="PlayerLocks"/>), written by the map
    /// script's <c>menu.lock*</c> / <c>menu.unlock*</c>; not saved, not hashed.
    /// </summary>
    public PlayerLocks Locks { get; } = new();

    bool IMapScriptView.IsLocked(int player, int category, int id) => Locks.IsLocked(player, category, id);
}
