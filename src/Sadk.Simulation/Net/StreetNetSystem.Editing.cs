using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <remarks>
/// A building's entrance flag in the map editor's world (docs/remake/map-editor.md §5): taken off the map and put back, the same
/// object; remake additions. Such a flag has no streets, packages or harbour.
/// </remarks>
public sealed partial class StreetNetSystem
{
    /// <summary>
    /// Takes a flag off the map as its removal does (<see cref="DestroyFlag"/>), without touching what it holds.
    /// </summary>
    internal void DetachFlag(Flag flag)
    {
        var map = World.System<MapSystem>();
        flagsByPlayer[flag.Owner].Remove(flag);
        flagById[flag.Owner].Remove(flag.Id);
        flags.Remove(flag.Id);
        World.Emit(flag.Removed(RemoveReason.Detached));
        if (map.ObjectAt(flag.Cell, EntityKind.Flag) == flag.Id) map.ClearObject(flag.Cell, EntityKind.Flag);
    }

    /// <summary>
    /// Puts a flag back that <see cref="DetachFlag"/> took off.
    /// </summary>
    internal void ReattachFlag(Flag flag)
    {
        RegisterFlag(flag);
        World.Emit(flag.Added(AddReason.Reattached));
        World.System<MapSystem>().SetObject(flag.Cell, EntityKind.Flag, flag.Id);
    }

    /// <summary>
    /// Announces a flag anew, for a look that changed with its owner.
    /// </summary>
    internal void AnnounceAgain(Flag flag)
    {
        World.Emit(flag.Removed(RemoveReason.Reannounced));
        World.Emit(flag.Added(AddReason.Reannounced));
    }
}
