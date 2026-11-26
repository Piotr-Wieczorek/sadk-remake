using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What a click in street placement did (<c>StreetBuildMode::HandleClick</c> S 0078bed0): 0 the cell became a waypoint, 1
/// refused, 2 the last waypoint was clicked again, 3 the start was clicked.
/// </summary>
public enum StreetClick
{
    Accepted = 0,
    Refused = 1,
    LastWaypoint = 2,
    Start = 3,
}

/// <summary>
/// The street preview to draw: the shorter of the two planned paths as a street (<see cref="Street"/>, drawn like a built
/// one), and the rest of the longer one from its end back to the shorter one's last cell (<see cref="Tail"/>) with the
/// preview tint: alpha when the hovered extension is the longer one, red when the accepted plan is (the hovered cell lies on
/// it and a click there would cut it back). Each needs at least 2 cells to be drawn; <see cref="Type"/> is the longer path's.
/// </summary>
public readonly record struct StreetPreview(IReadOnlyList<MapPos> Street, IReadOnlyList<MapPos> Tail, bool TailRed, StreetType Type)
{
    public static StreetPreview Empty => new(Array.Empty<MapPos>(), Array.Empty<MapPos>(), false, StreetType.Land);
}

/// <summary>
/// The street placement mode (<c>ai::game::StreetBuildMode</c>, 0x3c bytes; ingame-ui.md §3.5, game-commands.md §3.4,
/// world-objects-rendering.md §3.6): presentation state only. It keeps the waypoints the player clicked (the first is the
/// flag it started at), plans the street locally with the pure street queries (<see cref="IStreetNetQueries"/>, own scratch,
/// never the simulation's caches) and sends the street commands: <see cref="StartStreet"/> (0x20006) with the first accepted
/// click, <see cref="ExtendStreet"/> (0x20008) with every accepted click, <see cref="CancelStreet"/> (0x20007) when cancelled.
/// <para>
/// The original runs two points-only planners: <c>planner0</c> holds the accepted plan (<see cref="Plan"/>), extended click by
/// click (<see cref="HandleClick"/>) and re-planned from the waypoints after every executed street command
/// (<c>OnPlannerCommand</c> S 0078be80 → <c>RebuildPath</c> S 0078b510); <c>planner1</c> the plan through the waypoints and the
/// hovered cell, re-planned from scratch whenever the hovered cell changes (<c>UpdatePreview</c> S 0078bbe0 →
/// <c>RebuildPath</c>). Both re-plans let the searches cross the player's street under construction (the reference street).
/// </para>
/// </summary>
public sealed class StreetBuildMode
{
    // a points-only street planner (logic::StreetPlanner over an NNet::StreetConstructorPoints): its path, type, whether its
    // construction is active, its state (1 no route, 2 committed, 3 extended) and the reference street (points +0x28/+0x2c)
    sealed class PointsPlanner
    {
        public List<MapPos> Path = new();
        public StreetType Type = StreetType.Land;
        public bool Active;
        public int State;
        public EntityId Reference = EntityId.None;

        // StreetPlanner::CancelConstruction: the points cleared, inactive
        public void Cancel()
        {
            Path = new List<MapPos>();
            Active = false;
        }

        // StreetPlanner::BuildStreet(player, start, mode): the construction from the start cell, of the mode's type
        public void Build(MapPos start, StreetType type)
        {
            Path = new List<MapPos> { start };
            Type = type;
            Active = true;
        }
    }

    readonly IWorldView world;
    readonly IStreetNetQueries queries;
    readonly List<MapPos> waypoints = new();
    readonly List<MapPos> cells = new();
    readonly PointsPlanner planner0 = new(), planner1 = new();
    MapPos hovered = MapPos.None;
    StreetPreview preview = StreetPreview.Empty;

    /// <summary>
    /// <c>StreetBuildMode::Begin</c> S 0078b850: the start cell is the first waypoint; the mode is valid; the game cursor goes
    /// into street placement of kind 2 (<c>SetPlacementMode(true, 2)</c> S 00787c80) with the start as its anchor
    /// (<c>SetStreetAnchorCell</c> S 00787c60).
    /// </summary>
    public StreetBuildMode(IWorldView world, IStreetNetQueries queries, int player, MapPos start)
    {
        this.world = world;
        this.queries = queries;
        Player = player;
        waypoints.Add(start);
        Anchor = start;
    }

