using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── Named points (map-editor.md §4.2; the remake's own, MapPoints) ───────────────────────────────────────────────

    /// <summary>
    /// The map's named points. Read them here; change them with <see cref="AddPoint"/>, <see cref="MovePoint"/>,
    /// <see cref="RenamePoint"/> and <see cref="RemovePoint"/>.
    /// </summary>
    [ModApi(Since = "0.3")]
    public MapPoints Points => World.System<MapPoints>();

    /// <summary>
    /// A new point, the last of the list; false when the name is none or taken or the cell lies outside the map.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool AddPoint(string name, MapPos cell)
    {
        Require();
        if (!MapPoints.IsName(name) || Points.IndexOf(name) >= 0 || !Map.InMap(cell)) return false;
        Apply(new PointChange(Points.All.Count, null, new MapPoint(name, cell)));
        return true;
    }

    /// <summary>
    /// The point of the name on another cell; false when there is none, it is there already or the cell lies outside the map.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool MovePoint(string name, MapPos cell) =>
        Map.InMap(cell) && ChangePoint(name, p => p with { Cell = cell });

    /// <summary>
    /// The point of the name under another one; false when there is none, or the new name is none or taken.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool RenamePoint(string name, string to) =>
        MapPoints.IsName(to) && Points.IndexOf(to) < 0 && ChangePoint(name, p => p with { Name = to });

    /// <summary>
    /// The point of the name taken away; false when there is none.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool RemovePoint(string name) => ChangePoint(name, _ => null);

    bool ChangePoint(string name, Func<MapPoint, MapPoint?> change)
    {
        Require();
        int i = Points.IndexOf(name);
        if (i < 0 || change(Points.All[i]) is var to && to == Points.All[i]) return false;
        Apply(new PointChange(i, Points.All[i], to));
        return true;
    }

    /// <summary>
    /// A point made (no <paramref name="From"/>), changed or taken away (no <paramref name="To"/>) at its place in the list.
    /// </summary>
    sealed record PointChange(int Index, MapPoint? From, MapPoint? To) : IEditChange
    {
        public void Undo(World world) => world.System<MapPoints>().Set(Index, To, From);

        public void Redo(World world) => world.System<MapPoints>().Set(Index, From, To);
    }
}
