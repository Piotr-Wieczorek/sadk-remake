using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Rendering.Characters;
using Core.Game.Settlers;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Streets;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The figures' render logic that has no Godot in it: the step along a route spline (<c>CharacterMovement::StepAlongSpline</c>
/// S 006c4d90 with <c>RouteSpline::EvaluatePosAndTangent</c> S 006d7280 and the segment range of <c>SetPath</c>
/// S 006c5160), the inside flag (<c>UpdateInsideBuildingFlag</c> S 006c7590 and the class overrides), and the death sinks of
/// settlers (S 006c7640) and animals (S 006ce2c0).
/// </summary>
public sealed class CharacterLogicTests
{
    // four cells in a row along +x, one unit apart, flat
    static readonly MapPos[] Cells = { new(0, 0), new(1, 0), new(2, 0), new(3, 0) };

    static RouteSpline Straight()
    {
        var points = Cells.Select(c => new Vector3(c.X, 0, 0)).ToArray();
        return new RouteSpline(points, points.Select(_ => Vector3.Up).ToArray());
    }

    [Fact]
    public void ASplineGivesTheCellsAtTheEndsOfASegmentAndExtendsTheCurveBeyondThem()
    {
        var spline = Straight();
        // t = 0: the cell and its stored tangent; t = 1: the next cell and its tangent
        var (p0, t0) = spline.PositionAndTangent(1, 0f);
        Assert.Equal(new Vector3(1, 0, 0), p0);
        Assert.Equal(new Vector3(1, 0, 0), t0);
        var (p1, _) = spline.PositionAndTangent(1, 1f);
        Assert.Equal(new Vector3(2, 0, 0), p1);
        // in between on the line, the tangent along it
        var (mid, tm) = spline.PositionAndTangent(1, 0.5f);
        Assert.Equal(1.5f, mid.X, 4);
        Assert.Equal(1f, tm.X, 5);
        // past the end of the segment the Hermite curve goes on (a step's progress may pass 1), not clamped to the cell
        var (beyond, _) = spline.PositionAndTangent(1, 1.1f);
        Assert.True(beyond.X > 2f);
        // the last cell: its own position whatever t
        Assert.Equal(new Vector3(3, 0, 0), spline.PositionAndTangent(3, 0.5f).Position);
    }

    [Fact]
    public void AStepAlongTheSplineFollowsTheSegmentOfThePathIndexForwardAndBackward()
    {
        var spline = Straight();
        // forward: the path as the logic keeps it, reversed (target first): [c3, c2, c1, c0]; start c0 at segment 0, end c3
        var forwardCells = Cells.Reverse().ToArray();
        var forward = new WalkPath(forwardCells.Length, 2);
        var (start, end) = CharacterEvasion.SegmentRange(Cells, forwardCells);
        Assert.Equal((0u, 3u), (start, end));
        // the first step (index 2: the target c1) at progress 0.5: segment 0 − 2 − 2 + 4 = 0, half way from c0 to c1 (the
        // curve is symmetric there)
        var step = CharacterEvasion.SplineStep(spline, start, end, forward, 0.5f)!.Value;
        Assert.Equal(spline.PositionAndTangent(0, 0.5f).Position.X, step.Position.X, 5);
        // facing +x: the original's yaw of (1, 0, 0) is +π/2 (Math_YawFromDirection S 006eece0)
        Assert.Equal(MathF.PI / 2, step.Yaw, 4);
        // backward: the walk from c3 to c0; path [c0, c1, c2, c3]: start 3, end 0, so the segment is end + index at 1 − progress
        var backward = new WalkPath(Cells.Length, 2);
        (start, end) = CharacterEvasion.SegmentRange(Cells, Cells);
        Assert.Equal((3u, 0u), (start, end));
        step = CharacterEvasion.SplineStep(spline, start, end, backward, 0.25f)!.Value;
        // a quarter of the way from c3 to c2 on the curve (the Hermite point of segment 2 at 1 − 0.25)
        Assert.Equal(spline.PositionAndTangent(2, 0.75f).Position.X, step.Position.X, 5);
        Assert.InRange(step.Position.X, 2.5f, 3f);
        Assert.Equal(-MathF.PI / 2, step.Yaw, 4);
        // a segment beyond the spline (a path whose ends the spline lacks) is no spline step
        var otherCells = new[] { new MapPos(9, 9), new MapPos(8, 9) };
        var other = new WalkPath(otherCells.Length, 0);
        (start, end) = CharacterEvasion.SegmentRange(Cells, otherCells);
        Assert.Equal((4u, 4u), (start, end));
        Assert.Null(CharacterEvasion.SplineStep(spline, start, end, other, 0.5f));
    }

