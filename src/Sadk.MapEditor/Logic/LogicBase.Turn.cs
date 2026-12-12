using Core.Game.Map;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Logic;

public static partial class LogicBase
{
    /// <summary>
    /// Turn object (map-editor.md §3.7): the objects on the place that the list names (every object when it names none) get a
    /// direction of their own (<see cref="MapDirections"/>): one angle, one drawn from the seed between two, or downhill with the
    /// angle added; or they lose it, and the game turns them again.
    /// </summary>
    static LogicOperationType TurnOperation() => new(Prefix + "turnobject", T("do.turnobject"), 850,
        [LogicParam.Entries("objects", T("param.objects"), c => c.ObjectOptions()),
         LogicParam.Choice("how", T("param.how"), "set", ("set", T("turn.set")), ("random", T("turn.random")),
             ("down", T("turn.down")), ("game", T("turn.game"))),
         LogicParam.Number("angle", T("param.angle"), 0, 359, 0, 5),
         LogicParam.Number("min", T("param.min"), 0, 359, 0, 5), LogicParam.Number("max", T("param.max"), 0, 359, 359, 5)],
        (s, c) => new TurnObject(c.Catalog.Objects(s.List("objects")), s.Get("how", "set"), s.Int("angle"), s.Int("min"), s.Int("max", 359), c.Salt));

    sealed class TurnObject(ObjectFilter filter, string how, int angle, int min, int max, int salt) : ILogicOperation
    {
        readonly List<LogicObject> found = new();

        public bool Run(LogicRun run, LogicPlace place)
        {
            found.Clear();
            run.Live.ObjectsAt(place, found);
            bool changed = false;
            for (int i = 0; i < found.Count; i++)
            {
                var o = found[i];
                if (!filter.IsEmpty && !filter.Matches(o)) continue;
                int? direction = how switch
                {
                    // from the first angle clockwise to the second, over 0° when the second is the smaller
                    "random" => min + run.Draw(salt + i, place, MapDirections.Wrap(max - min) + 1),
                    // even ground has no way down: the object stays as it is
                    "down" => run.Edit.DownhillAt(o.Vertex) is { } down ? down + angle : run.Edit.DirectionOf(o.Id),
                    "game" => null,
                    _ => angle,
                };
                changed |= run.Edit.Turn(o.Id, direction);
            }
            return changed;
        }
    }

    // the object just put in another's place takes its direction
    static void TakeDirection(LogicRun run, int? direction, LogicObjectKind kind, RegistryEntry type, MapPos cell, FinePos vertex)
    {
        if (direction is null) return;
        var here = new List<LogicObject>();
        kind.Collect(run.Edit, new GridRect(cell.X, cell.Y, cell.X, cell.Y), here);
        foreach (var o in here)
            if (o.Type == type && (kind.Grid == LogicGrid.Cells || o.Vertex == vertex) && run.Edit.DirectionOf(o.Id) is null) run.Edit.Turn(o.Id, direction);
    }
}
