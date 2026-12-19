using Core.Game.Entities;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Logic;

public static partial class LogicBase
{
    /// <summary>
    /// The base game's operations (map-editor.md §3.7, Operations).
    /// </summary>
    public static IEnumerable<LogicOperationType> Operations() =>
    [
        new(Prefix + "modifyheight", T("do.modifyheight"), 100,
            [LogicParam.Choice("op", T("param.op"), "add", ("add", T("op.add")), ("subtract", T("op.subtract")),
                 ("multiply", T("op.multiply")), ("divide", T("op.divide")), ("flip", T("op.flip"))),
             LogicParam.Number("value", T("param.value"), -100000, 100000, 500, 0.01),
             LogicParam.Flag("water", T("param.aroundwater"), true)],
            (s, _) => new ModifyHeight(s.Get("op", "add"), s.Float("value", 500), s.Bool("water", true))),
        new(Prefix + "setheight", T("do.setheight"), 200,
            [LogicParam.Number("value", T("param.value"), -100000, 100000, 0, 10), LogicParam.Flag("water", T("param.relative"))],
            (s, _) => new SetHeight(s.Int("value"), s.Bool("water"))),
        new(Prefix + "clampheight", T("do.clampheight"), 300,
            [LogicParam.Number("min", T("param.min"), -100000, 100000, -7500, 10), LogicParam.Number("max", T("param.max"), -100000, 100000, 100000, 10),
             LogicParam.Flag("water", T("param.relative"))],
            (s, _) => new ClampHeight(s.Int("min", -7500), s.Int("max", 100000), s.Bool("water"))),
        new(Prefix + "smoothheight", T("do.smoothheight"), 400,
            [LogicParam.Number("strength", T("param.strength"), 0, 1, 0.3, 0.05)],
            (s, _) => new SmoothHeight(s.Float("strength", 0.3f))),
        new(Prefix + "noiseheight", T("do.noiseheight"), 500,
            [LogicParam.Number("amount", T("param.amount"), 0, 100000, 500, 10), LogicParam.Number("scale", T("param.scale"), 1, 1000, 8)],
            (s, c) => new NoiseHeight(s.Int("amount", 500), s.Float("scale", 8), c.Salt)),
        new(Prefix + "removeobject", T("do.removeobject"), 600,
            [LogicParam.Entries("objects", T("param.objects"), c => c.ObjectOptions())],
            (s, c) => new RemoveObject(c.Catalog.Objects(s.List("objects")))),
        new(Prefix + "setobject", T("do.setobject"), 700,
            [LogicParam.Entries("objects", T("param.objects"), c => c.ObjectOptions()),
             LogicParam.Number("spread", T("param.spread"), 0, 8, 0)],
            (s, c) => new SetObject(c.Catalog.Objects(s.List("objects")).Placeable(c.Catalog.Registry), s.Int("spread"), c.Salt)),
        new(Prefix + "replaceobject", T("do.replaceobject"), 800,
            [LogicParam.Entries("from", T("param.from"), c => c.ObjectOptions()), LogicParam.Entries("to", T("param.to"), c => c.ObjectOptions())],
            (s, c) => new ReplaceObject(c.Catalog.Objects(s.List("from")), c.Catalog.Objects(s.List("to")).Placeable(c.Catalog.Registry), c.Salt)),
        TurnOperation(),
        new(Prefix + "settexture", T("do.settexture"), 900,
            [LogicParam.Entries("textures", T("param.textures"), Textures)],
            (s, c) => new SetTexture(s.List("textures").Select(k => c.Catalog.Registry.TryGet(BaseKinds.Pattern, k, out var e) ? e.Id : int.MinValue)
                .Where(i => i != int.MinValue).ToArray(), c.Salt)),
        new(Prefix + "setresource", T("do.setresource"), 1000,
            [LogicParam.Choice("good", T("param.good"), c => new[] { new LogicOption("", T("any")) }.Concat(Resources(c)), "fish"),
             LogicParam.Choice("mode", T("param.mode"), "set", ("set", T("res.set")), ("add", T("res.add")), ("take", T("res.take")),
                 ("clear", T("res.clear")), ("retype", T("res.retype"))),
             LogicParam.Number("min", T("param.min"), 0, 1000, 1), LogicParam.Number("max", T("param.max"), 0, 1000, 7)],
            (s, c) => new SetResource(GoodId(c.Catalog.Registry, s.Get("good")), s.Get("mode", "set"), s.Int("min", 1), s.Int("max", 7), c.Salt))
            { Grid = LogicGrid.Cells },
        new(Prefix + "select", T("do.select"), 1100, [], (_, _) => new Select()),
    ];