    [Fact]
    public void ThePathEndFlagHoldsInTheOuterHalvesOfTheFirstAndLastSegments()
    {
        // StepAlongSpline S 006c4d90 (+0x135, the carrier's boat): a spline of 4 cells has the segments 0..2
        Assert.True(CharacterEvasion.PathEnd(0, 0.2f, 4));
        Assert.False(CharacterEvasion.PathEnd(0, 0.5f, 4));
        Assert.False(CharacterEvasion.PathEnd(1, 0.9f, 4));
        Assert.False(CharacterEvasion.PathEnd(2, 0.5f, 4));
        Assert.True(CharacterEvasion.PathEnd(2, 0.7f, 4));
        // two cells: one segment, an end on both halves but the middle's lower bound
        Assert.True(CharacterEvasion.PathEnd(0, 0.6f, 2));
        Assert.False(CharacterEvasion.PathEnd(0, 0.5f, 2));
        // the swim types below the water level (CCharacter::UpdateLogic S 006909f0 step 6)
        Assert.Equal(3, AnimationChoice.MovementType(true, true));
        Assert.Equal(2, AnimationChoice.MovementType(false, true));
    }

    [Fact]
    public void TheDeathSinksStepByTheTicksSecondsInSinglePrecision()
    {
        // CharacterSettler::Update S 006c7640: 0.35 (the double 0x3FD6666660000000), AnimalMgr's animal 0.4 (0x3FD99999A0000000)
        Assert.Equal(-0.035f, SettlerFeed.NextDeathSink(0f, 0.1f), 6);
        Assert.Equal((float)(-0.035f - 0.1f * (double)0.35f), SettlerFeed.NextDeathSink(-0.035f, 0.1f));
        Assert.Equal(-0.04f, AnimalFeed.NextSink(0f, 0.1f), 6);
        Assert.Equal((float)(-0.04f - 0.1f * (double)0.4f), AnimalFeed.NextSink(-0.04f, 0.1f));
    }

    sealed class Doors : IBuildingEntrances
    {
        public (float Enter, float Leave)? EntranceDistances(long building) => building == 100 ? (0.3f, 0f) : null;
        public bool Door(long building) => true;
    }