    public int Player { get; }

    /// <summary>
    /// The waypoints (+0x24 / +0x28): the start flag's cell, then every accepted click.
    /// </summary>
    public IReadOnlyList<MapPos> Waypoints => waypoints;

    /// <summary>
    /// The accepted plan (<c>points0</c>), empty while <c>planner0</c> has none.
    /// </summary>
    public IReadOnlyList<MapPos> Plan => planner0.Active ? planner0.Path : Array.Empty<MapPos>();

    /// <summary>
    /// The plan's street type: water when the first segment was planned as a water street.
    /// </summary>
    public StreetType Type => planner0.Type;

    /// <summary>
    /// The hover plan (<c>points1</c>), empty while <c>planner1</c> has none.
    /// </summary>
    public IReadOnlyList<MapPos> HoverPlan => planner1.Active ? planner1.Path : Array.Empty<MapPos>();

    /// <summary>
    /// +0x39: cancelled by the player (the mode is gone for the menu selection, <c>MenuSelection::Update</c> S 006163f0).
    /// </summary>
    public bool Cancelled { get; private set; }

    /// <summary>
    /// +0x38: cancelled while a command that ends the mode is on its way (action 29 in placement, S 00623730).
    /// </summary>
    public bool PendingRemove { get; private set; }

    /// <summary>
    /// The mode was taken away (<c>nGame::System::EndStreetBuildMode</c> S 00783430).
    /// </summary>
    public bool Ended { get; private set; }

    /// <summary>
    /// The placement cursor is off (<c>nGame::Cursor +6</c>, <c>SetPlacementMode(false, 1)</c> S 00787c80): the accepted plan
    /// can be completed and the mode waits for the simulation, a later click found it complete already, the mode was cancelled
    /// (<c>Cancel</c> S 0078b1d0) or it ended (<c>Reset</c> S 0078b7b0).
    /// </summary>
    public bool Done { get; private set; }

    /// <summary>
    /// The game cursor is in street placement (<c>nGame::Cursor +6</c>): it draws the street's marker on its cell and the slope
    /// markers around <see cref="Anchor"/> (<c>Cursor::Update</c> S 0078a2b0).
    /// </summary>
    public bool Placing => !Done;

    /// <summary>
    /// The cursor's placement kind (<c>nGame::Cursor +8</c>): 2 from the start until the first accepted click (land and water
    /// both still possible), then 1 for a land street and 0 for a water street (<c>SetPlacementMode(true, type != 2)</c> in
    /// <c>HandleClick</c> S 0078bed0). The slope markers test the land rule for 1 and 2, the water rule for 0 and 2.
    /// </summary>
    public int PlacementKind { get; private set; } = 2;

    /// <summary>
    /// The cursor's anchor (<c>nGame::Cursor +0xc</c>, <c>SetStreetAnchorCell</c> S 00787c60): the start, then every accepted
    /// click after which the plan cannot be completed yet. A waypoint taken back after a refused extension leaves it where it
    /// is, as in the original.
    /// </summary>
    public MapPos Anchor { get; private set; }

    /// <summary>
    /// The path the slope markers test the neighbours against (S 0078b1a0, the cursor's street path from
    /// <c>nGame::System::Render</c> S 007835d0): the accepted plan while <c>planner0</c> has one, else the waypoints.
    /// </summary>
    public IReadOnlyList<MapPos> CursorPath => planner0.Active ? planner0.Path : waypoints;

    /// <summary>
    /// <c>Unk_Member10_Vslot2ThenVslot5</c> S 0078b180: <c>planner0</c> has a plan and it can be completed now (it ends on a
    /// flag or on a street a flag may split, <c>CanComplete</c> S 00668770).
    /// </summary>
    public bool PlanCanComplete => CanComplete(planner0);