    // a height operation writes every vertex of the place (LogicRun.HeightVertices)
    abstract class HeightOperation : ILogicOperation
    {
        public bool WritesHeightsOnly => true;

        public bool Run(LogicRun run, LogicPlace place)
        {
            bool changed = false;
            foreach (var v in run.HeightVertices(place))
            {
                int h = run.Map.HeightAt(v), now = Height(run, v, h);
                if (now == h) continue;
                run.Edit.SetHeight(v, now);
                changed = true;
            }
            return changed;
        }

        protected abstract int Height(LogicRun run, FinePos v, int h);
    }

    /// <summary>
    /// Modify height: add or subtract a value; multiply or divide by it; or flip. With "around the water surface" set (the
    /// default), multiply, divide and flip work on the distance from the water surface, which lies half a unit below the water
    /// level <c>W</c>: a vertex is water where its height is below <c>W</c> (grid bit 0x4, <c>RefreshBit2FromElevation</c>
    /// S 0067b390, map-resources.md §3.3), so the lowest land is <c>W</c> and the highest water <c>W − 1</c>.
    /// <list type="bullet">
    /// <item>flip: <c>2W − 1 − h</c>, which swaps land and water exactly (<c>W</c> ↔ <c>W − 1</c>, <c>W + 1</c> ↔ <c>W − 2</c>);
    /// flipped twice, a height is what it was;</item>
    /// <item>multiply, divide: the distance <c>d</c> from the surface (<c>h − W + ½</c> on land, <c>W − ½ − h</c> under water)
    /// times or by the value, rounded to the nearest height on the same side (half away from the surface); land stays land and
    /// water stays water, the multiplier 1 changes nothing; a value of 0 or below changes nothing;</item>
    /// </list>
    /// With it off, multiply and divide work on the height itself, truncated toward zero (a division by 0 changes nothing), and
    /// flip mirrors around the value (<c>2v − h</c>). Add and subtract ignore it.
    /// </summary>
    sealed class ModifyHeight(string op, float value, bool aroundWater) : HeightOperation
    {
        protected override int Height(LogicRun run, FinePos v, int h) => op switch
        {
            // the five of map-editor.md §3.7's table; a mod adds another as an operation of its own
            "subtract" => h - (int)value,
            "multiply" when aroundWater => AroundSurface(h, run.Map.WaterLevel, value),
            "divide" when aroundWater => value <= 0 ? h : AroundSurface(h, run.Map.WaterLevel, 1 / (double)value),
            "multiply" => (int)(h * (double)value),
            "divide" => value == 0 ? h : (int)(h / (double)value),
            "flip" => aroundWater ? 2 * run.Map.WaterLevel - 1 - h : 2 * (int)value - h,
            _ => h + (int)value,
        };

