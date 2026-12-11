using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── The map's water look (map-editor.md §3, Edit, Water shader; MapInfo +0x1cc, map-format.md §4.2) ──────────────

    /// <summary>
    /// The map's water preset: the index of a <c>graphics.xml &lt;WaterProperty&gt;</c> (MapInfo <c>+0x1cc</c>), which the
    /// original reads only to draw the water (<c>S2CG::CMapRenderer::InitForMap</c> S 006883e0 →
    /// <c>WorldRenderer::SetWaterPreset</c> S 006a66e0, which takes preset 0 for an index out of range). Presentation only.
    /// </summary>
    public int WaterPreset => Map.Info.WaterPreset;

    /// <summary>
    /// Sets the map's water preset inside the open edit (one undo step with the edit). The original's editor has no way to set
    /// it; the index is stored as given, as the map file holds any. False when it does not change.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetWaterPreset(int preset)
    {
        Require();
        int before = Map.Info.WaterPreset;
        if (before == preset) return false;
        var change = new WaterPresetChange(Map.Info, before, preset);
        change.Redo(World);
        Note(change);
        return true;
    }

    sealed class WaterPresetChange(Map.MapInfoState info, int before, int after) : IEditChange
    {
        public void Undo(World world) => info.SetWaterPreset(before);

        public void Redo(World world) => info.SetWaterPreset(after);
    }
}