    bool CanComplete(PointsPlanner p) => p.Active && queries.CanCompleteStreet(Player, p.Type, p.Path);

    /// <summary>
    /// <c>StreetBuildMode::IsValid</c> S 0078b4a0: the start waypoint still holds a flag of the player (and the mode was not
    /// ended). The original also asks the player's planner whether its path is valid; the simulation cancels an invalid one
    /// each tick and reports it (<see cref="StreetPlannerChanged"/> with command 0).
    /// </summary>
    public bool IsValid =>
        !Ended && world.Map is { } map && map.InMap(waypoints[0]) && map.ObjectAt(waypoints[0], CellLayer.Flag) is { IsValid: true } f
        && world.TryGet<IFlagView>(f, out var flag) && flag.Owner == Player;

    /// <summary>
    /// The preview as last computed (<see cref="UpdatePreview"/>).
    /// </summary>
    public StreetPreview Preview => preview;

    /// <summary>
    /// <c>StreetBuildMode::HandleClick</c> S 0078bed0: the start cell → 3; the last waypoint → 2; otherwise the segment is
    /// planned on <c>planner0</c> (<see cref="PlanSegment"/>, the full search for the first segment, no reference street): no
    /// route → 1. The first accepted segment sends <see cref="StartStreet"/> at the start (water when the plan is a water
    /// street) and sets the cursor's <see cref="PlacementKind"/>; a later click on a plan that can already be completed is
    /// refused (the placement cursor goes off); every accepted click becomes a waypoint, turns the placement cursor off when
    /// the plan can now be completed or else becomes its <see cref="Anchor"/>, and sends <see cref="ExtendStreet"/> with the
    /// cell.
    /// </summary>
    public StreetClick HandleClick(MapPos cell, ICollection<IGameCommand> send)
    {
        if (cell == waypoints[0]) return StreetClick.Start;
        if (cell == waypoints[^1]) return StreetClick.LastWaypoint;
        bool first = waypoints.Count == 1;
        int r = PlanSegment(planner0, cell, first, EntityId.None);
        if (r == 1) return StreetClick.Refused;
        if (first)
        {
            send.Add(new StartStreet(waypoints[0].X, waypoints[0].Y, planner0.Type == StreetType.Water));
            PlacementKind = planner0.Type == StreetType.Water ? 0 : 1;
        }
        if (r != 4 || first)
        {
            waypoints.Add(cell);
            Done = PlanCanComplete;
            if (!Done) Anchor = cell;
            RefreshPreview();
            send.Add(new ExtendStreet(cell.X, cell.Y));
            return StreetClick.Accepted;
        }
        Done = true;
        return StreetClick.Refused;
    }

    /// <summary>
    /// <c>StreetBuildMode::PlanSegment</c> S 0078b220 [known]. Without the full search: 4 when the plan can already be
    /// completed, else the plan extended to the cell (<see cref="ExtendTo"/>), 1 when that found no route, else 0. The full
    /// search (from the first waypoint): a water street (mode 2) is a candidate when the player's own flag at the start may take
    /// one (<c>IsPlayerUnlinkedShoreFlagAt</c> S 0052daa0) and <c>CanStreetStepTo(start, cell, player, null, ref)</c> S 0052f5c0
    /// holds; a land street (mode 0) when <c>CanStreetPassCell(cell, player, 0, ref)</c> S 0052fb10 holds; with both, both are
    /// planned and the land street wins only when its path is shorter (unsigned, a water plan without a route counting as
    /// 0xffffffff); with neither → 1. The chosen mode is planned; when it finds no route and it was water, land is tried from
    /// the first waypoint without the pass test; 0 planned, 1 no route.
    /// </summary>
    int PlanSegment(PointsPlanner p, MapPos target, bool full, EntityId reference)
    {
        if (!full)
        {
            if (CanComplete(p)) return 4;
            ExtendTo(p, target);
            return p.State == 1 ? 1 : 0;
        }
        var start = waypoints[0];
        int mode = 4;
        if (queries.IsPlayerUnlinkedShoreFlagAt(Player, start) && queries.CanStreetStepTo(start, target, Player, reference)) mode = 2;
        if (queries.CanStreetPassCell(target, Player, StreetType.Land, reference))
        {
            if (mode != 2) mode = 0;
            else
            {
                p.Build(start, StreetType.Water);
                ExtendTo(p, target);
                uint water = p.State != 1 ? (uint)p.Path.Count : uint.MaxValue;
                p.Cancel();
                p.Build(start, StreetType.Land);
                ExtendTo(p, target);
                if (p.State != 1 && (uint)p.Path.Count < water) mode = 0;
                p.Cancel();
            }
        }
        if (mode == 4) return 1;
        p.Build(start, mode == 2 ? StreetType.Water : StreetType.Land);
        ExtendTo(p, target);
        if (p.State != 1) return 0;
        p.Cancel();
        if (mode == 2)
        {
            p.Build(start, StreetType.Land);
            ExtendTo(p, target);
            if (p.State != 1) return 0;
            p.Cancel();
        }
        return 1;
    }

