using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    /// <summary>
    /// A cell's pattern bits made again as a pattern of <paramref name="flags"/> gives them (<see cref="GridBitPasses.RefreshPatternBits(MapPos, PatternDef)"/>:
    /// building, mining and ship ground and blocked, a changed bit emptying the ground resource as the original's pass does), the cell kept
    /// for undo. The map editor uses it when a texture of the map's own gets other ground flags (docs/remake/map-editor.md §4.4): the cells
    /// that have it are given the new flags' bits before the map is written, since the registry has the old ones until the map is opened
    /// again.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void RefreshPatternBits(MapPos c, PatternDef flags)
    {
        Require();
        if (!Map.InMap(c)) return;
        CaptureCell(c);
        Bits.RefreshPatternBits(c, flags);
    }
}
