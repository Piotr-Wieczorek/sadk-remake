using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.ReadModel.Queries;

/// <summary>
/// A points-only street planner (<c>logic::StreetPlanner</c> over an <c>NNet::StreetConstructorPoints</c>) as the street placement
/// mode runs two of them: its path, type, whether its construction is active, its state (1 no route, 2 committed, 3 extended) and
/// the reference street (points +0x28/+0x2c).
/// </summary>
[ModApi]
public sealed class PointsPlanner
{
    public List<MapPos> Path = new();
    public StreetType Type = StreetType.Land;
    public bool Active;
    public int State;
    public EntityId Reference = EntityId.None;

    /// <summary>
    /// <c>StreetPlanner::CancelConstruction</c>: the points cleared, inactive.
    /// </summary>
    public void Cancel()
    {
        Path = new List<MapPos>();
        Active = false;
    }

    /// <summary>
    /// <c>StreetPlanner::BuildStreet(player, start, mode)</c>: the construction from the start cell, of the mode's type.
    /// </summary>
    public void Build(MapPos start, StreetType type)
    {
        Path = new List<MapPos> { start };
        Type = type;
        Active = true;
    }

    /// <summary>
    /// The planner as a question or an answer carries it.
    /// </summary>
    public PlannerState Save() => new(Path.ToArray(), Type, Active, State, Reference);

    /// <summary>
    /// Takes the state <paramref name="s"/> holds.
    /// </summary>
    public void Load(PlannerState s)
    {
        Path = new List<MapPos>(s.Path);
        Type = s.Type;
        Active = s.Active;
        State = s.State;
        Reference = s.Reference;
    }
}

/// <summary>
/// A <see cref="PointsPlanner"/>'s state as plain data.
/// </summary>
[ModApi]
public sealed record PlannerState(MapPos[] Path, StreetType Type, bool Active, int State, EntityId Reference)
{
    public static PlannerState Empty { get; } = new([], StreetType.Land, false, 0, EntityId.None);

    public bool Equals(PlannerState? other) => other is not null && Type == other.Type && Active == other.Active && State == other.State
        && Reference == other.Reference && Path.AsSpan().SequenceEqual(other.Path);

    public override int GetHashCode() => HashCode.Combine(Type, Active, State, Reference, Path.Length);
}

/// <summary>
/// The street placement's planning (<c>nGame::StreetBuildMode</c>, game-commands.md §3.4): the original's searches over the pure
/// street queries (<see cref="IStreetNetQueries"/>), with the mode's waypoints. The placement mode of the interface asks them as
/// one-shot queries (<see cref="StreetPlan"/>) of the thread that holds the world; its tests run them over their own queries.
/// </summary>
[ModApi]
public static class StreetPlanning
{
    /// <summary>
    /// <c>CanComplete</c> S 00668770 of a planner: it has a plan that ends on a flag or on a street a flag may split.
    /// </summary>
    public static bool CanComplete(IStreetNetQueries queries, int player, PointsPlanner p) =>
        p.Active && queries.CanCompleteStreet(player, p.Type, p.Path);

    /// <summary>
    /// <c>StreetBuildMode::PlanSegment</c> S 0078b220 [known]. Without the full search: 4 when the plan can already be completed,
    /// else the plan extended to the cell (<see cref="ExtendTo"/>), 1 when that found no route, else 0. The full search (from the
    /// first waypoint): a water street (mode 2) is a candidate when the player's own flag at the start may take one
    /// (<c>IsPlayerUnlinkedShoreFlagAt</c> S 0052daa0) and <c>CanStreetStepTo(start, cell, player, null, ref)</c> S 0052f5c0 holds;
    /// a land street (mode 0) when <c>CanStreetPassCell(cell, player, 0, ref)</c> S 0052fb10 holds; with both, both are planned
    /// and the land street wins only when its path is shorter (unsigned, a water plan without a route counting as 0xffffffff);
    /// with neither → 1. The chosen mode is planned; when it finds no route and it was water, land is tried from the first
    /// waypoint without the pass test; 0 planned, 1 no route.
    /// </summary>
    public static int PlanSegment(IStreetNetQueries queries, int player, IReadOnlyList<MapPos> waypoints, PointsPlanner p, MapPos target,
                                  bool full, EntityId reference, List<MapPos> cells)
    {
        if (!full)
        {
            if (CanComplete(queries, player, p)) return 4;
            ExtendTo(queries, player, p, target, cells);
            return p.State == 1 ? 1 : 0;
        }
        var start = waypoints[0];
        int mode = 4;
        if (queries.IsPlayerUnlinkedShoreFlagAt(player, start) && queries.CanStreetStepTo(start, target, player, reference)) mode = 2;
        if (queries.CanStreetPassCell(target, player, StreetType.Land, reference))
        {
            if (mode != 2) mode = 0;
            else
            {
                p.Build(start, StreetType.Water);
                ExtendTo(queries, player, p, target, cells);
                uint water = p.State != 1 ? (uint)p.Path.Count : uint.MaxValue;
                p.Cancel();
                p.Build(start, StreetType.Land);
                ExtendTo(queries, player, p, target, cells);
                if (p.State != 1 && (uint)p.Path.Count < water) mode = 0;
                p.Cancel();
            }
        }
        if (mode == 4) return 1;
        p.Build(start, mode == 2 ? StreetType.Water : StreetType.Land);
        ExtendTo(queries, player, p, target, cells);
        if (p.State != 1) return 0;
        p.Cancel();
        if (mode == 2)
        {
            p.Build(start, StreetType.Land);
            ExtendTo(queries, player, p, target, cells);
            if (p.State != 1) return 0;
            p.Cancel();
        }
        return 1;
    }

