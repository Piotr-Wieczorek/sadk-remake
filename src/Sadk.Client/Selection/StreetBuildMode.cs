using Core.Game.ReadModel.Queries;
using Sadk.Session;
using Core.Game.Net;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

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

    /// <summary>
    /// The click's plan is asked of the thread that holds the world and not answered yet: the click is to be handled again with a
    /// later frame (docs/remake/sim-boundary.md §4.4).
    /// </summary>
    Pending,
}

/// <summary>
/// The street preview to draw: the shorter of the two planned paths as a street (<see cref="Street"/>, drawn like a built
/// one), and the rest of the longer one from its end back to the shorter one's last cell (<see cref="Tail"/>) with the
/// preview tint: alpha when the hovered extension is the longer one, red when the accepted plan is (the hovered cell lies on
/// it and a click there would cut it back). Each needs at least 2 cells to be drawn; <see cref="Type"/> is the longer path's,
/// and <see cref="OnWater"/> says whether its kind lies on water (drawn as buoys).
/// </summary>
public readonly record struct StreetPreview(IReadOnlyList<MapPos> Street, IReadOnlyList<MapPos> Tail, bool TailRed, StreetType Type)
{
    /// <summary>
    /// Whether the street kind of <see cref="Type"/> lies on water (<see cref="Core.Game.Net.StreetKind.OnWater"/>): the preview
    /// is drawn as buoys, not as a street.
    /// </summary>
    public bool OnWater { get; init; }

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
    readonly IWorldView world;
    // the planning run at once over street queries given (the tests), or null: the host's thread answers
    readonly Func<StreetPlan, StreetPlanAnswer>? planAtOnce;
    readonly IMatchHost? host;
    readonly AskedAnswer<StreetPlan, StreetPlanAnswer> clickPlan = new(), hoverPlan = new(), rebuildPlan = new();
    bool planCanComplete, rebuildPending;
    readonly List<MapPos> waypoints = new();
    readonly PointsPlanner planner0 = new(), planner1 = new();
    MapPos hovered = MapPos.None;
    StreetPreview preview = StreetPreview.Empty;
    // the world's street kinds, read once: whether a planned type lies on water (the cursor's kind, the preview's buoys)
    readonly Core.Game.Net.StreetKindSet kinds;

    /// <summary>
    /// The street kinds of the host's mod set (without a host, a test's planning: the base game's).
    /// </summary>
    internal static Core.Game.Net.StreetKindSet KindsOf(IMatchHost? host) =>
        host?.Named is { } named && named.Registry(Core.Game.Net.StreetKindNames.Registry) is not null
            ? Core.Game.Net.StreetKindSet.Resolve(named) : Core.Game.Net.StreetKindSet.Base;

    // whether a street type's kind lies on water (StreetKind.OnWater); a type no kind has is a land street's
    bool OnWater(StreetType type) => kinds.Find(type)?.OnWater == true;

    /// <summary>
    /// <c>StreetBuildMode::Begin</c> S 0078b850: the start cell is the first waypoint; the mode is valid; the game cursor goes
    /// into street placement of kind 2 (<c>SetPlacementMode(true, 2)</c> S 00787c80) with the start as its anchor
    /// (<c>SetStreetAnchorCell</c> S 00787c60).
    /// </summary>
    [ReadsWorld]
    public StreetBuildMode(IWorldView world, IStreetNetQueries queries, int player, MapPos start)
    {
        this.world = world;
        kinds = KindsOf(null);
        planAtOnce = question => question.Run(queries);
        Player = player;
        waypoints.Add(start);
        Anchor = start;
    }

    /// <summary>
    /// The placement of a match: its planning steps are one-shot queries (<see cref="StreetPlan"/>) that the host's thread answers
    /// between two ticks (docs/remake/sim-boundary.md §4.4); a click waits for its answer (<see cref="StreetClick.Pending"/>), the
    /// hovered cell's preview stands until the new one is answered, a re-plan after a street command follows a frame later
    /// (<see cref="TakeAnswers"/>). Without a host every step is answered at once from <paramref name="world"/>.
    /// </summary>
    public StreetBuildMode(IWorldView world, IMatchHost? host, int player, MapPos start)
    {
        this.world = world;
        this.host = host;
        kinds = KindsOf(host);
        Player = player;
        waypoints.Add(start);
        Anchor = start;
    }

    // a planning step: over the queries at once, or the host's answer once handed over (null until then)
    StreetPlanAnswer? Ask(AskedAnswer<StreetPlan, StreetPlanAnswer> slot, StreetPlan question)
    {
        if (planAtOnce is not null) return planAtOnce(question);
        return slot.Ask(host, world, question) ? slot.Last : null;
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
    public bool PlanCanComplete => planCanComplete;

    /// <summary>
    /// <c>StreetBuildMode::IsValid</c> S 0078b4a0: the start waypoint still holds a flag of the player (and the mode was not
    /// ended). The original also asks the player's planner whether its path is valid; the simulation cancels an invalid one
    /// each tick and reports it (<see cref="StreetPlannerChanged"/> with command 0).
    /// </summary>
    public bool IsValid => !Ended && (!startFlag.TryAnswer(host, world, new FlagOwnerAt(waypoints[0]), out int owner) || owner == Player);

    // the owner of the flag on the start waypoint, a standing question while the mode runs (valid until its first answer: the
    // mode began on a flag of the player)
    readonly WatchedAnswer<FlagOwnerAt, int> startFlag = new();

    /// <summary>
    /// The preview as last computed (<see cref="UpdatePreview"/>).
    /// </summary>
    public StreetPreview Preview => preview;

    /// <summary>
    /// <c>StreetBuildMode::HandleClick</c> S 0078bed0: the start cell → 3; the last waypoint → 2; otherwise the segment is
    /// planned on <c>planner0</c> (<see cref="StreetPlanning.PlanSegment"/>, the full search for the first segment, no reference street): no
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
        if (Ask(clickPlan, new StreetPlan(Player, StreetPlanStep.Click, waypoints.ToArray(), planner0.Save(), cell)) is not { } answer)
            return StreetClick.Pending;
        clickPlan.Clear();
        planner0.Load(answer.Planner);
        planCanComplete = answer.CanComplete;
        int r = answer.Result;
        if (r == 1) return StreetClick.Refused;
        if (first)
        {
            send.Add(new StartStreet(waypoints[0].X, waypoints[0].Y, planner0.Type == StreetType.Water));
            PlacementKind = OnWater(planner0.Type) ? 0 : 1;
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

    // the planning itself (PlanSegment S 0078b220, ExtendTo S 00663bf0, RebuildPath S 0078b510) is StreetPlanning's, run by the
    // planning steps' queries (StreetPlan)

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
                rebuildPlan.Clear();
                rebuildPending = true;
                TakeAnswers();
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
        startFlag.Dispose();
    }

    /// <summary>
    /// <c>StreetBuildMode::RefreshPreview</c> S 0078be20: the preview again, for the last waypoint.
    /// </summary>
    public void RefreshPreview()
    {
        hovered = MapPos.None;
        hoverPlan.Clear();
        UpdatePreview(waypoints[^1]);
    }

    /// <summary>
    /// <c>StreetBuildMode::UpdatePreview</c> S 0078bbe0, only when the hovered cell changed: the preview dropped; the hovered
    /// cell pushed as a waypoint unless it is the last one; with more than the start, <c>planner1</c> re-planned from scratch
    /// through all waypoints (<see cref="StreetPlanning.RebuildPath"/>), the pushed cell taken off again, and, when either planner has a plan,
    /// the two paths compared (<c>CreatePreviewCasters</c> S 0078b890: variant 2 when the hover plan is shorter than the
    /// accepted one). Returns whether the preview changed.
    /// </summary>
    public bool UpdatePreview(MapPos cursor)
    {
        if (Ended || cursor == hovered) return false;
        bool pushed = cursor != waypoints[^1];
        if (waypoints.Count > 1 || pushed)
        {
            var points = new MapPos[waypoints.Count + (pushed ? 1 : 0)];
            waypoints.CopyTo(points);
            if (pushed) points[^1] = cursor;
            // the plan through the waypoints and the cursor, a one-shot query: the last preview stands until it is answered
            if (Ask(hoverPlan, new StreetPlan(Player, StreetPlanStep.Hover, points, PlannerState.Empty, cursor)) is not { } answer) return false;
            planner1.Load(answer.Planner);
        }
        hovered = cursor;
        preview = new StreetPreview(Array.Empty<MapPos>(), Array.Empty<MapPos>(), false, planner0.Type) { OnWater = OnWater(planner0.Type) };
        if (waypoints.Count == 1 && !pushed) return true;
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
        var type = red ? planner0.Type : planner1.Type;
        preview = new StreetPreview(shorter.ToArray(), tail, red, type) { OnWater = OnWater(type) };
        return true;
    }

    /// <summary>
    /// Per frame: the re-plan after a street command (<c>OnPlannerCommand</c> S 0078be80) once its answer is handed over: the
    /// player's planner building a street whose path is still valid → <c>planner0</c> re-planned from the waypoints (the street as
    /// the reference) and the preview refreshed; else the mode ends. Returns whether it acted.
    /// </summary>
    public bool TakeAnswers()
    {
        if (!rebuildPending || Ended) return false;
        if (Ask(rebuildPlan, new StreetPlan(Player, StreetPlanStep.Rebuild, waypoints.ToArray(), planner0.Save(), MapPos.None)) is not { } answer)
            return false;
        rebuildPending = false;
        rebuildPlan.Clear();
        if (!answer.Valid)
        {
            End();
            return true;
        }
        planner0.Load(answer.Planner);
        planCanComplete = answer.CanComplete;
        RefreshPreview();
        return true;
    }
}
