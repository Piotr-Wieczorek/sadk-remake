using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

public sealed partial class MapScriptSystem
{
    /// <summary>
    /// Lock maps 0 (building types) and 3 (job types) of the player entries (<see cref="PlayerLocks"/>), written by the map
    /// script's <c>menu.lock*</c> / <c>menu.unlock*</c> and by mods; not saved, not hashed; their changes announced in this world
    /// (<see cref="PlayerLockChanged"/>).
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public PlayerLocks Locks => locks ??= new PlayerLocks(this);

    PlayerLocks? locks;

    bool IMapScriptView.IsLocked(int player, int category, int id) => Locks.IsLocked(player, category, id);
}
