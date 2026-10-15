using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The settler list loop (settlers-jobs.md §3.1 "When a new settler is first updated", §3.3, §4) and the flood-fill
/// template (map-resources.md §3.13).
/// </summary>
public sealed class SchedulerAndFloodFillTests
{
    sealed class Listed(string name, List<string> log) : IListedSettler
    {
        public int State { get; set; } = 1;
        public int Updates { get; private set; }
        public Action? OnUpdate { get; set; }
        public string Name => name;

        public void Update()
        {
            Updates++;
            log.Add(name);
            OnUpdate?.Invoke();
        }
    }

    [Fact]
    public void ListsRunInTheOriginalsOrderAndNewSettlersFollowTheCreationTickRule()
    {
        var log = new List<string>();
        var lists = new SettlerLists<Listed>();
        var worker = new Listed("worker", log);
        var lateWorker = new Listed("late worker", log);
        var carrier = new Listed("carrier", log);
        var soldier = new Listed("soldier", log);
        var npc = new Listed("npc", log);
        lists.Add(SettlerTypes.Npc, npc);
        lists.Add(SettlerTypes.Worker, worker);
        lists.Add(SettlerTypes.Specialist, new Listed("specialist", log));
        lists.Add(SettlerTypes.Constructor, new Listed("constructor", log));
        lists.Add(SettlerTypes.Soldier, new Listed("first soldier", log));
        // during the worker list's loop the worker creates a worker (same list), a carrier (a later list) and a soldier
        // (an earlier list)
        worker.OnUpdate = () =>
        {
            lists.Add(SettlerTypes.Worker, lateWorker);
            lists.Add(SettlerTypes.Carrier, carrier);
            lists.Add(SettlerTypes.Soldier, soldier);
            worker.OnUpdate = null;
        };
        lists.Update();
        Assert.Equal(new[] { "first soldier", "constructor", "worker", "specialist", "carrier", "npc" }, log);
        Assert.Equal((0, 1, 0), (lateWorker.Updates, carrier.Updates, soldier.Updates));
        log.Clear();
        lists.Update();
        Assert.Equal(new[] { "first soldier", "soldier", "constructor", "worker", "late worker", "specialist", "carrier", "npc" }, log);
    }

    [Fact]
    public void EnteredAndDeadSettlersAreErasedWithoutSkippingTheNext()
    {
        var log = new List<string>();
        var lists = new SettlerLists<Listed>();
        var a = new Listed("a", log) { State = 2 };
        var b = new Listed("b", log) { State = 6 };
        var c = new Listed("c", log);
        foreach (var s in new[] { a, b, c }) lists.Add(SettlerTypes.Carrier, s);
        var entered = new List<string>();
        var removed = new List<string>();
        lists.Update(s => entered.Add(s.Name), s => removed.Add(s.Name));
        Assert.Equal(new[] { "a" }, entered);
        Assert.Equal(new[] { "a", "b" }, removed);
        Assert.Equal(new[] { "c" }, log);
        Assert.Equal(new[] { c }, lists[SettlerTypes.Carrier]);
    }

    sealed class Recorder(IHexGrid grid, GridCell center, int radius, Func<GridCell, bool>? stopAt = null) : IFloodFillPredicate
    {
        public readonly List<GridCell> Visited = new();
        public readonly List<(GridCell, GridCell)> Expansions = new();
        public Func<GridCell, GridCell, bool>? Extra { get; set; }

        public bool CanExpand(GridCell from, GridCell to)
        {
            Expansions.Add((from, to));
            return grid.Distance(center, to) <= radius && (Extra?.Invoke(from, to) ?? true);
        }

        public bool Visit(GridCell cell)
        {
            Visited.Add(cell);
            return stopAt?.Invoke(cell) ?? false;
        }
    }

    [Fact]
    public void TheFloodFillVisitsNeighboursSouthEastFirst()
    {
        var w = new KernelWorld(width: 10, height: 9);
        var fill = new FloodFill(w.Grid);
        var c = new GridCell(5, 4);
        var r = new Recorder(w.Grid, c, 1);
        Assert.False(fill.Run(c, r));
        // SE, E, NE, NW, W, SW: one step in direction 4, then one in each of 0..5
        Assert.Equal(new[] { c, new GridCell(5, 5), new GridCell(6, 4), new GridCell(5, 3), new GridCell(4, 3), new GridCell(4, 4), new GridCell(4, 5) },
            r.Visited);
        Assert.Equal(new[] { w.Grid.Step(c, 5), w.Grid.Step(c, 0), w.Grid.Step(c, 1), w.Grid.Step(c, 2), w.Grid.Step(c, 3), w.Grid.Step(c, 4) },
            r.Visited.Skip(1));
        // a larger fill visits every cell within the radius once, in breadth-first order
        var r2 = new Recorder(w.Grid, c, 3);
        fill.Run(c, r2);
        Assert.Equal(37, r2.Visited.Count);
        Assert.Equal(r2.Visited.Count, r2.Visited.Distinct().Count());
        Assert.Equal(r2.Visited.Select(v => w.Grid.Distance(c, v)).OrderBy(d => d), r2.Visited.Select(v => w.Grid.Distance(c, v)));
    }

    [Fact]
    public void TheFloodFillStopsAtTheFirstVisitThatSaysSoAndRetestsRejectedCells()
    {
        var w = new KernelWorld(width: 10, height: 9);
        var fill = new FloodFill(w.Grid);
        var c = new GridCell(5, 4);
        var target = new GridCell(6, 4);
        var r = new Recorder(w.Grid, c, 2, cell => cell == target);
        Assert.True(fill.Run(c, r));
        Assert.Equal(target, r.Visited[^1]);
        // a cell rejected by CanExpand is not marked: it is asked again from another neighbour
        var east = w.Grid.Step(c, 0);
        var r2 = new Recorder(w.Grid, c, 2) { Extra = (from, to) => !(from == c && to == east) };
        fill.Run(c, r2);
        Assert.True(r2.Expansions.Count(e => e.Item2 == east) >= 2);
        Assert.Contains(east, r2.Visited);
        // a start the predicate refuses: nothing visited
        var r3 = new Recorder(w.Grid, new GridCell(0, 0), -1);
        Assert.False(fill.Run(new GridCell(0, 0), r3));
        Assert.Empty(r3.Visited);
    }
}
