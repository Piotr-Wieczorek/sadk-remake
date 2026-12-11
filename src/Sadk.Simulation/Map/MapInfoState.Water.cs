namespace Core.Game.Map;

public sealed partial class MapInfoState
{
    /// <summary>
    /// Set-up mode's write of the water preset (<c>+0x1cc</c>; the map editor's Edit, Water shader, docs/remake/map-editor.md §3).
    /// </summary>
    internal void SetWaterPreset(int preset) => WaterPreset = preset;
}