    // StreetPlanner::ExtendTo S 00663bf0 on a points-only planner: a cell on the path cuts it back there (CommitPathTo, state 2);
    // otherwise the search from the path's end (crossing the reference street), the route appended (state 3) or no route
    // (state 1, the path kept)
    void ExtendTo(PointsPlanner p, MapPos cell)
    {
        var path = p.Path;
        int at = path.IndexOf(cell);
        if (at >= 0)
        {
            path.RemoveRange(at + 1, path.Count - at - 1);
            p.State = 2;
            return;
        }
        if (path.Count == 0 || !queries.PreviewStreet(Player, p.Type, path, cell, cells, p.Reference))
        {
            p.State = 1;
            return;
        }
        // the route's first cell is the path's last (StreetConstructor::AddPoints skips it, S 006688d0)
        for (int i = 1; i < cells.Count; i++) path.Add(cells[i]);
        p.State = 3;
    }

    /// <summary>
    /// <c>StreetBuildMode::RebuildPath(points, planner, refPlanner)</c> S 0078b510 [known]: the planner's construction
    /// cancelled; the reference street is the player's street under construction while its planner's construction is active
    /// (<see cref="IStreetNetQueries.ConstructionStreetOf"/>); then the full search from the first waypoint to waypoint 1, 2, …
    /// until one is planned (<see cref="PlanSegment"/> ≠ 1), then every later waypoint added by <see cref="ExtendTo"/> while the
    /// plan cannot be completed.
    /// </summary>
    void RebuildPath(PointsPlanner p)
    {
        p.Cancel();
        var reference = queries.ConstructionStreetOf(Player);
        p.Reference = reference;
        int i = 0, n = waypoints.Count;
        int r;
        do
        {
            i++;
            if (i == n) break;
            r = PlanSegment(p, waypoints[i], true, reference);
        }
        while (r == 1);
        if (i == n) return;
        while (true)
        {
            i++;
            if (i == n) break;
            if (!CanComplete(p)) ExtendTo(p, waypoints[i]);
        }
    }

    /// <summary>
    /// <c>StreetBuildMode::Cancel(deferred)</c> S 0078b1d0: the placement cursor off, cancelled; deferred → only marked (the
    /// command just sent ends the mode); with only the start waypoint the mode ends without a command; otherwise
    /// <see cref="CancelStreet"/> is sent and the mode ends when the simulation answers.
    /// </summary>
    public void Cancel(bool deferred, ICollection<IGameCommand> send)
    {
        Done = true;
        Cancelled = true;
        if (deferred)
        {
            PendingRemove = true;
            return;
        }
        if (waypoints.Count == 1) End();
        else send.Add(new CancelStreet());
    }