        /// <summary>
        /// The height <paramref name="h"/> with its distance from the water surface (half a unit below the water level
        /// <paramref name="level"/>) times <paramref name="factor"/>, on the side of the surface it was on.
        /// </summary>
        static int AroundSurface(int h, int level, double factor)
        {
            if (!(factor > 0)) return h;
            bool land = h >= level;
            // k: the whole steps from the surface's nearest height on this side (0 for W and W − 1); the distance is k + ½
            long k = land ? (long)h - level : (long)level - 1 - h;
            double scaled = Math.Round((k + 0.5) * factor - 0.5, MidpointRounding.AwayFromZero);
            long k2 = (long)Math.Clamp(scaled, 0, int.MaxValue / 2);
            return (int)Math.Clamp(land ? level + k2 : level - 1 - k2, int.MinValue / 2, int.MaxValue / 2);
        }
    }

    sealed class SetHeight(int value, bool relative) : HeightOperation
    {
        protected override int Height(LogicRun run, FinePos v, int h) => relative ? run.Map.WaterLevel + value : value;
    }

    /// <summary>
    /// Clamp height: to a lowest and a highest value (DnG's "-7500 truncate"), absolute or relative to the water level.
    /// </summary>
    sealed class ClampHeight(int min, int max, bool relative) : HeightOperation
    {
        protected override int Height(LogicRun run, FinePos v, int h)
        {
            int off = relative ? run.Map.WaterLevel : 0;
            return Math.Clamp(h, min + off, Math.Max(min, max) + off);
        }
    }

    /// <summary>
    /// Smooth height: towards the mean of the six neighbouring vertices by a strength, <c>trunc(h + (mean − h) · s)</c> as the
    /// original's smoothing brush computes it (<c>SmoothElevationBrush</c> S 00601c00, map-editor-devtools.md §3.5), the mean taken
    /// over the in-grid neighbours as the map was before the run (where the brush reads the heights it has already written).
    /// </summary>
    sealed class SmoothHeight(float strength) : HeightOperation
    {
        protected override int Height(LogicRun run, FinePos v, int h)
        {
            long sum = 0;
            int n = 0;
            for (int dir = 0; dir < 6; dir++)
            {
                var nb = HexGrid.Step(v, dir);
                if (!run.Map.InVertexGrid(nb)) continue;
                sum += run.Before.HeightAt(nb);
                n++;
            }
            if (n == 0) return h;
            float mean = sum / (float)n;
            return (int)(h + (mean - h) * strength);
        }
    }

    sealed class NoiseHeight(int amount, float scale, int salt) : HeightOperation
    {
        protected override int Height(LogicRun run, FinePos v, int h)
        {
            var at = LogicPlace.OfVertex(v, run.Map.Width, run.Map.Height);
            return h + (int)((LogicNoise.At(run.Seed ^ salt, at, scale) * 2 - 1) * amount);
        }
    }

    /// <summary>
    /// Remove object: the objects on the place the list names (every object when it names none).
    /// </summary>
    sealed class RemoveObject(ObjectFilter filter) : ILogicOperation
    {
        readonly List<LogicObject> found = new();

        public bool Run(LogicRun run, LogicPlace place)
        {
            found.Clear();
            run.Live.ObjectsAt(place, found);
            bool changed = false;
            foreach (var o in found)
            {
                if (!filter.IsEmpty && !filter.Matches(o)) continue;
                if (!o.Kind.Remove(run.Edit, o)) continue;
                run.Touched(o.Cell, o.Vertex);
                changed = true;
            }
            return changed;
        }
    }

    /// <summary>
    /// Set object: an object of one of the named types (a whole kind names all its types), one drawn from the seed, where the
    /// game's rule lets it stand. A vertex kind on the logical grid goes to the cell's sample vertex moved up to <c>spread</c> steps
    /// in a drawn direction, as the original's Forest and Stones tools put their small doodads (<c>MapEditor_PlaceRandomDepositSetA</c>
    /// S 00601750: <c>rand() % 2</c> steps in direction <c>rand() % 6</c>; the spread there is 1).
    /// </summary>
    sealed class SetObject(List<(LogicObjectKind Kind, RegistryEntry Type)> types, int spread, int salt) : ILogicOperation
    {
        public bool Run(LogicRun run, LogicPlace place)
        {
            if (types.Count == 0) return false;
            var (kind, type) = types[run.Draw(salt, place, types.Count)];
            if (Target(run, place, kind) is not { } at) return false;
            var vertex = at.Vertex;
            if (kind.Grid == LogicGrid.Vertices && place.Grid == LogicGrid.Cells && spread > 0)
                vertex = HexGrid.Step(vertex, run.Draw(salt + 2, place, 6), run.Draw(salt + 1, place, spread + 1));
            if (!run.Map.InVertexGrid(vertex) || !kind.Place(run.Edit, type, at.Cell, vertex)) return false;
            run.Touched(at.Cell, vertex);
            run.Touched(HexGrid.NearestCell(vertex, run.Map.Width, run.Map.Height), vertex);
            return true;
        }
    }