    /// <summary>
    /// <c>StreetPlanner::ExtendTo</c> S 00663bf0 on a points-only planner: a cell on the path cuts it back there
    /// (<c>CommitPathTo</c>, state 2); otherwise the search from the path's end (crossing the reference street), the route
    /// appended (state 3) or no route (state 1, the path kept).
    /// </summary>
    public static void ExtendTo(IStreetNetQueries queries, int player, PointsPlanner p, MapPos cell, List<MapPos> cells)
    {
        var path = p.Path;
        int at = path.IndexOf(cell);
        if (at >= 0)
        {
            path.RemoveRange(at + 1, path.Count - at - 1);
            p.State = 2;
            return;
        }
        if (path.Count == 0 || !queries.PreviewStreet(player, p.Type, path, cell, cells, p.Reference))
        {
            p.State = 1;
            return;
        }
        // the route's first cell is the path's last (StreetConstructor::AddPoints skips it, S 006688d0)
        for (int i = 1; i < cells.Count; i++) path.Add(cells[i]);
        p.State = 3;
    }

    /// <summary>
    /// <c>StreetBuildMode::RebuildPath(points, planner, refPlanner)</c> S 0078b510 [known]: the planner's construction cancelled;
    /// the reference street is the player's street under construction while its planner's construction is active
    /// (<see cref="IStreetNetQueries.ConstructionStreetOf"/>); then the full search from the first waypoint to waypoint 1, 2, …
    /// until one is planned (<see cref="PlanSegment"/> ≠ 1), then every later waypoint added by <see cref="ExtendTo"/> while the
    /// plan cannot be completed.
    /// </summary>
    public static void RebuildPath(IStreetNetQueries queries, int player, IReadOnlyList<MapPos> waypoints, PointsPlanner p, List<MapPos> cells)
    {
        p.Cancel();
        var reference = queries.ConstructionStreetOf(player);
        p.Reference = reference;
        int i = 0, n = waypoints.Count;
        int r;
        do
        {
            i++;
            if (i == n) break;
            r = PlanSegment(queries, player, waypoints, p, waypoints[i], true, reference, cells);
        }
        while (r == 1);
        if (i == n) return;
        while (true)
        {
            i++;
            if (i == n) break;
            if (!CanComplete(queries, player, p)) ExtendTo(queries, player, p, waypoints[i], cells);
        }
    }
}

/// <summary>
/// What a <see cref="StreetPlan"/> asks: a click's segment, the hovered cell's plan, the accepted plan re-planned after a street
/// command.
/// </summary>
[ModApi]
public enum StreetPlanStep
{
    /// <summary><c>HandleClick</c> S 0078bed0: the segment to the cell on the accepted plan (<see cref="StreetPlanning.PlanSegment"/>,
    /// the full search for the first segment).</summary>
    Click,

    /// <summary><c>UpdatePreview</c> S 0078bbe0: the plan through the waypoints (the hovered cell last) planned from scratch.</summary>
    Hover,

    /// <summary><c>OnPlannerCommand</c> S 0078be80: whether the player's planner still builds a valid street, and then the
    /// accepted plan re-planned from the waypoints.</summary>
    Rebuild,
}

/// <summary>
/// One step of the street placement's planning (docs/remake/sim-boundary.md §4.4), a one-shot query: the player, the waypoints,
/// the accepted plan (<c>planner0</c>) and, for a click, the cell.
/// </summary>
[ModApi]
public sealed record StreetPlan(int Player, StreetPlanStep Step, MapPos[] Waypoints, PlannerState Planner, MapPos Cell) : IWorldQuery<StreetPlanAnswer>
{
    public StreetPlanAnswer Answer(IWorldView live) =>
        live.View<IStreetNetQueries>() is { } q ? Run(q) : new StreetPlanAnswer(1, Planner, false, false);

    /// <summary>
    /// The step over <paramref name="queries"/>.
    /// </summary>
    public StreetPlanAnswer Run(IStreetNetQueries queries)
    {
        var p = new PointsPlanner();
        var cells = new List<MapPos>();
        switch (Step)
        {
            case StreetPlanStep.Click:
            {
                p.Load(Planner);
                int r = StreetPlanning.PlanSegment(queries, Player, Waypoints, p, Cell, Waypoints.Length == 1, EntityId.None, cells);
                return new StreetPlanAnswer(r, p.Save(), StreetPlanning.CanComplete(queries, Player, p), true);
            }
            case StreetPlanStep.Hover:
                StreetPlanning.RebuildPath(queries, Player, Waypoints, p, cells);
                return new StreetPlanAnswer(0, p.Save(), false, true);
            default:
            {
                bool valid = queries.ConstructionStreetOf(Player).IsValid && queries.IsPlannerPathValid(Player);
                if (!valid) return new StreetPlanAnswer(0, Planner, false, false);
                StreetPlanning.RebuildPath(queries, Player, Waypoints, p, cells);
                return new StreetPlanAnswer(0, p.Save(), StreetPlanning.CanComplete(queries, Player, p), true);
            }
        }
    }

    public bool Equals(StreetPlan? other) => other is not null && Player == other.Player && Step == other.Step && Cell == other.Cell
        && Planner.Equals(other.Planner) && Waypoints.AsSpan().SequenceEqual(other.Waypoints);

    public override int GetHashCode() => HashCode.Combine(Player, Step, Cell, Waypoints.Length);
}

/// <summary>
/// The answer of a <see cref="StreetPlan"/>: the step's result (<see cref="StreetPlanning.PlanSegment"/>'s for a click), the
/// planner after it, whether the accepted plan can be completed (a click), whether the step holds (a rebuild: the player's
/// planner still builds a valid street).
/// </summary>
[ModApi]
public readonly record struct StreetPlanAnswer(int Result, PlannerState Planner, bool CanComplete, bool Valid);