    /// <summary>
    /// The local player's planner changed (<see cref="StreetPlannerChanged"/>, the executors' direct calls into the mode,
    /// game-commands.md §3.4): a start that failed (0x20006, state ≠ 5) and a finished street (0x20004) end the mode; an
    /// extension without a route (0x20008, state 1) takes the last waypoint back; then, for 0x20007 and 0x20008,
    /// <c>OnPlannerCommand</c> S 0078be80: with a street under construction the accepted plan becomes its path, else the mode
    /// ends. The per-tick cancel (command 0) does not reach the original's mode. Returns whether the mode ended.
    /// </summary>
    public bool OnPlannerChanged(StreetPlannerChanged e)
    {
        if (Ended || e.Player != Player) return Ended;
        switch (e.Command)
        {
            case 0x20006:
                if (e.State != 5) End();
                return Ended;
            case 0x20004:
                End();
                return Ended;
            case 0x20008 or 0x20007:
                if (e.Command == 0x20008 && e.State == 1 && waypoints.Count > 1) waypoints.RemoveAt(waypoints.Count - 1);
                // OnPlannerCommand S 0078be80: the player's planner building a street whose path is still valid → planner0 is
                // re-planned from the waypoints (RebuildPath, the street as the reference) and the preview refreshed; else the
                // mode ends
                if (queries.ConstructionStreetOf(Player).IsValid && queries.IsPlannerPathValid(Player))
                {
                    RebuildPath(planner0);
                    RefreshPreview();
                }
                else End();
                return Ended;
            default:
                return Ended;
        }
    }

    /// <summary>
    /// A street command of the local player was refused (<see cref="CommandResolved"/>; 0x20007 and 0x20008 run for every
    /// player slot, S 00783eb0 / S 00783f60, so only a sender without one): the mode ends, as <c>OnPlannerCommand</c> ends it
    /// with no street under construction.
    /// </summary>
    public bool OnRefused(string command)
    {
        if (command is "core.game.extendstreet" or "core.game.cancelstreet") End();
        return Ended;
    }

    // nGame::System::EndStreetBuildMode S 00783430 → Reset S 0078b7b0: the previews gone, the placement cursor off
    void End()
    {
        Ended = true;
        Done = true;
        preview = StreetPreview.Empty;
    }

    /// <summary>
    /// <c>StreetBuildMode::RefreshPreview</c> S 0078be20: the preview again, for the last waypoint.
    /// </summary>
    public void RefreshPreview()
    {
        hovered = MapPos.None;
        UpdatePreview(waypoints[^1]);
    }

    /// <summary>
    /// <c>StreetBuildMode::UpdatePreview</c> S 0078bbe0, only when the hovered cell changed: the preview dropped; the hovered
    /// cell pushed as a waypoint unless it is the last one; with more than the start, <c>planner1</c> re-planned from scratch
    /// through all waypoints (<see cref="RebuildPath"/>), the pushed cell taken off again, and, when either planner has a plan,
    /// the two paths compared (<c>CreatePreviewCasters</c> S 0078b890: variant 2 when the hover plan is shorter than the
    /// accepted one). Returns whether the preview changed.
    /// </summary>
    public bool UpdatePreview(MapPos cursor)
    {
        if (Ended || cursor == hovered) return false;
        hovered = cursor;
        preview = new StreetPreview(Array.Empty<MapPos>(), Array.Empty<MapPos>(), false, planner0.Type);
        bool pushed = cursor != waypoints[^1];
        if (pushed) waypoints.Add(cursor);
        if (waypoints.Count == 1) return true;
        if (planner1.Active) planner1.Cancel();
        RebuildPath(planner1);
        if (pushed && waypoints.Count > 0) waypoints.RemoveAt(waypoints.Count - 1);
        if (!planner1.Active && !planner0.Active) return true;
        // CreatePreviewCasters: the shorter path as a street, the longer one's tail back to the shorter one's end
        IReadOnlyList<MapPos> plan = Plan, hover = HoverPlan;
        bool red = hover.Count < plan.Count;
        var shorter = red ? hover : plan;
        var longer = red ? plan : hover;
        var tail = new List<MapPos>();
        var anchor = shorter.Count > 0 ? shorter[^1] : MapPos.None;
        for (int i = longer.Count - 1; i >= 0; i--)
        {
            tail.Add(longer[i]);
            if (longer[i] == anchor) break;
        }
        preview = new StreetPreview(shorter.ToArray(), tail, red, red ? planner0.Type : planner1.Type);
        return true;
    }
}