    /// <summary>
    /// Replace object: each object on the place that <c>from</c> names taken away and one of the types <c>to</c> names (drawn from
    /// the seed) put in its place by the game's rule, turned as the old one; where the new one may not stand, the old type is put back (Swap objects for
    /// the collected places only).
    /// </summary>
    sealed class ReplaceObject(ObjectFilter from, List<(LogicObjectKind Kind, RegistryEntry Type)> to, int salt) : ILogicOperation
    {
        readonly List<LogicObject> found = new();

        public bool Run(LogicRun run, LogicPlace place)
        {
            if (from.IsEmpty) return false;
            found.Clear();
            run.Live.ObjectsAt(place, found);
            bool changed = false;
            foreach (var o in found)
            {
                if (!from.Matches(o)) continue;
                var pick = to.Count > 0 ? to[run.Draw(salt, place, to.Count)] : default;
                if (to.Count > 0 && pick.Kind == o.Kind && pick.Type == o.Type) continue;
                var direction = run.Edit.DirectionOf(o.Id);
                if (!o.Kind.Remove(run.Edit, o)) continue;
                run.Touched(o.Cell, o.Vertex);
                if (to.Count == 0)
                {
                    changed = true;
                    continue;
                }
                var vertex = pick.Kind.Grid == LogicGrid.Vertices ? o.Vertex : o.Cell.SampleVertex;
                if (pick.Kind.Place(run.Edit, pick.Type, o.Cell, vertex))
                {
                    changed = true;
                    TakeDirection(run, direction, pick.Kind, pick.Type, o.Cell, vertex);
                }
                else if (o.Kind.Place(run.Edit, o.Type, o.Cell, o.Vertex)) TakeDirection(run, direction, o.Kind, o.Type, o.Cell, o.Vertex);
                run.Touched(o.Cell, vertex);
            }
            return changed;
        }
    }

    /// <summary>
    /// Set ground texture: one of the named textures (drawn from the seed) through <c>MapModifier::SetCellPattern</c> S 00674360
    /// (<see cref="Core.Game.Editing.MapEditing.SetPattern"/>): the cell's flags follow it and a flag that changes empties its ground
    /// resource (§3.6).
    /// </summary>
    sealed class SetTexture(int[] patterns, int salt) : ILogicOperation
    {
        public bool Run(LogicRun run, LogicPlace place)
        {
            if (patterns.Length == 0) return false;
            int p = patterns[run.Draw(salt, place, patterns.Length)];
            if (run.Map.PatternAt(place.Cell) == p) return false;
            run.Edit.SetPattern(place.Cell, p);
            return true;
        }
    }

