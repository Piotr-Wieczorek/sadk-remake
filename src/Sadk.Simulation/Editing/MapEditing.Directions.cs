using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── The objects' directions (map-editor.md §3.7, "Turn object"; the remake's own, MapDirections) ─────────────────

    /// <summary>
    /// Whether the map may give its objects directions; off for a map in the Original format, whose file has no place for them:
    /// <see cref="Turn"/> then only takes them away.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool CanTurn { get; set; } = true;

    /// <summary>
    /// The direction the map gives an object, in degrees (<see cref="MapEntity.Direction"/>), or null.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int? DirectionOf(EntityId id) => World.TryGet<MapEntity>(id, out var e) ? e.Direction : null;

    /// <summary>
    /// Gives an object a direction (<see cref="MapDirections.Turn"/>) or, with null, leaves it to the game again; false when nothing
    /// changed, its kind has none (<see cref="MapDirections.Holds"/>) or the map keeps none (<see cref="CanTurn"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool Turn(EntityId id, int? degrees)
    {
        var r = Require();
        if (degrees is not null && !CanTurn || !World.TryGet<MapEntity>(id, out var e) || !MapDirections.Holds(e.Kind)) return false;
        var from = e.Direction;
        if (!World.System<MapDirections>().Turn(e, degrees)) return false;
        // turned step by step (a wheel), one change
        if (r.Steps.Count > 0 && r.Steps[^1] is EditRecord.ChangeStep { Change: TurnChange last } && last.Id == id)
        {
            last.To = e.Direction;
            if (last.To == last.From) r.Steps.RemoveAt(r.Steps.Count - 1);
        }
        else Note(new TurnChange(id, from, e.Direction));
        return true;
    }

    /// <summary>
    /// The direction downhill at a vertex, in degrees: against the mean slope of the ground within a cell's width; null where it is
    /// even.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int? DownhillAt(FinePos v)
    {
        if (!Map.InVertexGrid(v)) return null;
        int here = Map.HeightAt(v);
        double x = 0, y = 0;
        for (int dir = 0; dir < HexGrid.Directions; dir++)
            for (int steps = 1; steps <= 4; steps++)
            {
                var n = HexGrid.Step(v, dir, steps);
                if (!Map.InVertexGrid(n)) continue;
                // the way there in columns, the odd rows half a column to the right
                double wx = n.X - v.X + 0.5 * ((n.Y & 1) - (v.Y & 1)), wy = (n.Y - v.Y) * RowHeight;
                int rise = Map.HeightAt(n) - here;
                x += rise * wx;
                y += rise * wy;
            }
        return Math.Abs(x) + Math.Abs(y) < 1e-6 ? null : MapDirections.Towards(-x, -y);
    }

    // a row's height in columns of the vertex grid
    static readonly double RowHeight = Math.Sqrt(3) / 2;

    sealed class TurnChange(EntityId id, int? from, int? to) : IEditChange
    {
        public EntityId Id => id;
        public int? From => from;
        public int? To { get; set; } = to;

        public void Undo(World world) => Set(world, From);

        public void Redo(World world) => Set(world, To);

        void Set(World world, int? degrees)
        {
            if (world.TryGet<MapEntity>(id, out var e)) world.System<MapDirections>().Turn(e, degrees);
        }
    }
}
