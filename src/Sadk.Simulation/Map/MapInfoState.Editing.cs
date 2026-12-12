using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// The map editor's changes of the map info (docs/remake/map-editor.md §4.3, Start positions): remake additions for a world in
/// set-up mode (<see cref="Editing.MapEditing"/>); a match never calls them.
/// </remarks>
public sealed partial class MapInfoState
{
    /// <summary>
    /// The start positions replaced (<c>+0x04</c>, start position i is player slot i's).
    /// </summary>
    internal void SetStartPositions(IReadOnlyList<MapPos> starts) => StartPositions = starts.ToArray();

    /// <summary>
    /// A slot of the player setup replaced (<c>+0x48..+0xe8</c>: its kind, tribe, colour, team, computer level and name).
    /// </summary>
    internal void SetSlot(int index, MatchSlot slot) => slots[index] = slot;

    /// <summary>
    /// A tribe's starting goods replaced (<c>+0x1f8</c>); null takes the tribe's list away.
    /// </summary>
    internal void SetInitialGoods(int tribe, IReadOnlyList<(int Good, int Amount)>? goods)
    {
        if (goods is null) InitialGoods.Remove(tribe);
        else InitialGoods[tribe] = goods;
    }

    /// <summary>
    /// A tribe's sacrifices replaced (<c>+0x204</c>); null takes the tribe's list away.
    /// </summary>
    internal void SetSacrifices(int tribe, IReadOnlyList<int>? sacrifices)
    {
        if (sacrifices is null) Sacrifices.Remove(tribe);
        else Sacrifices[tribe] = sacrifices;
    }
}