    /// <summary>
    /// Set resource, by its mode:
    /// <list type="bullet">
    /// <item><c>set</c>: the cell emptied, then the good with an amount drawn between the two values where the cell may hold it
    /// (<c>CanHoldResourceAt</c>): the original's Create Fish (<c>MapEditor_Tool_ReseedResourceOnFlaggedCells</c> S 006020e0: every
    /// unit consumed through <c>ConsumeAnyResourceAtCell</c> S 00674e70, then <c>AddResourceAtCell(fish, rand() % 7 + 1)</c>
    /// S 006745e0). [original-bug] S 006020e0: an unlimited resource (amount 1000) never runs out under
    /// <c>ConsumeAnyResourceAtCell</c>, which reports "some left" for it, so the original's loop never ends on such a water cell;
    /// the remake empties the cell at once;</item>
    /// <item><c>add</c>: <c>AddResourceAtCell</c> S 006745e0 (only where the cell may hold the good, a cell of the good up to 7) with
    /// the drawn amount;</item>
    /// <item><c>take</c>: the drawn number of units taken (<c>ConsumeResourceAtCell</c> S 00674650);</item>
    /// <item><c>clear</c>: the cell emptied where it holds the good (any good when none is named);</item>
    /// <item><c>retype</c>: the cell's resource becomes the good with its amount, where the cell may hold it (Swap objects).</item>
    /// </list>
    /// </summary>
    sealed class SetResource(int? good, string mode, int min, int max, int salt) : ILogicOperation
    {
        public bool Run(LogicRun run, LogicPlace place)
        {
            var c = place.Cell;
            var before = run.Map.ResourceAt(c);
            int n = min >= max ? min : min + run.Draw(salt, place, max - min + 1);
            switch (mode)
            {
                // the five modes of the dialog; a mod adds another as an operation of its own
                case "add":
                    if (good is { } ga) run.Edit.AddResource(c, ga, n);
                    break;
                case "take":
                    if (before.Type != -1 && (good is null || good == before.Type))
                        for (int i = 0; i < n && run.Map.ResourceAt(c).Type != -1; i++) run.Edit.ConsumeResource(c, before.Type);
                    break;
                case "clear":
                    if (before.Type != -1 && (good is null || good == before.Type)) run.Edit.SetResource(c, new CellResource(0, -1));
                    break;
                case "retype":
                    if (good is { } gr && before.Type != -1 && before.Type != gr && run.Map.CanHoldResourceAt(c, gr))
                        run.Edit.SetResource(c, new CellResource(before.Amount, gr));
                    break;
                default:
                    run.Edit.SetResource(c, new CellResource(0, -1));
                    if (good is { } gs && n > 0 && run.Map.CanHoldResourceAt(c, gs)) run.Edit.SetResource(c, new CellResource(n, gs));
                    break;
            }
            return run.Map.ResourceAt(c) != before;
        }
    }

    /// <summary>
    /// Select: the place's cell added to the editor's selection after Apply, for the other tools (copy, mirror, resize).
    /// </summary>
    sealed class Select : ILogicOperation
    {
        public bool Run(LogicRun run, LogicPlace place)
        {
            if (run.Selects) run.Selected.Add(place.Cell);
            return true;
        }
    }

    /// <summary>
    /// The base game's kinds of objects (map-editor.md §3.6): trees and stones (deposits of <c>wood</c> and <c>stone</c>, as the
    /// original's Trees and Stones tools list them, S 00608160 modes 2, 3), the other deposits, blocking and non-blocking doodads,
    /// animals, animal caves and the other spawn points.
    /// </summary>
    public static IEnumerable<LogicObjectKind> Kinds() =>
    [
        new DepositLogicKind(Prefix + "trees", T("kind.trees"), 100, ["wood"], []),
        new DepositLogicKind(Prefix + "stones", T("kind.stones"), 200, ["stone"], []),
        new DepositLogicKind(Prefix + "deposits", T("kind.deposits"), 300, [], ["wood", "stone"]),
        new DoodadLogicKind(Prefix + "blockingdoodads", T("kind.blockingdoodads"), 400, true),
        new DoodadLogicKind(Prefix + "doodads", T("kind.doodads"), 500, false),
        new AnimalLogicKind(Prefix + "animals", T("kind.animals"), 600),
        new SpawnLogicKind(Prefix + "caves", T("kind.caves"), 700, true),
        new SpawnLogicKind(Prefix + "spawns", T("kind.spawns"), 800, false),
    ];
}
