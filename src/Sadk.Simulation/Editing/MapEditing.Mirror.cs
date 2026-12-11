using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    /// <summary>
    /// The start positions replaced by a new list in player order (map-editor.md §3.4, Mirror map: one start position per copy,
    /// numbered by the players table), one change of the open edit; the slots keep their colours. The remake's own: the original
    /// editor only appends and erases (<c>MapInfo::AddStartPosition</c> S 005294c0, <c>RemoveStartPosition</c> S 005294d0). False
    /// when nothing changes, a cell lies outside the map or a cell is in the list twice.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetStartPositions(IReadOnlyList<MapPos> starts)
    {
        Require();
        if (starts.SequenceEqual(StartPositions) || starts.Any(c => !Map.InMap(c)) || starts.Distinct().Count() != starts.Count)
            return false;
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), starts.ToArray(), Colours(), Colours()));
        return true;
    }
}