    static RegistryEntry SettlerGood(SettlerType type) =>
        MatchKit.Registry.Entries(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: var t } && t == type);

    static TickRecord Record(int tick, SimEvent[] events, params MotionSample[] motion) => new(tick, false, events, null, tick, motion);

    static MotionSample Stand(long id, MapPos at, MotionFlags flags = MotionFlags.None) =>
        new(new EntityId(id), HexGrid.SampleVertex(at), HexGrid.SampleVertex(at), -1f, EntityId.None, 0, flags) { Cell = at };

    static MotionSample Walk(long id, MapPos from, MapPos to, float progress) =>
        new(new EntityId(id), HexGrid.SampleVertex(from), HexGrid.SampleVertex(to), progress, EntityId.None, 0, MotionFlags.None) { Cell = from };

    [Fact]
    public void AWorkerStandingOnItsWorkplacesEntranceIsInsideUntilItWalksOrTheBuildingGoes()
    {
        if (!MatchKit.Available) return;
        var passes = new EntrancePasses { Buildings = new Doors() };
        var entrance = new MapPos(10, 11);
        var outside = new MapPos(10, 12);
        var worker = new EntityId(1);
        passes.Apply(Record(-1, new SimEvent[]
        {
            new BuildingAdded(new EntityId(100), null, 0, new MapPos(10, 10), default, AddReason.Placed, null, entrance, 0, 0),
            new EntityAdded(worker, EntityKind.Settler, SettlerGood(SettlerType.Worker), 0, outside, HexGrid.SampleVertex(outside), AddReason.Placed),
            new WorkplaceChanged(worker, new EntityId(100)),
        }));
        // walking to work: the target is the workplace; while the step runs it is not inside
        passes.Apply(Record(1, new SimEvent[] { new EntityStateChanged(worker, 4), new SettlerPathChanged(worker) }, Walk(1, outside, entrance, 0.5f)));
        Assert.Equal(100, passes.TargetOf(1));
        Assert.False(passes.UpdateInside(1, 1));
        // standing on the entrance cell: inside (UpdateInsideBuildingFlag S 006c7590)
        passes.Apply(Record(2, Array.Empty<SimEvent>(), Stand(1, entrance)));
        Assert.True(passes.UpdateInside(1, 0));
        // a fine walk on clears it
        passes.Apply(Record(3, Array.Empty<SimEvent>(), Stand(1, entrance, MotionFlags.FineMode)));
        Assert.False(passes.UpdateInside(1, 0));
        passes.Apply(Record(4, Array.Empty<SimEvent>(), Stand(1, entrance)));
        Assert.True(passes.UpdateInside(1, 0));
        // the building goes: the target and the flag with it (CharacterSettler::OnBuildingRemoved S 006c7040)
        passes.Apply(Record(5, new SimEvent[] { new EntityRemoved(new EntityId(100), EntityKind.Building, null, 0, entrance, default, RemoveReason.Destroyed) }));
        Assert.Equal(-1, passes.TargetOf(1));
        Assert.False(passes.UpdateInside(1, 0));
    }

    [Fact]
    public void ACarrierIsNeverInsideAndASoldierAsksItsHomeBuilding()
    {
        if (!MatchKit.Available) return;
        var present = false;
        var passes = new EntrancePasses { Buildings = new Doors() };
        var entrance = new MapPos(10, 11);
        var outside = new MapPos(10, 12);
        var carrier = new EntityId(1);
        var soldier = new EntityId(2);
        passes.Apply(Record(-1, new SimEvent[]
        {
            new BuildingAdded(new EntityId(100), null, 0, new MapPos(10, 10), default, AddReason.Placed, null, entrance, 0, 0),
            new EntityAdded(carrier, EntityKind.Settler, SettlerGood(SettlerType.Carrier), 0, outside, HexGrid.SampleVertex(outside), AddReason.Placed),
            new EntityAdded(soldier, EntityKind.Settler, SettlerGood(SettlerType.Soldier), 0, outside, HexGrid.SampleVertex(outside), AddReason.Placed),
        }));
        // the carrier going home into the building, then standing on its entrance: never inside (CharacterCarrier S 006c8ee0)
        passes.Apply(Record(1, new SimEvent[] { new EntityStateChanged(carrier, 3), new SettlerPathChanged(carrier) }, Walk(1, outside, entrance, 0.5f)));
        Assert.Equal(100, passes.TargetOf(1));
        passes.Apply(Record(2, Array.Empty<SimEvent>(), Stand(1, entrance)));
        Assert.False(passes.UpdateInside(1, 0));
        // a soldier standing in type 0 takes IsPresentInBuilding even without a target (CharacterSoldier S 006c7b50) ...
        passes.Apply(Record(3, Array.Empty<SimEvent>(), Stand(2, outside)));
        Assert.False(passes.UpdateInside(2, 0, present));
        present = true;
        Assert.True(passes.UpdateInside(2, 0, present));
        // ... but not in another type while the flag is clear
        present = true;
        passes.Apply(Record(4, Array.Empty<SimEvent>(), Walk(2, outside, entrance, 0.2f)));
        Assert.False(passes.UpdateInside(2, 1, present));
    }

    [Heavy]
    [Fact]
    public void TheSettlersOfAMatchStepAlongTheSplinesOfTheirStreetsAndPaths()
    {
        if (!MatchKit.Available) return;
        // a site next to the castle with a land street from the castle's flag (as VillageMatchTests opens it): the carrier, the
        // builder and the settlers of the start walk streets and free paths
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Construction: { ConstructionTime: > 0 } c } d
            && d.Size == 7 && c.FrameCost.Count > 0 && c.Cost.Count > 0);
        var def = (BuildingDef)type.Definition;
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        MapPos cell = MapPos.None;
        foreach (var c in HexGrid.Spiral(castle.Cell, 7))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
            if (queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 3)
            {
                cell = c;
                break;
            }
        }
        Assert.False(cell.IsNone);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        // the preview's path starts at the castle's flag already (a street of a doubled cell would shift the segments, in
        // the original as here)
        var streetCells = path[0] == castleFlag.Cell ? path.ToList() : new[] { castleFlag.Cell }.Concat(path).ToList();
        Assert.NotNull(net.BuildStreet(0, streetCells, StreetType.Land));
        var streets = new Dictionary<long, IReadOnlyList<MapPos>>();
        var settlers = world.System<SettlerSystem>();
        var map = world.Map!;
        int streetSteps = 0, freeSteps = 0;
        var motion = new List<MotionSample>();
        for (int tick = 0; tick < 2500; tick++)
        {
            foreach (var e in world.TakeEvents())
                if (e is StreetAdded a) streets[a.Id.Value] = a.Path.ToArray();
                else if (e is EntityRemoved r && r.Kind == EntityKind.Street) streets.Remove(r.Id.Value);
            motion.Clear();
            world.CollectMotion(motion);
            foreach (var m in motion)
            {
                if (settlers.ById(m.Id) is not { } s) continue;
                if (!m.Moving || (m.Flags & MotionFlags.FineMode) != 0 || m.From == m.To) continue;
                // the sample's rough path (its count, index and ends) is the live route's
                var route = world.View<ISettlerWorkView>()!.RouteOf(s.Id)!.Value;
                Assert.Equal((route.Cells.Count, route.Index), (m.PathCount, m.PathIndex));
                Assert.Equal((route.Cells[^1], route.Cells[0]), (m.PathStart, m.PathTarget));
                var walk = new WalkPath(m.PathCount, m.PathIndex);
                IReadOnlyList<MapPos> cells;
                if (m.Street.IsValid)
                {
                    // the street in object layer 2 at the step's cell, else at its target cell (GetStreetAtEitherPos S 00665160)
                    var id = map.ObjectAt(HexGrid.CellOfVertex(m.From), CellLayer.Street);
                    if (!id.IsValid) id = map.ObjectAt(HexGrid.CellOfVertex(m.To), CellLayer.Street);
                    Assert.True(id.IsValid && streets.ContainsKey(id.Value), $"tick {world.Tick}: settler {s.Id} walks no drawn street");
                    cells = streets[id.Value];
                    streetSteps++;
                }
                else
                {
                    // a free walk has a spline of its own through its path's cells when there are more than two
                    if (route.Cells.Count <= 2) continue;
                    cells = route.Cells.ToArray();
                    freeSteps++;
                }
                var (start, end) = CharacterEvasion.SegmentRange(cells, m.PathStart, m.PathTarget);
                var (segment, _, sign) = CharacterEvasion.SplineSegment(start, end, walk, m.Progress);
                Assert.True(segment + 1 < (uint)cells.Count, $"tick {world.Tick}: settler {s.Id} segment {segment} of {cells.Count}");
                // the segment is the step: from its cell to its target cell, forward or backward
                var from = HexGrid.CellOfVertex(m.From);
                var to = HexGrid.CellOfVertex(m.To);
                var expected = sign > 0 ? (from, to) : (to, from);
                Assert.True(expected == (cells[(int)segment], cells[(int)segment + 1]),
                    $"tick {world.Tick}: settler {s.Id} ({s.GetType().Name}, street {m.Street}) step {from} -> {to} at {m.Progress}; spline "
                    + $"[{string.Join(" ", cells)}], path [{string.Join(" ", route.Cells)}] index {walk.Index}, range {start}..{end}, segment {segment}");
            }
            world.BeginTick();
            world.UpdateSystems();
        }
        Assert.True(streetSteps > 0, "no step on a street");
        Assert.True(freeSteps > 0, "no step of a free walk");
    }
}
