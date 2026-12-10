using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// What the shaping modes keep for an open editor while another mode is chosen (<see cref="EditorContext.Shaping"/>): the copy in
/// hand and the kept copies (Copy), the waypoints the routes were shaped through (Routes), whether the continents follow the edits.
/// Never saved with the map.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ShapingState
{
    /// <summary>
    /// The copy in hand (Copy: the first click copies, the further clicks put it down), or null.
    /// </summary>
    public MapCopy? Copy { get; set; }

    /// <summary>
    /// What the copies put down (Copy and Rotate share it).
    /// </summary>
    public PasteOptions Paste { get; } = new();

    /// <summary>
    /// The kept copies (<see cref="KeptCopies"/>), read when Copy is first chosen; null before.
    /// </summary>
    public List<MapCopy>? Kept { get; set; }

    /// <summary>
    /// The original's paste presets (<see cref="PastePresets"/>), read when Copy is first chosen; null before.
    /// </summary>
    public List<PasteOptions>? Presets { get; set; }

    /// <summary>
    /// The waypoints a route was shaped through (Routes), by the route's id, in the order the route passes them.
    /// </summary>
    public Dictionary<EntityId, List<MapPos>> Waypoints { get; } = new();

    /// <summary>
    /// Whether an edit since the continents were last computed may have changed them (the harbours' and routes' rules read them,
    /// map-format.md §6.4). True when the map is opened: its stored continents need not match its grid (a map's continents are
    /// taken as stored, map-format.md §4.11), and the rules read them as the save will write them.
    /// </summary>
    public bool ContinentsStale { get; set; } = true;

    /// <summary>
    /// The continents computed again when an edit may have changed them (<see cref="MapSystem.RebuildContinents"/>, as the save
    /// does, map-editor-devtools.md §3.9); derived values, kept by no edit.
    /// </summary>
    public void EnsureContinents(MapSystem map)
    {
        if (!ContinentsStale) return;
        ContinentsStale = false;
        map.RebuildContinents();
    }
}
